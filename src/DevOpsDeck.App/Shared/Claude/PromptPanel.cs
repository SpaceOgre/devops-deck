using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// The dialog's middle: its last child (the details, in a scroll viewer) below the others, which share one place (the
/// prompt box and the file box, one shown at a time). The box takes the height the details leave, but never less than its
/// <see cref="Avalonia.Layout.Layoutable.MinHeight"/>: when there is not room for both, the details get less and scroll. A
/// grid cannot do this: an <c>Auto</c> row takes all its content's height, whatever is left.
/// </summary>
public sealed class PromptPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<PromptPanel, double>(nameof(Spacing));

    static PromptPanel()
    {
        AffectsMeasure<PromptPanel>(SpacingProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
        {
            return default;
        }

        var details = Children[^1];
        var boxes = Children.Take(Children.Count - 1).ToList();
        var least = boxes.Where(b => b.IsVisible).Select(b => b.MinHeight).DefaultIfEmpty(0).Max();
        details.Measure(availableSize.WithHeight(Math.Max(0, availableSize.Height - least - Spacing)));

        var left = Math.Max(least, availableSize.Height - details.DesiredSize.Height - Spacing);
        foreach (var box in boxes)
        {
            box.Measure(availableSize.WithHeight(left));
        }

        return new Size(
            Children.Max(c => c.DesiredSize.Width),
            boxes.Select(b => b.DesiredSize.Height).DefaultIfEmpty(0).Max() + Spacing + details.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
        {
            return finalSize;
        }

        var height = Math.Min(Children[^1].DesiredSize.Height, finalSize.Height);
        var box = new Rect(0, 0, finalSize.Width, Math.Max(0, finalSize.Height - height - Spacing));
        foreach (var child in Children.Take(Children.Count - 1))
        {
            child.Arrange(box);
        }

        Children[^1].Arrange(new Rect(0, finalSize.Height - height, finalSize.Width, height));
        return finalSize;
    }
}
