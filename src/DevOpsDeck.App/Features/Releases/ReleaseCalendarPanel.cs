using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What one piece of the calendar is.</summary>
internal enum CalendarPiece
{
    /// <summary>A bar, a line or a ground behind words.</summary>
    Fill,

    /// <summary>A word.</summary>
    Text,

    /// <summary>A tag's diamond.</summary>
    Diamond,

    /// <summary>A status icon.</summary>
    Icon,
}

/// <summary>A piece the calendar draws: where, what and in which token's colour.</summary>
internal sealed record CalendarDraw(CalendarPiece Piece, Rect Rect, string Brush, string? Text = null, bool IsMono = false, bool IsBold = false, double Radius = 0);

/// <summary>
/// The Releases page's calendar, drawn (see <see cref="ReleaseCalendar"/>): the line of dates, a row per sprint and, after a
/// space, a row per environment, all on the same days. Each row's parts are transparent children with their name, under
/// which the drawing lies; a word that does not fit is not drawn. The row labels are not this panel's: they stand beside
/// it, at the same row heights (<c>Size.Calendar.*</c>). A row pointed at has a table (<see cref="ReleaseCalendarHover"/>).
/// Takes no focus.
/// </summary>
public sealed class ReleaseCalendarPanel : Panel
{
    public static readonly StyledProperty<ReleaseCalendar?> CalendarProperty =
        AvaloniaProperty.Register<ReleaseCalendarPanel, ReleaseCalendar?>(nameof(Calendar));

    public static readonly StyledProperty<IReadOnlyList<EnvironmentHeader>?> EnvironmentsProperty =
        AvaloniaProperty.Register<ReleaseCalendarPanel, IReadOnlyList<EnvironmentHeader>?>(nameof(Environments));

    /// <summary>The row at <paramref name="y"/> from the top, or null on the line of dates, the space and below.</summary>
    internal HoveredRow? RowAt(double y) => Rows().FirstOrDefault(r => y >= r.Top && y < r.Top + r.Height);

    /// <summary>The sprints' rows and then the environments', each with where it is.</summary>
    internal IEnumerable<HoveredRow> Rows()
    {
        if (Calendar is not { } calendar)
        {
            yield break;
        }

        var row = Token("Size.Calendar.Row", 30.0);
        var top = Token("Size.Calendar.Axis", 26.0);
        foreach (var sprint in calendar.Sprints)
        {
            yield return new HoveredSprint(sprint, top, row);
            top += row;
        }

        top += Token("Size.Calendar.Gap", 24.0);
        for (var i = 0; i < calendar.Environments.Count; i++)
        {
            yield return new HoveredEnvironment(calendar.Environments[i], i, top, row);
            top += row;
        }
    }

    /// <summary>The colour of the environment at a place in the calendar, of which its bars and squares are.</summary>
    internal string ColourOf(int index)
    {
        var tone = Environments is { } headers && index < headers.Count ? headers[index].Tone : BadgeTone.Neutral;
        return tone is BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate ? $"Environment.{tone}" : "Status.Neutral";
    }

    // A child per part that has something to say, and the places it covers.
    private readonly List<(Control Child, Func<Layout, Rect> Place)> _parts = [];
    private readonly Surface _surface;
    private Layout? _layout;

    public ReleaseCalendarPanel()
    {
        // The first child: the drawing lies under the parts.
        _surface = new Surface(this) { IsHitTestVisible = false };
        Children.Add(_surface);
        ActualThemeVariantChanged += (_, _) => _surface.InvalidateVisual();
    }

    public ReleaseCalendar? Calendar
    {
        get => GetValue(CalendarProperty);
        set => SetValue(CalendarProperty, value);
    }

    /// <summary>The environments with their tones, in the calendar's order.</summary>
    public IReadOnlyList<EnvironmentHeader>? Environments
    {
        get => GetValue(EnvironmentsProperty);
        set => SetValue(EnvironmentsProperty, value);
    }

    /// <summary>What was drawn at the last arrange (for tests).</summary>
    internal IReadOnlyList<CalendarDraw> Drawn => _layout?.Drawn ?? [];

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CalendarProperty || change.Property == EnvironmentsProperty)
        {
            Build();
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = Calendar is { } calendar ? Layout.HeightOf(this, calendar) : 0;
        foreach (var (child, _) in _parts)
        {
            child.Measure(Size.Infinity);
        }

        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _layout = Calendar is { } calendar && finalSize.Width > 0 ? new Layout(this, calendar, finalSize.Width) : null;
        foreach (var (child, place) in _parts)
        {
            child.Arrange(_layout is null ? default : place(_layout));
        }

        _surface.Arrange(new Rect(finalSize));
        _surface.InvalidateVisual();
        return finalSize;
    }

    // The children that carry the names: a row's, then its parts' over it.
    private void Build()
    {
        foreach (var (child, _) in _parts)
        {
            Children.Remove(child);
        }

        _parts.Clear();
        if (Calendar is not { } calendar)
        {
            AutomationProperties.SetName(this, string.Empty);
            return;
        }

        AutomationProperties.SetName(this, calendar.Said);
        for (var i = 0; i < calendar.Sprints.Count; i++)
        {
            var (row, sprint) = (i, calendar.Sprints[i]);
            Add(sprint.Said, l => l.Row(l.SprintTop(row), 0, l.Width));
            foreach (var part in sprint.Parts)
            {
                Add(part.Tip, l => l.Row(l.SprintTop(row), l.X(part.From), l.X(part.To)));
            }

            foreach (var tag in sprint.Tags)
            {
                Add(tag.Tip, l => l.Diamond(l.SprintTop(row), tag.At));
            }
        }

        for (var i = 0; i < calendar.Environments.Count; i++)
        {
            var (row, environment) = (i, calendar.Environments[i]);
            Add(environment.Said, l => l.Row(l.EnvironmentTop(row), 0, l.Width));
            foreach (var span in environment.Spans)
            {
                Add(span.Tip, l => l.Row(l.EnvironmentTop(row), l.X(span.From), l.X(span.To)));
            }

            foreach (var mark in environment.Failures)
            {
                Add(mark.Tip, l => l.Diamond(l.EnvironmentTop(row), mark.At));
            }
        }

        void Add(string tip, Func<Layout, Rect> place)
        {
            var child = new Border { Background = Brushes.Transparent };
            AutomationProperties.SetName(child, tip);
            _parts.Add((child, place));
            Children.Add(child);
        }
    }

    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;

    private T Token<T>(string key, T fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is T typed ? typed : fallback;

    private FormattedText Format(string text, IBrush? brush, bool isMono, bool isBold) => new(
        text,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface(Token(isMono ? "Font.Mono" : "Font.Ui", FontFamily.Default), FontStyle.Normal, isBold ? FontWeight.SemiBold : FontWeight.Normal),
        Token("FontSize.Small", 12.0),
        brush);

    private void Draw(DrawingContext context)
    {
        foreach (var draw in Drawn)
        {
            var brush = Brush(draw.Brush);
            switch (draw.Piece)
            {
                case CalendarPiece.Fill:
                    context.DrawRectangle(brush, null, new RoundedRect(draw.Rect, draw.Radius));
                    break;
                case CalendarPiece.Text:
                    context.DrawText(Format(draw.Text!, brush, draw.IsMono, draw.IsBold), draw.Rect.TopLeft);
                    break;
                case CalendarPiece.Diamond:
                    var centre = draw.Rect.Center;
                    var half = draw.Rect.Width / 2;
                    var diamond = new StreamGeometry();
                    using (var shape = diamond.Open())
                    {
                        shape.BeginFigure(new Point(centre.X, centre.Y - half), true);
                        shape.LineTo(new Point(centre.X + half, centre.Y));
                        shape.LineTo(new Point(centre.X, centre.Y + half));
                        shape.LineTo(new Point(centre.X - half, centre.Y));
                        shape.EndFigure(true);
                    }

                    context.DrawGeometry(brush, new Pen(Brush("Surface.Panel"), 1), diamond);
                    break;
                case CalendarPiece.Icon:
                    if (!this.TryFindResource(draw.Text!, out var icon) || icon is not Geometry geometry)
                    {
                        break;
                    }

                    // The icons are drawn on a 16 px grid with a 1.5 px line.
                    var scale = draw.Rect.Width / 16;
                    using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(draw.Rect.X, draw.Rect.Y)))
                    {
                        context.DrawGeometry(null, new Pen(brush, 1.5 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
                    }

                    break;
            }
        }
    }

    private sealed class Surface(ReleaseCalendarPanel panel) : Control
    {
        public override void Render(DrawingContext context) => panel.Draw(context);
    }

    // Where everything goes at one width.
    private sealed class Layout
    {
        private readonly ReleaseCalendarPanel _panel;
        private readonly ReleaseCalendar _calendar;
        private readonly double _perDay;
        private readonly double _row;
        private readonly double _bar;
        private readonly double _axis;
        private readonly double _gap;
        private readonly double _diamond;
        private readonly double _line;
        private readonly double _pad;

        public Layout(ReleaseCalendarPanel panel, ReleaseCalendar calendar, double width)
        {
            _panel = panel;
            _calendar = calendar;
            Width = width;
            _row = panel.Token("Size.Calendar.Row", 30.0);
            _bar = panel.Token("Size.Calendar.Bar", 22.0);
            _axis = panel.Token("Size.Calendar.Axis", 26.0);
            _gap = panel.Token("Size.Calendar.Gap", 24.0);
            _diamond = panel.Token("Size.Calendar.Diamond", 8.0);
            _line = panel.Token("Size.Calendar.Line", 2.0);
            _pad = panel.Token("Size.Calendar.Pad", 8.0);

            // The days go on until the words after today's line have room, at most to where today is in the middle-left.
            var days = calendar.Days;
            if (calendar.Environments.Count > 0)
            {
                var room = Math.Min(panel.Token("Size.Calendar.After", 200.0), width * 0.45);
                days = Math.Max(days, calendar.Today * width / (width - room));
            }

            _perDay = width / days;
            Days = days;
            Draw();
        }

        public double Width { get; }

        public double Days { get; }

        public List<CalendarDraw> Drawn { get; } = [];

        public static double HeightOf(ReleaseCalendarPanel panel, ReleaseCalendar calendar)
        {
            var row = panel.Token("Size.Calendar.Row", 30.0);
            var height = panel.Token("Size.Calendar.Axis", 26.0) + (row * calendar.Sprints.Count);
            return calendar.Environments.Count == 0 ? height : height + panel.Token("Size.Calendar.Gap", 24.0) + (row * calendar.Environments.Count);
        }

        public double X(double day) => Math.Clamp(day * _perDay, 0, Width);

        public double SprintTop(int row) => _axis + (_row * row);

        public double EnvironmentTop(int row) => _axis + (_row * _calendar.Sprints.Count) + _gap + (_row * row);

        public Rect Row(double top, double from, double to) => new(from, top, Math.Max(0, to - from), _row);

        public Rect Diamond(double top, double at)
        {
            var centre = Math.Clamp(X(at) + (_diamond / 2), _diamond / 2, Width - (_diamond / 2));
            return new Rect(centre - (_diamond / 2), top + ((_row - _diamond) / 2), _diamond, _diamond);
        }

        private Size Measure(string text, bool isMono = false, bool isBold = false)
        {
            var formatted = _panel.Format(text, Brushes.Black, isMono, isBold);
            return new Size(formatted.WidthIncludingTrailingWhitespace, formatted.Height);
        }

        private void Fill(Rect rect, string brush, double radius = 0) => Drawn.Add(new(CalendarPiece.Fill, rect, brush, Radius: radius));

        // A word, its top left in the middle of the given band.
        private void Text(string text, double x, double top, double height, string brush, bool isMono = false, bool isBold = false)
        {
            var size = Measure(text, isMono, isBold);
            Drawn.Add(new(CalendarPiece.Text, new Rect(x, top + ((height - size.Height) / 2), size.Width, size.Height), brush, text, isMono, isBold));
        }

        private void Draw()
        {
            var today = X(_calendar.Today);
            var mondays = _calendar.Weeks(Days).ToList();
            Axis(today, mondays);
            for (var i = 0; i < _calendar.Sprints.Count; i++)
            {
                Sprint(SprintTop(i), _calendar.Sprints[i], today, mondays);
            }

            for (var i = 0; i < _calendar.Environments.Count; i++)
            {
                Environment(EnvironmentTop(i), _calendar.Environments[i], i, today, mondays);
            }

            // Today, through every row and the space between them.
            var bottom = HeightOf(_panel, _calendar);
            var line = Math.Clamp(today - (_line / 2), 0, Width - _line);
            Fill(new Rect(line, _axis - (_line * 5), _line, bottom - _axis + (_line * 5)), "Text.Primary");
        }

        private void Axis(double today, List<CalendarWeek> mondays)
        {
            var text = _calendar.TodayText;
            var chip = Measure(text, isBold: true).Width + (_pad * 1.5);
            var left = Math.Clamp(today - (chip / 2), 0, Math.Max(0, Width - chip));
            var long_ = mondays.Count > 0 && 7 * _perDay > mondays.Max(m => Measure(m.Full).Width) + _pad;
            var last = double.NegativeInfinity;
            foreach (var monday in mondays)
            {
                var word = long_ ? monday.Full : monday.Brief;
                var x = X(monday.At);
                var width = Measure(word).Width;
                if (x > last + _pad && x + width <= Width && (x + width + 6 < left || x > left + chip + 6))
                {
                    Text(word, x, 0, 18, "Text.Muted");
                    last = x + width;
                }
            }

            Fill(new Rect(left, 0, chip, 18), "Text.Primary", 4);
            Text(text, left + (_pad * 0.75), 0, 18, "Surface.Panel", isBold: true);
        }

        private void Grid(double top, List<CalendarWeek> mondays)
        {
            foreach (var monday in mondays)
            {
                Fill(new Rect(X(monday.At), top, 1, _row), "Border.Subtle");
            }
        }

        private void Sprint(double top, CalendarSprint sprint, double today, List<CalendarWeek> mondays)
        {
            Grid(top, mondays);
            var barTop = top + ((_row - _bar) / 2);
            var diamonds = sprint.Tags.Select(t => Diamond(top, t.At)).ToList();
            foreach (var part in sprint.Parts)
            {
                var x = X(part.From);
                var width = X(part.To) - x - 1;
                if (width < 1)
                {
                    continue;
                }

                var phase = $"Phase.{part.Phase}";
                var foreground = part.IsNow ? "Text.OnSolid" : $"{phase}.Foreground";
                var bar = new Rect(x, barTop, width, _bar);
                Fill(bar, part.IsNow ? $"{phase}.Foreground" : $"{phase}.Background", 2);
                if (Word(bar, part.Words, diamonds, today, part.IsNow, isBold: true) is not { } word)
                {
                    continue;
                }

                Text(word.Text, word.X, barTop, _bar, foreground, isBold: true);
                const string freeze = "freeze";
                var end = bar.Right - 6 - Measure(freeze).Width;
                if (part.Phase == CalendarPhase.Development && end > word.X + Measure(word.Text, isBold: true).Width + _pad
                    && diamonds.All(d => d.Right < end) && (!part.IsNow || today < end - 3 || today > bar.Right))
                {
                    Text(freeze, end, barTop, _bar, foreground);
                }
            }

            if (sprint.Freeze is { } at)
            {
                Fill(new Rect(Math.Clamp(X(at) - _line, 0, Width - _line), top + 1, _line, _row - 2), "Text.Primary");
            }

            foreach (var diamond in diamonds)
            {
                Drawn.Add(new(CalendarPiece.Diamond, diamond, "Text.Primary"));
            }
        }

        // Where the first word that fits in a bar goes: after the diamonds or failure marks in the way, and clear of today's line.
        private (string Text, double X)? Word(Rect bar, IReadOnlyList<string> words, List<Rect> marks, double today, bool isNow, bool isBold, bool isMono = false)
        {
            // What a word steps aside from, from the left, so one pass is enough.
            var inTheWay = (isNow ? marks.Append(new Rect(today - 1, bar.Y, 2, bar.Height)) : marks).OrderBy(m => m.X).ToList();
            foreach (var word in words)
            {
                var width = Measure(word, isMono, isBold).Width;
                // In a short bar the word moves towards its start rather than being left out.
                var x = bar.X + Math.Clamp((bar.Width - width) / 2, _pad / 3, _pad);
                foreach (var mark in inTheWay)
                {
                    if (mark.Right > bar.X && mark.X < x + width && mark.Right + 2 > x)
                    {
                        x = mark.Right + 4;
                    }
                }

                if (x + width + 1 <= bar.Right)
                {
                    return (word, x);
                }
            }

            return null;
        }

        private void Environment(double top, CalendarEnvironment environment, int index, double today, List<CalendarWeek> mondays)
        {
            Grid(top, mondays);
            var colour = _panel.ColourOf(index);
            var barTop = top + ((_row - _bar) / 2);
            var marks = environment.Failures
                .Select(m => new Rect(Math.Clamp(X(m.At) - 6, 0, Width - 12), top + ((_row - 12) / 2), 12, 12))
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
                var bar = new Rect(x, barTop, width, _bar);
                Fill(bar, span.IsNow ? $"{fill}.Foreground" : $"{fill}.Background", 2);
                if (CalendarTables.Words(span.Running).Version is { } label && Word(bar, [label], marks, today, span.IsNow, isBold: false, isMono: true) is { } word)
                {
                    Text(word.Text, word.X, barTop, _bar, span.IsNow ? "Text.OnSolid" : $"{fill}.Foreground", isMono: true);
                }
            }

            foreach (var (mark, at) in environment.Failures.Zip(marks))
            {
                Fill(at, "Surface.Panel", 6);
                Drawn.Add(new(CalendarPiece.Icon, at, $"Status.{mark.Status}.Foreground", $"Icon.{mark.Status}"));
            }

            After(top, environment, today);
        }

        // "3 parts only · since 9 Dec · v2.8.0 waits" after today's line. What does not fit is left out: "since" first, then
        // the parts note; what waits, deploys or failed is kept the longest.
        private void After(double top, CalendarEnvironment environment, double today)
        {
            var x = today + 12;
            var room = Width - x;
            var parts = environment.Running is RunningUnknown ? null : CalendarTables.Words(environment.Running).Note;
            var note = environment.Note;
            var partsWidth = parts is null ? 0 : Measure(parts).Width;
            var sinceWidth = environment.Since is { } day ? Measure(day).Width : 0;
            var noteWidth = note is null ? 0 : 16 + Measure(note.Text).Width;
            bool Fits(params double[] widths) => widths.Where(w => w > 0).Sum() + (_pad * Math.Max(0, widths.Count(w => w > 0) - 1)) <= room;
            var showsNote = noteWidth > 0 && Fits(noteWidth);
            var showsParts = partsWidth > 0 && Fits(partsWidth, showsNote ? noteWidth : 0);
            // "since" never stands where the parts note had to be left out.
            var showsSince = sinceWidth > 0 && (showsParts || partsWidth == 0) && Fits(partsWidth, sinceWidth, showsNote ? noteWidth : 0);
            double[] shown = [showsParts ? partsWidth : 0, showsSince ? sinceWidth : 0, showsNote ? noteWidth : 0];
            var width = shown.Sum() + (_pad * Math.Max(0, shown.Count(w => w > 0) - 1));
            if (width <= 0)
            {
                return;
            }

            // A ground of the panel's colour, so the week lines do not cross the words.
            Fill(new Rect(x - 2, top + 3, width + 6, _row - 6), "Surface.Panel");
            if (showsParts)
            {
                Text(parts!, x, top, _row, "Text.Secondary");
                x += partsWidth + _pad;
            }

            if (showsSince)
            {
                Text(environment.Since!, x, top, _row, "Text.Muted");
                x += sinceWidth + _pad;
            }

            if (showsNote)
            {
                var brush = $"Status.{note!.Status}.Foreground";
                Drawn.Add(new(CalendarPiece.Icon, new Rect(x, top + ((_row - 12) / 2), 12, 12), brush, $"Icon.{note.Status}"));
                Text(note.Text, x + 16, top, _row, brush);
            }
        }
    }
}
