using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// One line of an app's cards on the Deployments page: <see cref="Columns"/> equally wide columns, each card in its own
/// (<see cref="ColumnProperty"/>) and all as high as the highest. A column without a card stays empty, so an environment
/// is at the same place for every app.
/// </summary>
public sealed class EnvironmentColumnsPanel : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<EnvironmentColumnsPanel, int>(nameof(Columns), 1);

    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<EnvironmentColumnsPanel, double>(nameof(Spacing));

    public static readonly StyledProperty<double> MaxColumnWidthProperty =
        AvaloniaProperty.Register<EnvironmentColumnsPanel, double>(nameof(MaxColumnWidth), double.PositiveInfinity);

    /// <summary>The card's column, from 0.</summary>
    public static readonly AttachedProperty<int> ColumnProperty = AvaloniaProperty.RegisterAttached<EnvironmentColumnsPanel, Control, int>("Column");

    /// <summary>Whether the card shows something that waits for an approval, for its edge.</summary>
    public static readonly AttachedProperty<bool> IsWaitingProperty = AvaloniaProperty.RegisterAttached<EnvironmentColumnsPanel, Control, bool>("IsWaiting");

    static EnvironmentColumnsPanel()
    {
        AffectsMeasure<EnvironmentColumnsPanel>(ColumnsProperty, SpacingProperty, MaxColumnWidthProperty);
        AffectsParentArrange<EnvironmentColumnsPanel>(ColumnProperty);
    }

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>The widest a column gets.</summary>
    public double MaxColumnWidth
    {
        get => GetValue(MaxColumnWidthProperty);
        set => SetValue(MaxColumnWidthProperty, value);
    }

    public static int GetColumn(Control control) => control?.GetValue(ColumnProperty) ?? 0;

    public static void SetColumn(Control control, int value) => control?.SetValue(ColumnProperty, value);

    public static bool GetIsWaiting(Control control) => control?.GetValue(IsWaitingProperty) == true;

    public static void SetIsWaiting(Control control, bool value) => control?.SetValue(IsWaitingProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var column = ColumnWidth(availableSize.Width);
        foreach (var child in Children)
        {
            child.Measure(new Size(column, double.PositiveInfinity));
        }

        var height = Children.Count == 0 ? 0 : Children.Max(c => c.DesiredSize.Height);
        var columns = Math.Max(1, Columns);
        return new Size(double.IsInfinity(column) ? Children.Sum(c => c.DesiredSize.Width) : (columns * column) + ((columns - 1) * Spacing), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var column = ColumnWidth(finalSize.Width);
        foreach (var child in Children)
        {
            child.Arrange(new Rect(GetColumn(child) * (column + Spacing), 0, column, finalSize.Height));
        }

        return finalSize;
    }

    // Whole pixels, so rounding never pushes the last card's edge out of the list.
    private double ColumnWidth(double width)
    {
        var columns = Math.Max(1, Columns);
        return Math.Min(MaxColumnWidth, Math.Max(0, Math.Floor((width - ((columns - 1) * Spacing)) / columns)));
    }
}
