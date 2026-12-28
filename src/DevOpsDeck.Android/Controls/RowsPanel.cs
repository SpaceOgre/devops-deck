using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The rows of a file inside a <see cref="ScrollViewer"/>. Avalonia's own list guesses the height of rows that are not
/// built from those that are; between lines of 20 and comments of 200 that guess moves the screen while it is scrolled.
/// Here a line's height is known, and every comment and gap (few) is built and measured from the start, so nothing is
/// guessed; only wrapped lines are, and the scroll viewer keeps what is on the screen in its place when one turns out
/// otherwise (<see cref="ScrollViewer.RegisterAnchorCandidate"/>).
/// </summary>
internal sealed class RowsPanel : Panel
{
    private readonly ScrollViewer _scroll;
    private readonly Func<FileRow, Control> _draw;
    private readonly Func<CodeRow, double, double> _lineHeight;
    private List<Item> _items = [];
    private double _width;

    /// <param name="scroll">What it is in.</param>
    /// <param name="draw">Draws a row.</param>
    /// <param name="lineHeight">A line's height at a width; an estimate is enough when lines wrap.</param>
    internal RowsPanel(ScrollViewer scroll, Func<FileRow, Control> draw, Func<CodeRow, double, double> lineHeight)
    {
        _scroll = scroll;
        _draw = draw;
        _lineHeight = lineHeight;
        scroll.ScrollChanged += (_, _) => Build(whenNeeded: true);
    }

    /// <summary>Shows <paramref name="rows"/>, keeping the rows that are the same at the start and at the end.</summary>
    internal void Show(IReadOnlyList<FileRow> rows)
    {
        var start = 0;
        while (start < rows.Count && start < _items.Count && Equals(rows[start], _items[start].Row))
        {
            start++;
        }

        var end = 0;
        while (end < rows.Count - start && end < _items.Count - start && Equals(rows[^(end + 1)], _items[^(end + 1)].Row))
        {
            end++;
        }

        if (start == rows.Count && rows.Count == _items.Count)
        {
            return;
        }

        foreach (var gone in _items.Take(start..^end))
        {
            Remove(gone);
        }

        _items = [.. _items.Take(start), .. rows.Take(start..^end).Select(r => new Item(r)), .. _items.TakeLast(end)];
        Again();
    }

    /// <summary>Draws the lines of code again, as their looks changed, with the same row at the top of the screen.</summary>
    internal void RedrawLines()
    {
        var first = _items.FirstOrDefault(i => i.Top + i.Height > _scroll.Offset.Y);
        foreach (var item in _items.Where(i => i.Row is CodeRow))
        {
            Remove(item);
            item.Height = 0;
        }

        Again();
        if (first is { Top: > 0 })
        {
            _scroll.UpdateLayout();
            _scroll.Offset = new Vector(0, first.Top);
        }
    }

    /// <summary>Draws the lines that <paramref name="wanted"/> accepts again; they stay as high as they are.</summary>
    internal void Redraw(Func<CodeRow, bool> wanted)
    {
        var any = false;
        foreach (var item in _items.Where(i => i.Control is not null && i.Row is CodeRow line && wanted(line)))
        {
            Remove(item);
            any = true;
        }

        if (any)
        {
            Again();
        }
    }

    /// <summary>How far down the screen is.</summary>
    internal double Offset => _scroll.Offset.Y;

    /// <summary>Where the row at <paramref name="index"/> begins.</summary>
    internal double TopOf(int index) => _items[index].Top;

    /// <summary>The first line of code on the screen, and how far under its top it begins (negative: it began above).</summary>
    internal (int Row, double Y)? TopLine()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i] is { Row: CodeRow } item && item.Top + item.Height > _scroll.Offset.Y)
            {
                return (i, item.Top - _scroll.Offset.Y);
            }
        }

        return null;
    }

    /// <summary>Scrolls to <paramref name="offset"/>, as far as there is something; returns where it came to.</summary>
    internal double MoveTo(double offset)
    {
        _scroll.UpdateLayout();
        _scroll.Offset = new Vector(0, Math.Max(0, offset));
        _scroll.UpdateLayout();
        return _scroll.Offset.Y;
    }

    /// <summary>Scrolls to the first row that <paramref name="wanted"/> accepts, with some of what is above it.</summary>
    /// <param name="wanted">Which row.</param>
    /// <param name="onlyWhenOut">Stay when the whole row is on the screen.</param>
    internal void ScrollTo(Func<FileRow, bool> wanted, bool onlyWhenOut = false)
    {
        _scroll.UpdateLayout();
        if (_items.FirstOrDefault(i => wanted(i.Row)) is { } item
            && !(onlyWhenOut && item.Top >= _scroll.Offset.Y && item.Top + item.Height <= _scroll.Offset.Y + _scroll.Viewport.Height))
        {
            _scroll.Offset = new Vector(0, Math.Max(0, item.Top - (_scroll.Viewport.Height / 4)));
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_width != availableSize.Width)
        {
            // Turning the phone changes how wrapped lines and comments break: the line at the top stays there.
            if (_width > 0 && _scroll.Offset.Y > 0 && TopLine() is { } top)
            {
                var line = _items[top.Row];
                Dispatcher.UIThread.Post(() =>
                {
                    if (_items.Contains(line))
                    {
                        MoveTo(line.Top - top.Y);
                    }
                }, DispatcherPriority.Background);
            }

            _width = availableSize.Width;
            foreach (var item in _items.Where(i => i.Row is CodeRow))
            {
                item.Height = 0;
            }

            Place();
            Build(whenNeeded: false);
        }

        foreach (var item in _items)
        {
            if (item.Control is { } control)
            {
                control.Measure(new Size(_width, double.PositiveInfinity));
                item.Height = control.DesiredSize.Height;
            }
        }

        Place();
        return new Size(_width, _items.Count == 0 ? 0 : _items[^1].Top + _items[^1].Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var item in _items)
        {
            item.Control?.Arrange(new Rect(0, item.Top, finalSize.Width, item.Height));
        }

        return finalSize;
    }

    private void Again()
    {
        Place();
        Build(whenNeeded: false);
        InvalidateMeasure();
    }

    private void Place()
    {
        var top = 0.0;
        foreach (var item in _items)
        {
            if (item.Height == 0 && item.Row is CodeRow line)
            {
                item.Height = _lineHeight(line, _width);
            }

            item.Top = top;
            top += item.Height;
        }
    }

    /// <summary>
    /// Builds the lines on the screen and one screen above and below it, and drops those far from it.
    /// </summary>
    /// <param name="whenNeeded">Do nothing while a quarter of a screen above and below is still there.</param>
    private void Build(bool whenNeeded)
    {
        // Before the first layout the screen's height is not known: about a tall phone's.
        var height = _scroll.Viewport.Height is > 0 and var known ? known : 900;
        var (top, bottom) = (_scroll.Offset.Y, _scroll.Offset.Y + height);
        if (whenNeeded && _items.Where(i => i.Touches(top - (height / 4), bottom + (height / 4))).All(i => i.Control is not null))
        {
            return;
        }

        foreach (var item in _items)
        {
            if (item.Control is null && (item.Row is not CodeRow || item.Touches(top - height, bottom + height)))
            {
                item.Control = _draw(item.Row);
                Children.Add(item.Control);
                _scroll.RegisterAnchorCandidate(item.Control);
            }
            else if (item.Row is CodeRow && !item.Touches(top - (2 * height), bottom + (2 * height)))
            {
                Remove(item);
            }
        }
    }

    private void Remove(Item item)
    {
        if (item.Control is { } control)
        {
            _scroll.UnregisterAnchorCandidate(control);
            Children.Remove(control);
            item.Control = null;
        }
    }

    private sealed class Item(FileRow row)
    {
        internal FileRow Row { get; } = row;

        internal Control? Control { get; set; }

        internal double Top { get; set; }

        /// <summary>Measured, or what is expected; 0: not known yet.</summary>
        internal double Height { get; set; }

        internal bool Touches(double from, double to) => Top + Height >= from && Top <= to;
    }
}
