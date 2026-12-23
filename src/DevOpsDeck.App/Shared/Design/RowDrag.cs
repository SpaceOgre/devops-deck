using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>What a page does with a row dragged in its lists (<see cref="RowDrag"/>). Items are the lists' own.</summary>
public interface IRowDragHandler
{
    /// <summary>Whether <paramref name="item"/> can be dragged.</summary>
    bool CanStart(object item);

    /// <summary>The pointer was dragged off the row of an <paramref name="item"/> that cannot be dragged: say why.</summary>
    void Refused(object item);

    /// <summary>A press on <paramref name="item"/> moved far enough to drag it; false keeps it a press.</summary>
    bool Start(object item);

    /// <summary>The pointer is over a row of one of the lists, in its upper or lower half.</summary>
    void Over(ListBox list, object overItem, bool lowerHalf);

    /// <summary>The pointer is over no row of any list.</summary>
    void Outside();

    /// <summary>As <see cref="Outside"/>, with where the pointer is, for a page with other places to drop (a name in a list).</summary>
    void OutsideAt(PointerEventArgs at) => Outside();

    /// <summary>Whether something of the page covers the rows where the pointer is: then only <see cref="OutsideAt"/> is asked.</summary>
    bool Covers(PointerEventArgs at) => false;

    /// <summary>Let go: the row goes where the last <see cref="Over"/> said, if anywhere.</summary>
    void Drop();

    /// <summary>Esc, or the pointer was taken away: nothing moves.</summary>
    void Cancel();
}

/// <summary>
/// Dragging a row with the mouse, within one list or between several: it starts once the pointer moves a few pixels with
/// the button down on a row, the lists scroll while it is held near their top or bottom edge, and Esc cancels. The pointer
/// is captured (no system drag and drop), so what a drag may do is all the page's (<see cref="IRowDragHandler"/>).
/// </summary>
public sealed class RowDrag
{
    private const double StartDistance = 4;
    private const double EdgeZone = 32;
    private const double ScrollStep = 12;
    private static readonly TimeSpan _scrollEvery = TimeSpan.FromMilliseconds(40);

    private readonly Control _root;
    private readonly IReadOnlyList<ListBox> _lists;
    private readonly IRowDragHandler _handler;
    private DispatcherTimer? _scroll;
    private PointerEventArgs? _last;
    private object? _pressed;
    private Point _pressedAt;
    private IPointer? _pointer;
    private TopLevel? _keys;
    private Cursor? _cursor;

    private RowDrag(Control root, IReadOnlyList<ListBox> lists, IRowDragHandler handler)
    {
        _root = root;
        _lists = lists;
        _handler = handler;
        root.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        root.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        root.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        root.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Direct, handledEventsToo: true);
        root.DetachedFromVisualTree += (_, _) => Cancel();
    }

    /// <summary>Whether a row is being dragged.</summary>
    public bool IsDragging { get; private set; }

    public static RowDrag Attach(Control root, IReadOnlyList<ListBox> lists, IRowDragHandler handler)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(handler);
        return new RowDrag(root, lists, handler);
    }

    /// <summary>
    /// Puts <paramref name="line"/>, a child of a <see cref="Canvas"/> laid over <paramref name="list"/>, above or under
    /// the row that shows <paramref name="item"/>; hidden when <paramref name="item"/> is null or its row is not shown.
    /// </summary>
    public static void PlaceLine(Control line, ListBox list, object? item, bool below)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(list);
        if (item is null || !list.IsEffectivelyVisible || line.Parent is not Canvas canvas
            || list.ContainerFromItem(item) is not { } row
            || row.TranslatePoint(new Point(0, below ? row.Bounds.Height : 0), canvas) is not { } at
            || at.Y < 0 || at.Y > canvas.Bounds.Height)
        {
            line.IsVisible = false;
            return;
        }

        line.IsVisible = true;
        var top = Math.Max(0, at.Y - (line.Height / 2));
        if (Math.Abs(Canvas.GetTop(line) - top) > 0.5 || double.IsNaN(Canvas.GetTop(line)))
        {
            Canvas.SetTop(line, top);
        }

        if (Math.Abs(line.Width - canvas.Bounds.Width) > 0.5 || double.IsNaN(line.Width))
        {
            line.Width = canvas.Bounds.Width;
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        if (!e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed || e.Source is not Visual source)
        {
            return;
        }

        // A button or a box on a row (the story's chevron) keeps its own press.
        if (source.GetSelfAndVisualAncestors().TakeWhile(v => v is not ListBoxItem).Any(v => v is Button or TextBox))
        {
            return;
        }

        if (source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } row
            && row.FindAncestorOfType<ListBox>() is { } list && _lists.Contains(list))
        {
            _pressed = list.ItemFromContainer(row);
            _pressedAt = e.GetPosition(_root);
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (!IsDragging)
        {
            if (_pressed is not { } item)
            {
                return;
            }

            var moved = e.GetPosition(_root) - _pressedAt;
            if (!e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed)
            {
                _pressed = null;
                return;
            }

            if (Math.Abs(moved.X) < StartDistance && Math.Abs(moved.Y) < StartDistance)
            {
                return;
            }

            if (!_handler.CanStart(item))
            {
                // A press that moved a little is still a click: why it cannot be dragged is said once it leaves the row.
                if (!IsOver(e, item))
                {
                    _pressed = null;
                    _handler.Refused(item);
                }

                return;
            }

            _pressed = null;
            if (!_handler.Start(item))
            {
                return;
            }

            Begin(e);
        }

        _last = e;
        Report();
        e.Handled = true;
    }

    // Whether the pointer is still over the row that shows the item.
    private bool IsOver(PointerEventArgs e, object item) => _lists
        .Select(l => l.ContainerFromItem(item))
        .OfType<Control>()
        .Any(row => new Rect(row.Bounds.Size).Contains(e.GetPosition(row)));

    private void Begin(PointerEventArgs e)
    {
        IsDragging = true;
        _pointer = e.Pointer;
        e.Pointer.Capture(_root);
        _cursor = _root.Cursor;
        _root.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        _keys = TopLevel.GetTopLevel(_root);
        _keys?.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _scroll = new DispatcherTimer(_scrollEvery, DispatcherPriority.Input, OnScrollTick);
        _scroll.Start();
    }

    private void End()
    {
        IsDragging = false;
        _last = null;
        _scroll?.Stop();
        _scroll = null;
        _keys?.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        _keys = null;
        _root.Cursor = _cursor;
        var pointer = _pointer;
        _pointer = null;
        pointer?.Capture(null);
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pressed = null;
        if (!IsDragging)
        {
            return;
        }

        _last = e;
        Report();
        End();
        _handler.Drop();
        e.Handled = true;
    }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e) => Cancel();

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
    }

    private void Cancel()
    {
        _pressed = null;
        if (IsDragging)
        {
            End();
            _handler.Cancel();
        }
    }

    // The row under the pointer, or none.
    private void Report()
    {
        if (_last is not { } e)
        {
            return;
        }

        if (_handler.Covers(e))
        {
            _handler.OutsideAt(e);
            return;
        }

        foreach (var list in _lists.Where(l => l.IsEffectivelyVisible))
        {
            var inList = e.GetPosition(list);
            if (!new Rect(list.Bounds.Size).Contains(inList))
            {
                continue;
            }

            foreach (var row in list.GetRealizedContainers().OfType<ListBoxItem>())
            {
                var inRow = e.GetPosition(row);
                if (row.IsVisible && inRow.Y >= 0 && inRow.Y < row.Bounds.Height && list.ItemFromContainer(row) is { } item)
                {
                    _handler.Over(list, item, inRow.Y >= row.Bounds.Height / 2);
                    return;
                }
            }
        }

        _handler.OutsideAt(e);
    }

    private void OnScrollTick(object? sender, EventArgs e)
    {
        if (_last is not { } pointer || _handler.Covers(pointer))
        {
            return;
        }

        foreach (var list in _lists.Where(l => l.IsEffectivelyVisible))
        {
            var at = pointer.GetPosition(list);
            if (at.X < 0 || at.X > list.Bounds.Width || list.FindDescendantOfType<ScrollViewer>() is not { } scroller)
            {
                continue;
            }

            var step = at.Y < EdgeZone ? -ScrollStep : at.Y > list.Bounds.Height - EdgeZone ? ScrollStep : 0;
            if (step == 0)
            {
                continue;
            }

            var offset = Math.Clamp(scroller.Offset.Y + step, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height));
            if (Math.Abs(offset - scroller.Offset.Y) > 0.5)
            {
                scroller.Offset = scroller.Offset.WithY(offset);
                list.UpdateLayout();
                Report();
            }
        }
    }
}
