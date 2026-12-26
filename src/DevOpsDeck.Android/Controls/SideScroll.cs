using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DevOpsDeck.Phone;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>How far the code text is moved sideways: one value for all rows, so line numbers stay where they are.</summary>
internal sealed class SideScroll
{
    internal event Action? Changed;

    internal double Offset { get; private set; }

    internal double Max { get; private set; }

    internal void SetMax(double max)
    {
        Max = Math.Max(0, max);
        Offset = Math.Min(Offset, Max);
        Changed?.Invoke();
    }

    /// <summary>Moves to <paramref name="offset"/>, within the text. False when nothing moved.</summary>
    internal bool MoveTo(double offset)
    {
        var next = Math.Clamp(offset, 0, Max);
        if (next == Offset)
        {
            return false;
        }

        Offset = next;
        Changed?.Invoke();
        return true;
    }
}

/// <summary>Draws its child at its full width, shifted by <see cref="SideScroll.Offset"/> and clipped.</summary>
internal sealed class Slide : Decorator
{
    private readonly SideScroll _side;

    internal Slide(SideScroll side, Control child)
    {
        _side = side;
        Child = child;
        ClipToBounds = true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Child!.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        return new Size(Math.Min(Child.DesiredSize.Width, availableSize.Width), Child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child!.Arrange(new Rect(-_side.Offset, 0, Math.Max(Child.DesiredSize.Width, finalSize.Width), finalSize.Height));
        return finalSize;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _side.Changed += InvalidateArrange;
        InvalidateArrange();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _side.Changed -= InvalidateArrange;
        base.OnDetachedFromVisualTree(e);
    }
}

/// <summary>
/// Sideways dragging and flinging over a list that scrolls vertically by itself. Avalonia 12.2.1's scroll gesture cannot
/// be used for both directions on one scroller: at the top or bottom of the list (both, when the text fits) a drag with
/// any vertical drift away from the edge is dropped before the sideways part is looked at. So the list only scrolls
/// vertically, and <see cref="DragRule"/> decides whose the finger is: sideways is taken here, the rest is left to the
/// list. Until it has decided, Avalonia's own gestures are not given the movement, so nothing scrolls yet.
/// </summary>
internal sealed class SideDrag
{
    private const double FlingDecaySeconds = 0.325;

    private readonly Control _owner;
    private readonly SideScroll _side;
    private readonly List<(long At, double X)> _samples = [];
    private IPointer? _pointer;
    private Point _start;
    private double _startOffset;
    private DragRule _rule = new();
    private int _fling;

    private SideDrag(Control owner, SideScroll side)
    {
        _owner = owner;
        _side = side;
    }

    internal static void Attach(Control owner, SideScroll side)
    {
        var drag = new SideDrag(owner, side);
        owner.AddHandler(InputElement.PointerPressedEvent, drag.Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.AddHandler(InputElement.PointerMovedEvent, drag.Moved, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.AddHandler(InputElement.PointerReleasedEvent, drag.Released, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.PointerCaptureLost += (_, e) =>
        {
            if (ReferenceEquals(e.Source, owner))
            {
                drag._pointer = null;
            }
        };
        owner.DetachedFromVisualTree += (_, _) => drag._fling++;
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        _fling++;
        if (e.Pointer.Type == PointerType.Mouse)
        {
            return;
        }

        _pointer = e.Pointer;
        _start = e.GetPosition(_owner);
        _startOffset = _side.Offset;
        _rule = new();
        _samples.Clear();
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _pointer)
        {
            return;
        }

        var at = e.GetPosition(_owner);
        var before = _rule.Way;
        var way = _rule.Moved(at.X - _start.X, at.Y - _start.Y, _startOffset > 0, _startOffset < _side.Max);
        switch (way)
        {
            case DragWay.Unknown:
                e.PreventGestureRecognition();
                break;
            case DragWay.Sideways:
                if (before != way)
                {
                    e.Pointer.Capture(_owner);
                }

                _samples.Add((System.Environment.TickCount64, at.X));
                _side.MoveTo(_startOffset + (_start.X - at.X));
                e.PreventGestureRecognition();
                e.Handled = true;
                break;
            case DragWay.Page:
                // Holding a gesture back holds it for the whole finger in Avalonia 12.2.1, until it is let go again.
                if (before != way && e.Pointer is Pointer pointer)
                {
                    pointer.IsGestureRecognitionSkipped = false;
                }

                break;
        }
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer)
        {
            return;
        }

        _pointer = null;
        if (_rule.Way != DragWay.Sideways)
        {
            return;
        }

        e.Handled = true;
        e.Pointer.Capture(null);
        var now = System.Environment.TickCount64;
        var recent = _samples.Where(s => now - s.At <= 120).ToList();
        if (recent.Count >= 2 && recent[^1].At > recent[0].At)
        {
            Fling((recent[0].X - recent[^1].X) * 1000 / (recent[^1].At - recent[0].At));
        }
    }

    // Keeps moving after the finger left, slowing down, until it stops, meets an end or a finger lands again.
    private void Fling(double velocity)
    {
        if (Math.Abs(velocity) < 100 || TopLevel.GetTopLevel(_owner) is not { } top)
        {
            return;
        }

        var run = ++_fling;
        TimeSpan? last = null;
        void Frame(TimeSpan time)
        {
            if (run != _fling)
            {
                return;
            }

            if (last is { } previous)
            {
                var seconds = (time - previous).TotalSeconds;
                if (!_side.MoveTo(_side.Offset + (velocity * seconds)) && seconds > 0)
                {
                    return;
                }

                velocity *= Math.Exp(-seconds / FlingDecaySeconds);
            }

            last = time;
            if (Math.Abs(velocity) > 20)
            {
                top.RequestAnimationFrame(Frame);
            }
        }

        top.RequestAnimationFrame(Frame);
    }
}
