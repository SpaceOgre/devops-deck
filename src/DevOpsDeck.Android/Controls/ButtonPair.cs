using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>Buttons beside each other, each with the room its words need, or under each other when one of them would not fit.</summary>
internal sealed class ButtonPair : Panel
{
    private bool _isRow;

    protected override Size MeasureOverride(Size availableSize)
    {
        var needed = -Sizes.Gap;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            needed += child.DesiredSize.Width + Sizes.Gap;
        }

        needed = Math.Max(0, needed);
        _isRow = needed <= availableSize.Width;
        if (_isRow)
        {
            return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : needed, Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max());
        }

        var height = Math.Max(0, Children.Count - 1) * Sizes.Gap;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            height += child.DesiredSize.Height;
        }

        return new Size(availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // What is left over goes to all of them alike.
        var spare = Math.Max(0, finalSize.Width - Children.Sum(c => c.DesiredSize.Width) - (Sizes.Gap * (Children.Count - 1))) / Math.Max(1, Children.Count);
        var (left, top) = (0.0, 0.0);
        foreach (var child in Children)
        {
            if (_isRow)
            {
                var width = child.DesiredSize.Width + spare;
                child.Arrange(new Rect(left, 0, width, finalSize.Height));
                left += width + Sizes.Gap;
            }
            else
            {
                child.Arrange(new Rect(0, top, finalSize.Width, child.DesiredSize.Height));
                top += child.DesiredSize.Height + Sizes.Gap;
            }
        }

        return finalSize;
    }
}
