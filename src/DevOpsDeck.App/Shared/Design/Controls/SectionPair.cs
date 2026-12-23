using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Two sections of a pane, such as Checks and Reviewers: beside each other in halves while each gets
/// <see cref="MinSectionWidth"/>, else the second under the first. One that is not there leaves the other the whole width.
/// </summary>
public class SectionPair : Panel
{
    public static readonly StyledProperty<double> MinSectionWidthProperty =
        AvaloniaProperty.Register<SectionPair, double>(nameof(MinSectionWidth));

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<SectionPair, double>(nameof(ColumnSpacing));

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<SectionPair, double>(nameof(RowSpacing));

    static SectionPair()
    {
        AffectsMeasure<SectionPair>(MinSectionWidthProperty, ColumnSpacingProperty, RowSpacingProperty);
    }

    public double MinSectionWidth
    {
        get => GetValue(MinSectionWidthProperty);
        set => SetValue(MinSectionWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>The narrowest width at which two sections stand beside each other.</summary>
    public static double BesideFrom(double minSection, double spacing) => (2 * minSection) + spacing;

    protected override Size MeasureOverride(Size availableSize)
    {
        // The parts are placed again after every measure (see TitleFirstRowPanel).
        InvalidateArrange();

        var sections = Sections();
        var beside = IsBeside(availableSize.Width, sections.Count);
        var width = beside ? Half(availableSize.Width) : availableSize.Width;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
        }

        var sizes = sections.Select(s => s.DesiredSize).ToList();
        return sizes.Count == 0 ? default
            : beside ? new Size(availableSize.Width, sizes.Max(s => s.Height))
            : new Size(sizes.Max(s => s.Width), sizes.Sum(s => s.Height) + ((sizes.Count - 1) * RowSpacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var sections = Sections();
        var beside = IsBeside(finalSize.Width, sections.Count);
        var (x, y) = (0.0, 0.0);
        foreach (var section in sections)
        {
            var height = beside ? finalSize.Height : section.DesiredSize.Height;
            section.Arrange(new Rect(x, y, beside && x == 0 ? Half(finalSize.Width) : finalSize.Width - x, height));
            (x, y) = beside ? (x + Half(finalSize.Width) + ColumnSpacing, y) : (x, y + height + RowSpacing);
        }

        return finalSize;
    }

    private List<Control> Sections() => [.. Children.Where(c => c.IsVisible)];

    private bool IsBeside(double width, int count) => count == 2 && !double.IsInfinity(width) && width >= BesideFrom(MinSectionWidth, ColumnSpacing);

    // Whole pixels, so the second section never ends a rounded pixel past the pane.
    private double Half(double width) => Math.Floor((width - ColumnSpacing) / 2);
}
