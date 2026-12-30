using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The desktop's release calendar (<see cref="ReleaseCalendar"/>), drawn for a narrow screen: today, a row for each sprint
/// and, under a space, one for each environment, then the Mondays. A row is a line of text and under it its bar over the
/// whole width. A tap on a row shows its table under the calendar (<see cref="CalendarTableView"/>), and a screen reader
/// reads a row as one sentence. What is written where is <see cref="CalendarFit"/>'s.
/// </summary>
internal sealed class CalendarView : StackPanel
{
    private const double LeastRow = 30;
    private const double Line = 2;
    private const double Diamond = 8;
    private const double Mark = 12;
    private const double Pad = 6;

    /// <summary>Over and under a row, and between its text and its bar.</summary>
    private const double Space = 4;

    private readonly ReleaseCalendar _calendar;
    private readonly List<Control> _drawn = [];

    internal CalendarView(ReleaseCalendar calendar, IReadOnlyList<EnvironmentName> environments, CalendarChoice choice)
    {
        _calendar = calendar;
        string Tone(int i) => Colour(i < environments.Count ? environments[i].Tone : BadgeTone.Neutral);
        var table = new CalendarTableView(calendar, choice, Tone);

        // Its words are drawn, so a screen reader is told them: where today is.
        Children.Add(Drawn(new TodayRow(this) { Said = calendar.TodayText }));
        foreach (var sprint in calendar.Sprints)
        {
            var row = Drawn(new SprintRow(this, sprint));
            Children.Add(Tappable(row, sprint.Said, () => table.Tap(SprintRowKey.Of(sprint))));
        }

        if (calendar.Environments.Count > 0)
        {
            Children.Add(new Border { Height = Sizes.Gap });
        }

        for (var i = 0; i < calendar.Environments.Count; i++)
        {
            var environment = calendar.Environments[i];
            var row = Drawn(new EnvironmentRow(this, environment, Tone(i)));
            Children.Add(Tappable(row, environment.Said, () => table.Tap(new EnvironmentRowKey(environment.Environment))));
        }

        Children.Add(Drawn(new DatesRow(this)));
        Children.Add(table);

        ActualThemeVariantChanged += (_, _) =>
        {
            foreach (var drawn in _drawn)
            {
                drawn.InvalidateVisual();
            }
        };
    }

    private static string Colour(BadgeTone tone) =>
        tone is BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate ? $"Environment.{tone}" : "Status.Neutral";

    private Control Drawn(Control drawn)
    {
        _drawn.Add(drawn);
        return drawn;
    }

    // A tap anywhere on a row, and what a screen reader activates.
    private static Button Tappable(Control row, string said, Action tap)
    {
        var button = Ui.Flat(row, tap, said);
        button.Padding = default;
        button.CornerRadius = default;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private static double Size(string key) =>
        Application.Current!.TryGetResource(key, null, out var size) && size is double points ? points : 13;

    private static double BarHeight => Math.Round(Math.Max(LeastRow, Math.Ceiling(Size(TextSize.Small) * 2)) * 0.66);

    private static FormattedText Format(string text, IBrush brush, bool isBold) => new(
        text, Ui.English, FlowDirection.LeftToRight,
        new Typeface(FontFamily.Default, weight: isBold ? FontWeight.SemiBold : FontWeight.Normal),
        Size(TextSize.Small), brush);

    private static double WidthOf(string? text, bool isBold) => text is null ? 0 : Math.Ceiling(Format(text, Brushes.Black, isBold).Width);

    private static double TextHeight => Math.Ceiling(Format("Ag", Brushes.Black, true).Height);

    /// <summary>A part of the calendar that is drawn: over its whole width the days, from the first.</summary>
    private abstract class Drawing(CalendarView view) : Control
    {
        protected ReleaseCalendar Calendar => view._calendar;

        protected double X(double day) => Math.Clamp(day / Calendar.Days * Bounds.Width, 0, Bounds.Width);

        protected double Today => X(Calendar.Today);

        protected IBrush Brush(string key) =>
            this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;

        protected void Write(DrawingContext c, string text, double x, double y, string brush, bool isBold = false, double width = 0)
        {
            var formatted = Format(text, Brush(brush), isBold);
            if (width > 0)
            {
                formatted.MaxTextWidth = width + 1;
                formatted.MaxLineCount = 1;
                formatted.Trimming = TextTrimming.CharacterEllipsis;
            }

            c.DrawText(formatted, new Point(x, y));
        }

        /// <summary>Today's line, or a part of it.</summary>
        protected void TodayLine(DrawingContext c, double top, double height) =>
            c.DrawRectangle(Brush("Text.Primary"), null, new Rect(Math.Clamp(Today - (Line / 2), 0, Bounds.Width - Line), top, Line, height));
    }

    /// <summary>Where today is, in a chip over its line.</summary>
    private sealed class TodayRow(CalendarView view) : Drawing(view)
    {
        internal required string Said { get; init; }

        protected override Size MeasureOverride(Size availableSize) => new(0, TextHeight + (Pad * 2) + Space);

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            AutomationProperties.SetName(this, Said);
            return new SpokenPeer(this);
        }

        public override void Render(DrawingContext context)
        {
            var text = Format(Calendar.TodayText, Brush("Surface.Panel"), isBold: true);
            var chip = text.Width + (Pad * 2);
            var height = Bounds.Height - Space;
            var left = Math.Clamp(Today - (chip / 2), 0, Math.Max(0, Bounds.Width - chip));
            context.DrawRectangle(Brush("Text.Primary"), null, new RoundedRect(new Rect(left, 0, chip, height), 4));
            context.DrawText(text, new Point(left + Pad, (height - text.Height) / 2));
            TodayLine(context, height, Space);
        }
    }

    /// <summary>A line of text and under it a bar over the days.</summary>
    private abstract class BarRow(CalendarView view) : Drawing(view)
    {
        /// <summary>What goes on the line, at a width.</summary>
        protected abstract CalendarLine Words(double width);

        protected abstract void DrawWords(DrawingContext c, CalendarLine line, double top);

        protected abstract void DrawBars(DrawingContext c, double top);

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            var lines = width > 0 ? Words(width).Lines : 1;
            return new Size(0, (Space * 3) + (lines * TextHeight) + BarHeight);
        }

        public override void Render(DrawingContext context)
        {
            // Also what a tap hits.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (Bounds.Width <= 0)
            {
                return;
            }

            var line = Words(Bounds.Width);
            DrawWords(context, line, Space);
            var top = (Space * 2) + (line.Lines * TextHeight);

            // The weeks, behind the bar.
            foreach (var monday in Calendar.Weeks(Calendar.Days))
            {
                context.DrawRectangle(Brush("Border.Subtle"), null, new Rect(Math.Min(X(monday.At), Bounds.Width - 1), top, 1, BarHeight));
            }

            DrawBars(context, top);
        }

        protected static double LineTop(double top, CalendarPlace place) => top + (place.Line * TextHeight);

        // Where a word goes in a bar, after what is in its way; null when it does not fit.
        protected static double? In(Rect bar, double width, IReadOnlyList<Rect> marks)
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

        protected void WordInBar(DrawingContext c, string word, double x, Rect bar, string brush, bool isBold = false) =>
            Write(c, word, x, bar.Y + ((bar.Height - TextHeight) / 2), brush, isBold);
    }

    private sealed class SprintRow(CalendarView view, CalendarSprint sprint) : BarRow(view)
    {
        // The version line and then the sprint's name; without a line the name alone.
        private string First => sprint.Line ?? sprint.Sprint;

        private string? Second => sprint.Line is null ? null : sprint.Sprint;

        protected override CalendarLine Words(double width) =>
            CalendarFit.Line(width, Sizes.Gap, WidthOf(First, true), WidthOf(Second, false), 0, 0, 0);

        protected override void DrawWords(DrawingContext c, CalendarLine line, double top)
        {
            Write(c, First, line.Name.X, top, "Text.Primary", isBold: true, line.Name.Width);
            if (Second is { } name && line.Version is { } place)
            {
                Write(c, name, place.X, top, "Text.Muted", width: place.Width);
            }
        }

        protected override void DrawBars(DrawingContext c, double top)
        {
            var bars = new Rect(0, top, Bounds.Width, BarHeight);
            var diamonds = sprint.Tags
                .Select(t => new Rect(Math.Clamp(X(t.At) - (Diamond / 2), 0, Bounds.Width - Diamond), bars.Center.Y - (Diamond / 2), Diamond, Diamond))
                .ToList();
            foreach (var part in sprint.Parts)
            {
                var x = X(part.From);
                var width = X(part.To) - x - 1;
                if (width < 1)
                {
                    continue;
                }

                var bar = new Rect(x, top, width, BarHeight);
                c.DrawRectangle(Brush($"Phase.{part.Phase}.{(part.IsNow ? "Foreground" : "Background")}"), null, new RoundedRect(bar, 3));
                var marks = part.IsNow ? [.. diamonds, new Rect(Today - 1, top, Line, BarHeight)] : diamonds;
                foreach (var word in part.Words)
                {
                    if (In(bar, WidthOf(word, true), marks) is { } at)
                    {
                        WordInBar(c, word, at, bar, part.IsNow ? "Text.OnSolid" : $"Phase.{part.Phase}.Foreground", isBold: true);
                        break;
                    }
                }
            }

            if (sprint.Freeze is { } freeze)
            {
                c.DrawRectangle(Brush("Text.Primary"), null, new Rect(Math.Clamp(X(freeze) - Line, 0, Bounds.Width - Line), top - 2, Line, BarHeight + 4));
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

                c.DrawGeometry(Brush("Text.Primary"), new Pen(Brush("Surface.Panel"), 1), shape);
            }

            TodayLine(c, top - 2, BarHeight + 4);
        }
    }

    private sealed class EnvironmentRow(CalendarView view, CalendarEnvironment environment, string colour) : BarRow(view)
    {
        private readonly (string? Version, string? Note) _runs = CalendarTables.Words(environment.Running);

        protected override CalendarLine Words(double width) => CalendarFit.Line(
            width,
            Sizes.Gap,
            WidthOf(environment.Environment, true),
            WidthOf(_runs.Version, true),
            WidthOf(_runs.Note, false),
            WidthOf(environment.Since, false),
            environment.Note is { } note ? Mark + 4 + WidthOf(note.Text, false) : 0);

        protected override void DrawWords(DrawingContext c, CalendarLine line, double top)
        {
            Write(c, environment.Environment, line.Name.X, top, $"{colour}.Foreground", isBold: true, line.Name.Width);
            if (_runs.Version is { } version && line.Version is { } v)
            {
                Write(c, version, v.X, top, "Text.Primary", isBold: true, v.Width);
            }

            if (_runs.Note is { } words && line.Parts is { } p)
            {
                Write(c, words, p.X, LineTop(top, p), "Text.Muted", width: p.Width);
            }

            if (environment.Since is { } since && line.Since is { } s)
            {
                Write(c, since, s.X, top, "Text.Muted");
            }

            if (environment.Note is { } note && line.Note is { } n)
            {
                var y = LineTop(top, n);
                Icon(c, note.Status, new Rect(n.X, y + ((TextHeight - Mark) / 2), Mark, Mark));
                Write(c, note.Text, n.X + Mark + 4, y, $"Status.{note.Status}.Foreground", width: n.Width - Mark - 4);
            }
        }

        protected override void DrawBars(DrawingContext c, double top)
        {
            var marks = environment.Failures
                .Select(m => new Rect(Math.Clamp(X(m.At) - (Mark / 2), 0, Bounds.Width - Mark), top + ((BarHeight - Mark) / 2), Mark, Mark))
                .ToList();
            foreach (var span in environment.Spans)
            {
                var x = X(span.From);
                var width = X(span.To) - x - 1;
                if (width < 1)
                {
                    continue;
                }

                var fill = span.IsVersion ? colour : "Status.Neutral";
                var bar = new Rect(x, top, width, BarHeight);
                c.DrawRectangle(Brush($"{fill}.{(span.IsNow ? "Foreground" : "Background")}"), null, new RoundedRect(bar, 3));

                // The version or branch alone: the parts are in the line over it and in the table.
                var inTheWay = span.IsNow ? [.. marks, new Rect(Today - 1, top, Line, BarHeight)] : marks;
                if (CalendarTables.Words(span.Running).Version is { } word && In(bar, WidthOf(word, false), inTheWay) is { } at)
                {
                    WordInBar(c, word, at, bar, span.IsNow ? "Text.OnSolid" : $"{fill}.Foreground");
                }
            }

            foreach (var (failure, at) in environment.Failures.Zip(marks))
            {
                c.DrawRectangle(Brush("Surface.Panel"), null, new RoundedRect(at, Mark / 2));
                Icon(c, failure.Status, at);
            }

            TodayLine(c, top - 2, BarHeight + 4);
        }

        // The design's icons are drawn on a 16 x 16 grid with a 1.5 line.
        private void Icon(DrawingContext c, StatusKind status, Rect at)
        {
            if (!this.TryFindResource($"Icon.{status}", out var found) || found is not Geometry geometry)
            {
                return;
            }

            var scale = at.Width / 16;
            using (c.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(at.X, at.Y)))
            {
                c.DrawGeometry(null, new Pen(Brush($"Status.{status}.Foreground"), 1.5 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
            }
        }
    }

    /// <summary>The Mondays under the bars.</summary>
    private sealed class DatesRow(CalendarView view) : Drawing(view)
    {
        protected override Size MeasureOverride(Size availableSize) => new(0, TextHeight + Space);

        public override void Render(DrawingContext context)
        {
            if (Bounds.Width <= 0)
            {
                return;
            }

            var weeks = Calendar.Weeks(Calendar.Days).ToList();
            var dates = CalendarFit.Dates([.. weeks.Select(w => X(w.At))], [.. weeks.Select(w => WidthOf(w.Brief, false))], Bounds.Width, Sizes.Gap);
            foreach (var date in dates)
            {
                Write(context, weeks[date.Week].Brief, date.X, Space, "Text.Muted");
            }
        }
    }
}
