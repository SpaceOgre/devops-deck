using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Stops a detail pane's content at a readable width on a wide window: the child is laid out at most
/// <see cref="MaxContentWidth"/> wide (inside its own margin, so the pane's insets stay as they are), at the left, and
/// the rest of the decorator's width stays empty in the pane's surface. The decorator itself takes the whole width, so
/// a scroll viewer around it keeps its scroll bar at the pane's edge. Narrower than the maximum it is a plain decorator:
/// the child gets the same size and place as without it. The maximum is <c>Size.PaneContent.Max</c> (set by the
/// app-wide style in <c>Theme.axaml</c>).
/// </summary>
public class ReadableWidth : Decorator
{
    public static readonly StyledProperty<double> MaxContentWidthProperty =
        AvaloniaProperty.Register<ReadableWidth, double>(nameof(MaxContentWidth), double.PositiveInfinity);

    static ReadableWidth()
    {
        AffectsMeasure<ReadableWidth>(MaxContentWidthProperty);
    }

    /// <summary>The widest the child's content may be, not counting the child's own margin.</summary>
    public double MaxContentWidth
    {
        get => GetValue(MaxContentWidthProperty);
        set => SetValue(MaxContentWidthProperty, value);
    }

    /// <summary>The widest the child's slot may be: the maximum and the child's margin either side (and the padding).</summary>
    public double SlotLimit
    {
        get
        {
            var max = MaxContentWidth;
            if (double.IsNaN(max) || double.IsInfinity(max) || max <= 0)
            {
                return double.PositiveInfinity;
            }

            var margin = Child?.Margin ?? default;
            return max + margin.Left + margin.Right + Padding.Left + Padding.Right;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var desired = base.MeasureOverride(availableSize.WithWidth(Math.Min(availableSize.Width, SlotLimit)));
        return desired;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        base.ArrangeOverride(finalSize.WithWidth(Math.Min(finalSize.Width, SlotLimit)));
        return finalSize;
    }
}
