using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// A long column of rows inside a <see cref="ScrollViewer"/>, of which only those near the screen are built. The column is
/// as high as all of them, so a scroll position, and the handle that shows it, stands for the whole list. It may be the
/// scroll viewer's content or stand in it, under other things.
/// <para>
/// Avalonia's own list guesses the height of rows that are not built from those that are, which moves the screen while it
/// is scrolled when rows differ. Here the caller says a row's height or about it, or that it is built and measured from the
/// start; what is on the screen keeps its place when one turns out otherwise
/// (<see cref="ScrollViewer.RegisterAnchorCandidate"/>).
/// </para>
/// </summary>
internal class RowsPanel<TRow> : Panel
    where TRow : notnull
{
    // Scroll viewers in which a list is about to put the row at the top back.
    private static readonly ConditionalWeakTable<ScrollViewer, object> _turning = [];

    private readonly ScrollViewer _scroll;
    private readonly Func<TRow, Control> _draw;
    private readonly Func<TRow, double, double?> _height;
    private readonly Func<TRow, object> _key;
    private readonly Func<TRow, int, TRow>? _again;
    private List<Item> _items = [];
    private double _width;

    /// <param name="scroll">What it is in.</param>
    /// <param name="draw">Draws a row.</param>
    /// <param name="height">About how high a row is at a width; null for one that is built from the start.</param>
    /// <param name="key">Which row one is: a row read again keeps the height it had. Itself, when not given.</param>
    /// <param name="again">
    /// A row under another key, for the second time a key comes, and so on. For rows whose control is kept by their key: one
    /// control cannot stand in two places.
    /// </param>
    internal RowsPanel(ScrollViewer scroll, Func<TRow, Control> draw, Func<TRow, double, double?> height, Func<TRow, object>? key = null, Func<TRow, int, TRow>? again = null)
    {
        _scroll = scroll;
        _draw = draw;
        _height = height;
        _key = key ?? (row => row);
        _again = again;
        scroll.ScrollChanged += (_, _) => Build(whenNeeded: true);
    }

    /// <summary>All the rows, built or not.</summary>
    internal IReadOnlyList<TRow> Rows => [.. _items.Select(i => i.Row)];

    /// <summary>The row at <paramref name="index"/>.</summary>
    internal TRow RowAt(int index) => _items[index].Row;

    /// <summary>Which row the top of the screen is in; -1 when it is above the rows or under them.</summary>
    internal int IndexAtTop()
    {
        var top = _scroll.Offset.Y - Above;
        return top < 0 ? -1 : _items.FindIndex(i => i.Top + i.Height > top);
    }

    // How far down in what is scrolled the rows begin.
    private double Above => _scroll.Content is Visual content && content != this ? this.TranslatePoint(default, content)?.Y ?? 0 : 0;

    /// <summary>Shows <paramref name="rows"/>, keeping the rows that are the same at the start and at the end.</summary>
    internal void Show(IReadOnlyList<TRow> rows)
    {
        rows = Apart(rows);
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

        // The data decides what a key is: one that comes twice keeps the first height.
        var heights = new Dictionary<object, double>();
        foreach (var item in _items.Skip(start).SkipLast(end))
        {
            heights.TryAdd(_key(item.Row), item.Height);
        }

        var changed = rows.Take(start..^end).Select(r => new Item(r) { Height = heights.GetValueOrDefault(_key(r)) });
        _items = [.. _items.Take(start), .. changed, .. _items.TakeLast(end)];
        Again();
    }

    private IReadOnlyList<TRow> Apart(IReadOnlyList<TRow> rows)
    {
        if (_again is not { } again)
        {
            return rows;
        }

        var times = new Dictionary<object, int>();
        return [.. rows.Select(row =>
        {
            var key = _key(row);
            var time = times.GetValueOrDefault(key);
            times[key] = time + 1;
            return time == 0 ? row : again(row, time);
        })];
    }

    /// <summary>Draws the rows that <paramref name="wanted"/> accepts afresh, their heights not known, with the same row at the top of the screen.</summary>
    protected void Reheight(Func<TRow, bool> wanted)
    {
        var at = _scroll.Offset.Y - Above;
        var first = _items.FirstOrDefault(i => i.Top + i.Height > at);
        foreach (var item in _items.Where(i => wanted(i.Row)))
        {
            Remove(item);
            item.Height = 0;
        }

        Again();
        if (first is { Top: > 0 })
        {
            _scroll.UpdateLayout();
            _scroll.Offset = new Vector(0, first.Top + Above);
        }
    }

    /// <summary>Draws the rows that <paramref name="wanted"/> accepts again; they stay as high as they are.</summary>
    protected void RedrawWhere(Func<TRow, bool> wanted)
    {
        var any = false;
        foreach (var item in _items.Where(i => i.Control is not null && wanted(i.Row)))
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
    internal void ScrollTo(Func<TRow, bool> wanted, bool onlyWhenOut = false)
    {
        _scroll.UpdateLayout();
        var top = _scroll.Offset.Y - Above;
        if (_items.FirstOrDefault(i => wanted(i.Row)) is { } item
            && !(onlyWhenOut && item.Top >= top && item.Top + item.Height <= top + _scroll.Viewport.Height))
        {
            _scroll.Offset = new Vector(0, Math.Max(0, item.Top + Above - (_scroll.Viewport.Height / 4)));
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var control in Children)
        {
            _scroll.RegisterAnchorCandidate(control);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var control in Children)
        {
            _scroll.UnregisterAnchorCandidate(control);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_width != availableSize.Width)
        {
            if (_width > 0)
            {
                KeepTop();
            }

            _width = availableSize.Width;
            foreach (var item in _items.Where(i => _height(i.Row, _width) is not null))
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

    // Turning the phone changes how wrapped rows break, and their heights are guessed again: the row at the top of the
    // screen stays there. One of the lists in a scroll viewer sees to it, the first with a row on the screen.
    private void KeepTop()
    {
        var (offset, above) = (_scroll.Offset.Y, Above);
        if (offset <= 0
            || _items.FirstOrDefault(i => i.Top + above + i.Height > offset) is not { } top
            || top.Top + above >= offset + _scroll.Viewport.Height
            || !_turning.TryAdd(_scroll, this))
        {
            return;
        }

        var y = top.Top + above - offset;
        Dispatcher.UIThread.Post(() =>
        {
            _turning.Remove(_scroll);
            if (!_items.Contains(top))
            {
                return;
            }

            // The rows built on the way there are higher or lower than was guessed, so it is looked at again. A row that is
            // now too low to have begun so far above the screen stays at its top.
            double Wanted() => top.Top + Above - Math.Max(y, 1 - top.Height);
            for (var tries = 0; tries < 4; tries++)
            {
                MoveTo(Wanted());
                _scroll.UpdateLayout();
                if (Math.Abs(_scroll.Offset.Y - Wanted()) < 1)
                {
                    break;
                }
            }
        }, DispatcherPriority.Background);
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
            if (item.Height == 0)
            {
                item.Height = _height(item.Row, _width) ?? 0;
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
        var from = _scroll.Offset.Y - Above;
        var (top, bottom) = (from, from + height);
        if (whenNeeded && _items.Where(i => i.Touches(top - (height / 4), bottom + (height / 4))).All(i => i.Control is not null))
        {
            return;
        }

        // Where the next row's control goes: in the rows' order, which a screen reader and the focus follow.
        var at = 0;
        foreach (var item in _items)
        {
            var isLazy = _height(item.Row, _width) is not null;
            if (item.Control is null && (!isLazy || item.Touches(top - height, bottom + height)))
            {
                item.Control = _draw(item.Row);
                Children.Insert(at, item.Control);
                // The scroll viewer takes only what is in it: rows drawn before that are told of when they get there.
                if (this.FindAncestorOfType<ScrollContentPresenter>() is not null)
                {
                    _scroll.RegisterAnchorCandidate(item.Control);
                }
            }
            else if (isLazy && !item.Touches(top - (2 * height), bottom + (2 * height)))
            {
                Remove(item);
            }

            if (item.Control is not null)
            {
                at++;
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

    private sealed class Item(TRow row)
    {
        internal TRow Row { get; } = row;

        internal Control? Control { get; set; }

        internal double Top { get; set; }

        /// <summary>Measured, or what is expected; 0: not known yet.</summary>
        internal double Height { get; set; }

        internal bool Touches(double from, double to) => Top + Height >= from && Top <= to;
    }
}

/// <summary>
/// The rows of a file. A line's height is known; every comment and gap (few) is built and measured from the start, so
/// only wrapped lines are guessed.
/// </summary>
/// <param name="scroll">What it is in.</param>
/// <param name="draw">Draws a row.</param>
/// <param name="lineHeight">A line's height at a width; an estimate is enough when lines wrap.</param>
internal sealed class RowsPanel(ScrollViewer scroll, Func<FileRow, Control> draw, Func<CodeRow, double, double> lineHeight)
    : RowsPanel<FileRow>(scroll, draw, (row, width) => row is CodeRow line ? lineHeight(line, width) : null)
{
    /// <summary>The number of the line of code at the top of the screen, as a scroll handle says it; null when there is none.</summary>
    internal string? LineAtTop => TopLine() is { } top && RowAt(top.Row) is CodeRow { Number.Length: > 0 } line ? $"Line {line.Number}" : null;

    /// <summary>Draws the lines of code again, as their looks changed, with the same row at the top of the screen.</summary>
    internal void RedrawLines() => Reheight(row => row is CodeRow);

    /// <summary>Draws the lines that <paramref name="wanted"/> accepts again; they stay as high as they are.</summary>
    internal void Redraw(Func<CodeRow, bool> wanted) => RedrawWhere(row => row is CodeRow line && wanted(line));

    /// <summary>Draws the comment threads again, as what they show of their likes is another.</summary>
    internal void RedrawThreads() => RedrawWhere(row => row is ThreadRow);
}

/// <summary>
/// A row of a list on a screen, drawn when it comes near: the same as <see cref="Screens.ScreenView"/>'s parts, by its
/// name and what it is drawn from.
/// </summary>
/// <param name="Name">The part's name.</param>
/// <param name="From">What it is drawn from.</param>
/// <param name="Draw">Draws it.</param>
/// <param name="Of">What the list may ask it about.</param>
internal sealed record LazyPart(string Name, object?[] From, Func<Control> Draw, object? Of = null)
{
    public bool Equals(LazyPart? other) => other is not null && Name == other.Name && From.SequenceEqual(other.From);

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    /// <summary>The part under another name, for the <paramref name="time"/>th time it comes again in one list.</summary>
    internal LazyPart Again(int time) => this with { Name = $"{Name}\n{time}" };
}
