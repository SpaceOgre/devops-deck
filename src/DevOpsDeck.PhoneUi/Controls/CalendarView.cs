using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The desktop's release calendar (<see cref="ReleaseCalendar"/>), drawn for a narrow screen: today, a row for each sprint
/// and, under a space, one for each environment. A screen reader reads a row as one sentence; a tap on it says what is
/// there. What is left out when it does not fit is <see cref="CalendarFit"/>'s.
/// </summary>
internal sealed class CalendarView : StackPanel
{
    private const double LeastRow = 30;
    private const double Line = 2;
    private const double Diamond = 8;
    private const double Mark = 12;
    private const double Pad = 6;

    private readonly ReleaseCalendar _calendar;
    private readonly List<(string First, string? Second, bool FirstMono, bool SecondBold)> _labels = [];

    internal CalendarView(ReleaseCalendar calendar, IReadOnlyList<EnvironmentName> environments, Action<string> tapped)
    {
        _calendar = calendar;
        var row = Math.Max(LeastRow, Math.Ceiling(Size(TextSize.Small) * 2));

        foreach (var sprint in calendar.Sprints)
        {
            _labels.Add((sprint.Line ?? sprint.Sprint, sprint.Line is null ? null : sprint.Sprint, sprint.Line is not null, false));
        }

        foreach (var environment in calendar.Environments)
        {
            _labels.Add((environment.Environment, environment.Runs, false, true));
        }

        // Its words are drawn, so a screen reader is told them: where today is.
        Children.Add(new CalendarRow(this, row, null, null) { Said = calendar.TodayText });
        for (var i = 0; i < calendar.Sprints.Count; i++)
        {
            var sprint = calendar.Sprints[i];
            Children.Add(new CalendarRow(this, row, i, (bars, c) => DrawSprint(bars, c, sprint))
            {
                Said = sprint.Said,
                Tip = (day, near) => CalendarFit.Tip(sprint, day, near),
                Tapping = tapped,
            });
        }

        if (calendar.Environments.Count > 0)
        {
            Children.Add(new CalendarRow(this, row / 2, null, null) { IsSpace = true });
        }

        for (var i = 0; i < calendar.Environments.Count; i++)
        {
            var environment = calendar.Environments[i];
            var tone = i < environments.Count ? environments[i].Tone : BadgeTone.Neutral;
            Children.Add(new CalendarRow(this, row, calendar.Sprints.Count + i, (bars, c) => DrawEnvironment(bars, c, environment, Colour(tone)))
            {
                Said = environment.Said,
                Tip = (day, near) => CalendarFit.Tip(environment, day, near),
                Tapping = tapped,
                Tone = Colour(tone),
            });
        }

        ActualThemeVariantChanged += (_, _) =>
        {
            foreach (var child in Children)
            {
                child.InvalidateVisual();
            }
        };
    }

    private static string Colour(BadgeTone tone) =>
        tone is BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate ? $"Environment.{tone}" : "Status.Neutral";

    private static double Size(string key) =>
        Application.Current!.TryGetResource(key, null, out var size) && size is double points ? points : 13;

    // The labels' column, the same in every row.
    private double Column(double width) => CalendarFit.LabelColumn(
        _labels.Select(l => WidthOf(l.First, true, l.FirstMono) + (l.Second is null ? 0 : Pad + WidthOf(l.Second, l.SecondBold, false))),
        width);

    private static double WidthOf(string text, bool isBold, bool isMono) => Format(text, Brushes.Black, isBold, isMono).Width;

    private static FormattedText Format(string text, IBrush brush, bool isBold, bool isMono = false) => new(
        text, Ui.English, FlowDirection.LeftToRight,
        new Typeface(isMono ? FontFamily.Parse("monospace") : FontFamily.Default, weight: isBold ? FontWeight.SemiBold : FontWeight.Normal),
        Size(TextSize.Small), brush);

    private static void Word(CalendarRow row, DrawingContext c, string text, double x, string brush, bool isBold = false)
    {
        var formatted = Format(text, row.Brush(brush), isBold);
        c.DrawText(formatted, new Point(x, (row.Bounds.Height - formatted.Height) / 2));
    }

    // Where a word goes in a bar, after what is in its way; null when it does not fit.
    private static double? In(Rect bar, double width, IReadOnlyList<Rect> marks)
    {
        var x = bar.X + Math.Clamp((bar.Width - width) / 2, 2, Pad);
        foreach (var mark in marks.OrderBy(m => m.X))
        {
            if (mark.Right > bar.X && mark.X < x + width && mark.Right + 2 > x)
            {
                x = mark.Right + 3;
            }
        }

        return x + width + 1 <= bar.Right ? x : null;
    }

    private void DrawSprint(CalendarRow row, DrawingContext c, CalendarSprint sprint)
    {
        var height = row.Bounds.Height;
        var barHeight = Math.Round(height * 0.66);
        var top = (height - barHeight) / 2;
        var diamonds = sprint.Tags.Select(t => new Rect(Math.Clamp(row.X(t.At) - (Diamond / 2), row.Left, row.Right - Diamond), (height - Diamond) / 2, Diamond, Diamond)).ToList();
        var today = row.X(_calendar.Today);
        foreach (var part in sprint.Parts)
        {
            var x = row.X(part.From);
            var width = row.X(part.To) - x - 1;
            if (width < 1)
            {
                continue;
            }

            var bar = new Rect(x, top, width, barHeight);
            c.DrawRectangle(row.Brush($"Phase.{part.Phase}.{(part.IsNow ? "Foreground" : "Background")}"), null, new RoundedRect(bar, 3));
            var marks = part.IsNow ? [.. diamonds, new Rect(today - 1, top, Line, barHeight)] : diamonds;
            foreach (var word in part.Words)
            {
                if (In(bar, WidthOf(word, true, false), marks) is { } at)
                {
                    Word(row, c, word, at, part.IsNow ? "Text.OnSolid" : $"Phase.{part.Phase}.Foreground", isBold: true);
                    break;
                }
            }
        }

        if (sprint.Freeze is { } freeze)
        {
            c.DrawRectangle(row.Brush("Text.Primary"), null, new Rect(Math.Clamp(row.X(freeze) - Line, row.Left, row.Right - Line), 1, Line, height - 2));
        }

        foreach (var diamond in diamonds)
        {
            var (centre, half) = (diamond.Center, diamond.Width / 2);
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(new Point(centre.X, centre.Y - half), true);
                draw.LineTo(new Point(centre.X + half, centre.Y));
                draw.LineTo(new Point(centre.X, centre.Y + half));
                draw.LineTo(new Point(centre.X - half, centre.Y));
                draw.EndFigure(true);
            }

            c.DrawGeometry(row.Brush("Text.Primary"), new Pen(row.Brush("Surface.Panel"), 1), shape);
        }
    }

    private void DrawEnvironment(CalendarRow row, DrawingContext c, CalendarEnvironment environment, string colour)
    {
        var height = row.Bounds.Height;
        var barHeight = Math.Round(height * 0.66);
        var top = (height - barHeight) / 2;
        var marks = environment.Failures.Select(m => new Rect(Math.Clamp(row.X(m.At) - (Mark / 2), row.Left, row.Right - Mark), (height - Mark) / 2, Mark, Mark)).ToList();
        var today = row.X(_calendar.Today);
        foreach (var span in environment.Spans)
        {
            var x = row.X(span.From);
            var width = row.X(span.To) - x - 1;
            if (width < 1)
            {
                continue;
            }

            var fill = span.IsVersion ? colour : "Status.Neutral";
            var bar = new Rect(x, top, width, barHeight);
            c.DrawRectangle(row.Brush($"{fill}.{(span.IsNow ? "Foreground" : "Background")}"), null, new RoundedRect(bar, 3));
            var inTheWay = span.IsNow ? [.. marks, new Rect(today - 1, top, Line, barHeight)] : marks;
            if (span.Word is { } word && In(bar, WidthOf(word, false, false), inTheWay) is { } at)
            {
                Word(row, c, word, at, span.IsNow ? "Text.OnSolid" : $"{fill}.Foreground");
            }
        }

        foreach (var (failure, at) in environment.Failures.Zip(marks))
        {
            c.DrawRectangle(row.Brush("Surface.Panel"), null, new RoundedRect(at, Mark / 2));
            Icon(row, c, failure.Status, at);
        }

        // After today: what waits, queues, deploys or failed, and since when; "since" is left out first.
        var start = today + Pad;
        var room = row.Right - start;
        var since = environment.Since;
        var sinceWidth = since is null ? 0 : WidthOf(since, false, false);
        var note = environment.Note;
        var noteWidth = note is null ? 0 : Mark + 4 + WidthOf(note.Text, false, false);
        var showsNote = note is not null && noteWidth <= room;
        var showsSince = since is not null && sinceWidth + (showsNote ? Pad + noteWidth : 0) <= room;
        if (showsSince)
        {
            Word(row, c, since!, start, "Text.Muted");
            start += sinceWidth + Pad;
        }

        if (showsNote)
        {
            Icon(row, c, note!.Status, new Rect(start, (height - Mark) / 2, Mark, Mark));
            Word(row, c, note.Text, start + Mark + 4, $"Status.{note.Status}.Foreground");
        }
    }

    // The design's icons are drawn on a 16 x 16 grid with a 1.5 line.
    private static void Icon(CalendarRow row, DrawingContext c, StatusKind status, Rect at)
    {
        if (!row.TryFindResource($"Icon.{status}", out var found) || found is not Geometry geometry)
        {
            return;
        }

        var scale = at.Width / 16;
        using (c.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(at.X, at.Y)))
        {
            c.DrawGeometry(null, new Pen(row.Brush($"Status.{status}.Foreground"), 1.5 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        }
    }

    /// <summary>One row: its label, its bars and today's line through it. Without an index it is the line of today, or a space.</summary>
    private sealed class CalendarRow : Control
    {
        private readonly CalendarView _view;
        private readonly int? _index;
        private readonly Action<CalendarRow, DrawingContext>? _bars;
        private readonly double _height;

        internal CalendarRow(CalendarView view, double height, int? index, Action<CalendarRow, DrawingContext>? bars)
        {
            (_view, _index, _bars, _height) = (view, index, bars, height);
            Tapped += (_, e) =>
            {
                if (Tip is { } tip && Tapping is { } tapping && Right > Left)
                {
                    var x = e.GetPosition(this).X;
                    var day = Math.Max(0, x - Left) / (Right - Left) * CalendarFit.Days(_view._calendar, Right - Left);
                    tapping(x < Left ? Said! : tip(day, Diamond / (Right - Left) * CalendarFit.Days(_view._calendar, Right - Left)));
                }
            };
        }

        internal string? Said
        {
            get;
            init
            {
                field = value;
                AutomationProperties.SetName(this, value);
            }
        }

        internal Func<double, double, string>? Tip { get; init; }

        internal Action<string>? Tapping { get; init; }

        internal string? Tone { get; init; }

        internal bool IsSpace { get; init; }

        /// <summary>Where the bars start and end.</summary>
        internal double Left => _view.Column(Bounds.Width) + Sizes.Gap;

        internal double Right => Bounds.Width;

        internal double X(double day) =>
            Math.Clamp(Left + (day / CalendarFit.Days(_view._calendar, Right - Left) * (Right - Left)), Left, Right);

        internal IBrush Brush(string key) =>
            this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;

        // An environment whose version does not fit beside its name has it under the name, on a higher row.
        protected override Size MeasureOverride(Size availableSize)
        {
            if (_index is not { } index || Tone is null || double.IsInfinity(availableSize.Width))
            {
                return new Size(0, _height);
            }

            var (name, rest, isUnder) = Label(index, availableSize.Width);
            return new Size(0, isUnder ? Math.Max(_height, name.Height + rest!.Height + Pad) : _height);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => Said is null ? base.OnCreateAutomationPeer() : new SpokenPeer(this);

        public override void Render(DrawingContext context)
        {
            // Also what a tap hits.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (Right <= Left)
            {
                return;
            }

            var today = X(_view._calendar.Today);
            if (_bars is null && !IsSpace)
            {
                var text = Format(_view._calendar.TodayText, Brush("Surface.Panel"), isBold: true);
                var chip = text.Width + Pad * 2;
                if (chip > Right - Left)
                {
                    text = Format("today", Brush("Surface.Panel"), isBold: true);
                    chip = text.Width + Pad * 2;
                }

                var left = Math.Clamp(today - (chip / 2), Left, Math.Max(Left, Right - chip));
                context.DrawRectangle(Brush("Text.Primary"), null, new RoundedRect(new Rect(left, 1, chip, Bounds.Height - 6), 4));
                context.DrawText(text, new Point(left + Pad, 1 + ((Bounds.Height - 6 - text.Height) / 2)));
            }

            if (_index is { } index)
            {
                DrawLabel(context, index);
                _bars?.Invoke(this, context);
            }

            // Today, through every row and the space between them.
            var top = _bars is null && !IsSpace ? Bounds.Height - 5 : 0;
            context.DrawRectangle(Brush("Text.Primary"), null, new Rect(Math.Clamp(today - (Line / 2), Left, Right - Line), top, Line, Bounds.Height - top));
        }

        // The label's parts, and whether the second goes under the first; without a second one it is left out.
        private (FormattedText Name, FormattedText? Second, bool IsUnder) Label(int index, double width)
        {
            var (first, second, isMono, isSecondBold) = _view._labels[index];
            var column = _view.Column(width);
            var name = Format(first, Tone is null ? Brush("Text.Primary") : Brush($"{Tone}.Foreground"), isBold: true, isMono);
            var used = name.Width;
            name.MaxTextWidth = column + 1;
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            if (second is null)
            {
                return (name, null, false);
            }

            var rest = Format(second, Brush(Tone is null ? "Text.Muted" : "Text.Primary"), isBold: isSecondBold);
            return CalendarFit.ShowsSecond(used, Pad, rest.Width, column) ? (name, rest, false)
                : Tone is not null && rest.Width <= column ? (name, rest, true)
                : (name, null, false);
        }

        private void DrawLabel(DrawingContext context, int index)
        {
            var (name, rest, isUnder) = Label(index, Bounds.Width);
            var top = (Bounds.Height - name.Height - (isUnder ? rest!.Height : 0)) / 2;
            context.DrawText(name, new Point(0, top));
            if (rest is not null)
            {
                context.DrawText(rest, isUnder ? new Point(0, top + name.Height) : new Point(Math.Min(name.Width, name.MaxTextWidth) + Pad, (Bounds.Height - rest.Height) / 2));
            }
        }
    }
}
