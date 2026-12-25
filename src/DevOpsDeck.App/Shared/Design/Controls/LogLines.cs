using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.LogText;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The lines of a <see cref="LogView"/>: draws only the rows in view (a log of 100,000 lines costs what its visible rows
/// cost), one monospace row each, with the line number, the compact time (when shown), a fold mark on a group's title and
/// the text in its kind's colour. Long lines do not wrap: they scroll sideways, so every row has the same height and a
/// row's place is its index times that height. Text is selected with the mouse (Shift+click extends, Ctrl+A selects all)
/// and copied with Ctrl+C; PageUp, PageDown, Home, End, Left and Right scroll (j/k and the arrows up and down belong to the
/// pane's key router). A logical scrollable inside the log view's <see cref="ScrollViewer"/>.
/// </summary>
public sealed class LogLines : Control, ILogicalScrollable
{
    public static readonly StyledProperty<LogOutline?> OutlineProperty =
        AvaloniaProperty.Register<LogLines, LogOutline?>(nameof(Outline));

    public static readonly StyledProperty<bool> ShowTimesProperty =
        AvaloniaProperty.Register<LogLines, bool>(nameof(ShowTimes), true);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<LogLines>();

    public static readonly StyledProperty<double> FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner<LogLines>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<LogLines>();

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IBrush?> MutedProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Muted));

    public static readonly StyledProperty<IBrush?> ErrorProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Error));

    public static readonly StyledProperty<IBrush?> ErrorBackgroundProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(ErrorBackground));

    public static readonly StyledProperty<IBrush?> WarningProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Warning));

    public static readonly StyledProperty<IBrush?> CommandProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Command));

    public static readonly StyledProperty<IBrush?> MatchProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Match));

    public static readonly StyledProperty<IBrush?> CurrentMatchProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(CurrentMatch));

    public static readonly StyledProperty<IBrush?> SelectionProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Selection));

    public static readonly StyledProperty<IBrush?> RuleProperty =
        AvaloniaProperty.Register<LogLines, IBrush?>(nameof(Rule));

    private const double Gap = 8;
    private const double RowHeightFactor = 1.5;

    private Size _extent;
    private Size _viewport;
    private Vector _offset;
    private double _charWidth = 7;
    private double _rowHeight = 18;
    private IReadOnlyList<LogMatch> _matches = [];
    private int _currentMatch = -1;
    private (int Line, int Column)? _anchor;
    private (int Line, int Column)? _caret;
    private bool _selecting;
    private EventHandler? _scrollInvalidated;

    static LogLines()
    {
        FocusableProperty.OverrideDefaultValue<LogLines>(true);
        ClipToBoundsProperty.OverrideDefaultValue<LogLines>(true);
        AffectsRender<LogLines>(
            OutlineProperty, ShowTimesProperty, ForegroundProperty, BackgroundProperty, MutedProperty, ErrorProperty,
            ErrorBackgroundProperty, WarningProperty, CommandProperty, MatchProperty, CurrentMatchProperty, SelectionProperty, RuleProperty);
    }

    public LogOutline? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    public bool ShowTimes
    {
        get => GetValue(ShowTimesProperty);
        set => SetValue(ShowTimesProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? Muted
    {
        get => GetValue(MutedProperty);
        set => SetValue(MutedProperty, value);
    }

    public IBrush? Error
    {
        get => GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    public IBrush? ErrorBackground
    {
        get => GetValue(ErrorBackgroundProperty);
        set => SetValue(ErrorBackgroundProperty, value);
    }

    public IBrush? Warning
    {
        get => GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

    public IBrush? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public IBrush? Match
    {
        get => GetValue(MatchProperty);
        set => SetValue(MatchProperty, value);
    }

    public IBrush? CurrentMatch
    {
        get => GetValue(CurrentMatchProperty);
        set => SetValue(CurrentMatchProperty, value);
    }

    public IBrush? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public IBrush? Rule
    {
        get => GetValue(RuleProperty);
        set => SetValue(RuleProperty, value);
    }

    /// <summary>The height of one row, in pixels.</summary>
    public double RowHeight => _rowHeight;

    /// <summary>Whether some text is selected (Ctrl+C copies it).</summary>
    public bool HasTextSelection => _anchor is { } a && _caret is { } c && a != c;

    /// <summary>The rows in view now: the first and the last index of <see cref="LogOutline.Rows"/> drawn.</summary>
    public (int First, int Last) VisibleRows
    {
        get
        {
            var count = Outline?.Rows.Count ?? 0;
            if (count == 0 || _rowHeight <= 0)
            {
                return (0, -1);
            }

            var first = Math.Clamp((int)(_offset.Y / _rowHeight), 0, count - 1);
            var last = Math.Clamp((int)Math.Ceiling((_offset.Y + Math.Max(_viewport.Height, Bounds.Height)) / _rowHeight), first, count - 1);
            return (first, last);
        }
    }

    /// <summary>The places found, and the one shown as current (-1 for none).</summary>
    public void SetMatches(IReadOnlyList<LogMatch> matches, int current)
    {
        _matches = matches ?? [];
        _currentMatch = current;
        InvalidateVisual();
    }

    /// <summary>Scrolls so the line at document index <paramref name="index"/> shows, about a third from the top.</summary>
    public void ScrollToLine(int index, int column = 0, int length = 0)
    {
        if (Outline is not { } outline)
        {
            return;
        }

        var row = outline.Reveal(index);
        if (row < 0)
        {
            return;
        }

        UpdateExtent();
        var y = Math.Max(0, (row * _rowHeight) - (Viewport.Height / 3));
        var textLeft = TextLeft(outline.Document);
        var x = _offset.X;
        var start = (column * _charWidth) + FoldWidth(outline.Document.Lines[index]);
        var end = start + (length * _charWidth);
        var width = Math.Max(0, Viewport.Width - textLeft);
        if (start < x || end > x + width)
        {
            x = Math.Max(0, start - (width / 3));
        }

        Offset = new Vector(x, y);
        InvalidateVisual();
    }

    /// <summary>Scrolls to the top or the end.</summary>
    public void ScrollToEdge(bool end) =>
        Offset = new Vector(0, end ? Math.Max(0, _extent.Height - _viewport.Height) : 0);

    /// <summary>Whether the view shows the last row (a running log read again then stays at its end).</summary>
    public bool IsAtEnd => _offset.Y + _viewport.Height >= _extent.Height - 1;

    /// <summary>The selected text, lines joined with <c>\n</c>; empty without a selection.</summary>
    public string SelectedText()
    {
        if (Outline is not { } outline || _anchor is not { } a || _caret is not { } c || a == c)
        {
            return string.Empty;
        }

        var (start, end) = a.Line < c.Line || (a.Line == c.Line && a.Column <= c.Column) ? (a, c) : (c, a);
        var lines = outline.Document.Lines;
        var text = new System.Text.StringBuilder();
        foreach (var index in outline.Rows)
        {
            if (index < start.Line || index > end.Line)
            {
                continue;
            }

            var line = lines[index].Text;
            var from = index == start.Line ? Math.Min(start.Column, line.Length) : 0;
            var to = index == end.Line ? Math.Min(end.Column, line.Length) : line.Length;
            if (index != start.Line)
            {
                text.Append('\n');
            }

            text.Append(line, from, Math.Max(0, to - from));
        }

        return text.ToString();
    }

    /// <summary>Selects every line.</summary>
    public void SelectAll()
    {
        if (Outline is not { Document.Lines.Count: > 0 } outline)
        {
            return;
        }

        var last = outline.Document.Lines.Count - 1;
        _anchor = (0, 0);
        _caret = (last, outline.Document.Lines[last].Text.Length);
        InvalidateVisual();
    }

    /// <summary>Clears the selection.</summary>
    public void ClearSelection()
    {
        _anchor = null;
        _caret = null;
        InvalidateVisual();
    }

    // ILogicalScrollable

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; }

    public bool IsLogicalScrollEnabled => true;

    public Size ScrollSize => new(_charWidth * 4, _rowHeight * 3);

    public Size PageScrollSize => new(Math.Max(_charWidth, _viewport.Width - _charWidth * 8), Math.Max(_rowHeight, _viewport.Height - _rowHeight));

    public Size Extent => _extent;

    public Size Viewport => _viewport;

    public Vector Offset
    {
        get => _offset;
        set
        {
            var clamped = new Vector(
                Math.Clamp(value.X, 0, Math.Max(0, _extent.Width - _viewport.Width)),
                Math.Clamp(value.Y, 0, Math.Max(0, _extent.Height - _viewport.Height)));
            if (clamped != _offset)
            {
                _offset = clamped;
                InvalidateVisual();
                RaiseScrollInvalidated(EventArgs.Empty);
            }
        }
    }

    public event EventHandler? ScrollInvalidated
    {
        add => _scrollInvalidated += value;
        remove => _scrollInvalidated -= value;
    }

    public bool BringIntoView(Control target, Rect targetRect) => false;

    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    public void RaiseScrollInvalidated(EventArgs e) => _scrollInvalidated?.Invoke(this, e);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OutlineProperty)
        {
            ClearSelection();
            _matches = [];
            _currentMatch = -1;
            UpdateExtent();
        }
        else if (change.Property == FontFamilyProperty || change.Property == FontSizeProperty || change.Property == ShowTimesProperty)
        {
            Measure();
            UpdateExtent();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Measure();
        return new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_viewport != finalSize)
        {
            _viewport = finalSize;
            UpdateExtent();
        }

        return finalSize;
    }

    /// <summary>Recomputes the scroll extent after the rows changed (a group folded or opened).</summary>
    public void UpdateExtent()
    {
        var outline = Outline;
        var rows = outline?.Rows.Count ?? 0;
        var width = outline is null ? 0 : TextLeft(outline.Document) + (outline.Document.MaxLength * _charWidth) + Gap;
        var extent = new Size(width, rows * _rowHeight);
        var changed = extent != _extent;
        _extent = extent;
        Offset = _offset; // clamps to the new extent
        if (changed)
        {
            RaiseScrollInvalidated(EventArgs.Empty);
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } background)
        {
            context.FillRectangle(background, bounds);
        }

        if (Outline is not { } outline || outline.Rows.Count == 0)
        {
            return;
        }

        var document = outline.Document;
        var typeface = new Typeface(FontFamily);
        var bold = new Typeface(FontFamily, weight: FontWeight.SemiBold);
        var numberWidth = NumberWidth(document);
        var timeLeft = numberWidth + Gap;
        var textLeft = TextLeft(document);
        var (first, last) = VisibleRows;
        var firstColumn = Math.Max(0, (int)(_offset.X / _charWidth));
        var columns = (int)Math.Ceiling(Math.Max(0, bounds.Width - textLeft) / _charWidth) + 2;
        var selection = Ordered();
        var matchIndex = FirstMatchFrom(outline.Rows[first]);

        using (context.PushClip(new Rect(textLeft - 2, 0, Math.Max(0, bounds.Width - textLeft + 2), bounds.Height)))
        {
            for (var row = first; row <= last; row++)
            {
                var index = outline.Rows[row];
                var line = document.Lines[index];
                var y = (row * _rowHeight) - _offset.Y;
                var shift = textLeft - _offset.X;

                // A group's title is drawn after its fold mark, and so is what is marked in it.
                var textShift = shift + FoldWidth(line);

                if (line.Kind == LogLineKind.Error && ErrorBackground is { } errorBackground)
                {
                    context.FillRectangle(errorBackground, new Rect(textLeft - 2, y, bounds.Width, _rowHeight));
                }

                if (selection is { } s && index >= s.Start.Line && index <= s.End.Line && Selection is { } selectionBrush)
                {
                    var from = index == s.Start.Line ? s.Start.Column : 0;
                    var to = index == s.End.Line ? s.End.Column : line.Text.Length + 1;
                    context.FillRectangle(selectionBrush, new Rect(textShift + (from * _charWidth), y, Math.Max(_charWidth / 2, (to - from) * _charWidth), _rowHeight));
                }

                while (matchIndex < _matches.Count && _matches[matchIndex].Line < index)
                {
                    matchIndex++;
                }

                for (var m = matchIndex; m < _matches.Count && _matches[m].Line == index; m++)
                {
                    var match = _matches[m];
                    var brush = m == _currentMatch ? CurrentMatch : Match;
                    if (brush is not null)
                    {
                        context.FillRectangle(brush, new Rect(textShift + (match.Start * _charWidth), y, match.Length * _charWidth, _rowHeight));
                    }
                }

                if (line.Kind == LogLineKind.Group && Muted is { } fold)
                {
                    DrawFold(context, fold, shift, y, outline.IsFolded(line.Group));
                }

                if (firstColumn < line.Text.Length)
                {
                    var take = Math.Min(columns, line.Text.Length - firstColumn);
                    var text = line.Text.Substring(firstColumn, take);
                    var formatted = new FormattedText(
                        text,
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        line.Kind is LogLineKind.Section or LogLineKind.Group ? bold : typeface,
                        FontSize,
                        BrushOf(line.Kind));
                    context.DrawText(formatted, new Point(textShift + (firstColumn * _charWidth), y + ((_rowHeight - formatted.Height) / 2)));
                }
            }
        }

        if (Rule is { } rule)
        {
            context.FillRectangle(rule, new Rect(textLeft - Gap / 2 - 1, 0, 1, bounds.Height));
        }

        for (var row = first; row <= last; row++)
        {
            var line = document.Lines[outline.Rows[row]];
            var y = (row * _rowHeight) - _offset.Y;
            var number = new FormattedText(
                line.Number.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                FontSize,
                Muted);
            context.DrawText(number, new Point(numberWidth - number.Width, y + ((_rowHeight - number.Height) / 2)));
            if (ShowTimes && line.Time is { } time)
            {
                var formatted = new FormattedText(time, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, Muted);
                context.DrawText(formatted, new Point(timeLeft, y + ((_rowHeight - formatted.Height) / 2)));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Outline is not { } outline || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus(NavigationMethod.Pointer);
        var (index, column, onFold) = HitTest(e.GetPosition(this));
        if (index < 0)
        {
            return;
        }

        if (onFold || (e.ClickCount == 2 && outline.IsGroupTitle(index)))
        {
            outline.Toggle(outline.Document.Lines[index].Group);
            UpdateExtent();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor is not null)
        {
            _caret = (index, column);
        }
        else
        {
            _anchor = (index, column);
            _caret = (index, column);
        }

        _selecting = true;
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_selecting)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (position.Y < 0)
        {
            Offset = _offset - new Vector(0, _rowHeight);
        }
        else if (position.Y > Bounds.Height)
        {
            Offset = _offset + new Vector(0, _rowHeight);
        }

        var (index, column, _) = HitTest(position);
        if (index >= 0)
        {
            _caret = (index, column);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _selecting = false;
        e.Pointer.Capture(null);
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        var page = PageScrollSize;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.PageDown, KeyModifiers.None):
                Offset = _offset + new Vector(0, page.Height);
                break;
            case (Key.PageUp, KeyModifiers.None):
                Offset = _offset - new Vector(0, page.Height);
                break;
            case (Key.Home, KeyModifiers.None or KeyModifiers.Control):
                ScrollToEdge(end: false);
                break;
            case (Key.End, KeyModifiers.None or KeyModifiers.Control):
                ScrollToEdge(end: true);
                break;
            case (Key.Right, KeyModifiers.None):
                Offset = _offset + new Vector(ScrollSize.Width, 0);
                break;
            case (Key.Left, KeyModifiers.None):
                Offset = _offset - new Vector(ScrollSize.Width, 0);
                break;
            case (Key.A, KeyModifiers.Control):
                SelectAll();
                break;
            case (Key.C, KeyModifiers.Control) when HasTextSelection:
                e.Handled = true;
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(SelectedText());
                }

                return;
            default:
                return;
        }

        e.Handled = true;
    }

    // The document index, column and whether the point is on a group's fold mark; index -1 off every row.
    private (int Index, int Column, bool OnFold) HitTest(Point point)
    {
        if (Outline is not { Rows.Count: > 0 } outline)
        {
            return (-1, 0, false);
        }

        var row = Math.Clamp((int)((point.Y + _offset.Y) / _rowHeight), 0, outline.Rows.Count - 1);
        var index = outline.Rows[row];
        var line = outline.Document.Lines[index];
        var textLeft = TextLeft(outline.Document);
        var x = point.X - textLeft + _offset.X;
        var fold = FoldWidth(line);
        var onFold = line.Kind == LogLineKind.Group && x >= 0 && x < fold;
        var column = Math.Clamp((int)Math.Round((x - fold) / _charWidth), 0, line.Text.Length);
        return (index, column, onFold);
    }

    private ((int Line, int Column) Start, (int Line, int Column) End)? Ordered()
    {
        if (_anchor is not { } a || _caret is not { } c || a == c)
        {
            return null;
        }

        return a.Line < c.Line || (a.Line == c.Line && a.Column <= c.Column) ? (a, c) : (c, a);
    }

    private int FirstMatchFrom(int index)
    {
        int low = 0, high = _matches.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_matches[middle].Line < index)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private IBrush? BrushOf(LogLineKind kind) => kind switch
    {
        LogLineKind.Error => Error,
        LogLineKind.Warning => Warning,
        LogLineKind.Command => Command,
        LogLineKind.Debug => Muted,
        LogLineKind.Plain or LogLineKind.Section or LogLineKind.Group or LogLineKind.EndGroup => Foreground,
    };

    private void DrawFold(DrawingContext context, IBrush brush, double left, double top, bool folded)
    {
        var size = Math.Min(_charWidth, _rowHeight) * 0.9;
        var x = left + (_charWidth - size / 2) / 2;
        var y = top + (_rowHeight - size) / 2;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (folded)
            {
                g.BeginFigure(new Point(x, y), true);
                g.LineTo(new Point(x + size * 0.6, y + size / 2));
                g.LineTo(new Point(x, y + size));
            }
            else
            {
                g.BeginFigure(new Point(x - size * 0.1, y + size * 0.2), true);
                g.LineTo(new Point(x + size * 0.7, y + size * 0.2));
                g.LineTo(new Point(x + size * 0.3, y + size * 0.8));
            }

            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);
    }

    private double NumberWidth(LogDocument document)
    {
        var last = document.Lines.Count == 0 ? 1 : document.Lines[^1].Number;
        var digits = Math.Max(3, last.ToString(CultureInfo.InvariantCulture).Length);
        return Gap + (digits * _charWidth);
    }

    // The room before a group's title for its fold mark; 0 on every other line.
    private double FoldWidth(LogLine line) => line.Kind == LogLineKind.Group ? 2 * _charWidth : 0;

    private double TextLeft(LogDocument document) =>
        NumberWidth(document) + Gap + (ShowTimes && document.HasTimes ? (8 * _charWidth) + Gap : 0);

    private void Measure()
    {
        if (FontSize <= 0)
        {
            return;
        }

        var sample = new FormattedText("0000000000", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily), FontSize, null);
        _charWidth = Math.Max(1, sample.WidthIncludingTrailingWhitespace / 10);
        _rowHeight = Math.Ceiling(FontSize * RowHeightFactor);
    }
}
