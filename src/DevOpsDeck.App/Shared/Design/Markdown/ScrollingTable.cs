using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// A table that may be wider than its room: it then has a scroll bar under it, and moves with it, with a sideways wheel or
/// touchpad, with Shift and the wheel, and to what gets the focus in it. The wheel alone scrolls the page as before.
/// A panel, not a <see cref="ScrollViewer"/>: MarkView finds selectable text only through panels.
/// </summary>
internal sealed class ScrollingTable : Panel
{
    private const double WheelStep = 48;

    private readonly Grid _table;
    private readonly ScrollBar _bar = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false, IsVisible = false };
    private readonly TableWidths _widths = new();
    private double _least;

    internal ScrollingTable(Grid table)
    {
        _table = table;
        ClipToBounds = true;
        Children.Add(table);
        Children.Add(_bar);
        _bar.ValueChanged += (_, _) => InvalidateArrange();
        AddHandler(RequestBringIntoViewEvent, (_, e) => Show(e.TargetObject as Visual, e.TargetRect));
    }

    /// <summary>How far the table is moved.</summary>
    internal double Offset => _bar.Value;

    /// <summary>How many pieces of the table's text have been measured.</summary>
    internal int Measured => _widths.Measured;

    protected override Size MeasureOverride(Size availableSize)
    {
        _least = _widths.Apply(_table, availableSize.Width);
        var wide = _least > availableSize.Width;
        _table.Measure(new Size(wide ? _least : availableSize.Width, double.PositiveInfinity));
        _bar.IsVisible = wide;
        _bar.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return new Size(Math.Min(_table.DesiredSize.Width, availableSize.Width), _table.DesiredSize.Height + _bar.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(finalSize.Width, _least);
        _bar.Maximum = width - finalSize.Width;
        _bar.ViewportSize = finalSize.Width;
        _bar.SmallChange = WheelStep;
        _bar.LargeChange = finalSize.Width;
        var height = finalSize.Height - _bar.DesiredSize.Height;
        _table.Arrange(new Rect(-_bar.Value, 0, width, height));
        _bar.Arrange(new Rect(0, height, finalSize.Width, _bar.DesiredSize.Height));
        return finalSize;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerWheelChanged(e);
        var steps = e.Delta.X != 0 ? e.Delta.X : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : 0;
        var next = Math.Clamp(_bar.Value - (steps * WheelStep), 0, _bar.Maximum);
        if (next != _bar.Value)
        {
            _bar.Value = next;
            e.Handled = true;
        }
    }

    private void Show(Visual? target, Rect part)
    {
        if (target is null || target == this || target.TransformToVisual(_table) is not { } toTable)
        {
            return;
        }

        var at = part.TransformToAABB(toTable);
        if (at.Left < _bar.Value)
        {
            _bar.Value = Math.Max(0, at.Left);
        }
        else if (at.Right > _bar.Value + Bounds.Width)
        {
            _bar.Value = Math.Min(_bar.Maximum, at.Right - Bounds.Width);
        }
    }
}
