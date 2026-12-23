using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Shows its first child (the full form: the badges in words) when it is given that child's width, else its second (the
/// compact form: counts and icons). In a <see cref="PriorityRowPanel"/> line it is an <see cref="IAdaptiveWidth"/> part
/// whose minimum is the compact form.
/// </summary>
public sealed class FitSwitch : Panel, IAdaptiveWidth
{
    private Control? Full => Children.Count > 0 ? Children[0] : null;

    private Control? Compact => Children.Count > 1 ? Children[1] : Full;

    /// <summary>Whether the last layout showed the compact form, for tests.</summary>
    public bool ShowsCompact { get; private set; }

    public double MinimumWidth => CompactWidth;

    private double FullWidth { get; set; }

    private double CompactWidth { get; set; }

    public double Fit(double width) => width >= FullWidth ? FullWidth : width >= CompactWidth ? CompactWidth : width;

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        Full?.Measure(infinite);
        Compact?.Measure(infinite);
        FullWidth = Full?.DesiredSize.Width ?? 0;
        CompactWidth = Compact?.DesiredSize.Width ?? 0;
        ShowsCompact = availableSize.Width < FullWidth;
        var shown = ShowsCompact ? Compact : Full;

        // A compact form that wraps (text on two lines) gets its height at the width it is given, not on one long line.
        if (ShowsCompact && shown is not null && !double.IsInfinity(availableSize.Width))
        {
            shown.Measure(availableSize);
        }

        return shown is null ? default : new Size(Math.Min(shown.DesiredSize.Width, availableSize.Width), shown.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        ShowsCompact = finalSize.Width < FullWidth - 0.5;
        var shown = ShowsCompact ? Compact : Full;
        foreach (var child in Children)
        {
            // The form not shown gets no room; clipped, so nothing of it is drawn.
            child.ClipToBounds = true;
            child.Arrange(child == shown ? new Rect(finalSize) : default);
        }

        return finalSize;
    }
}
