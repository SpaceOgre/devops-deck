using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The part of the Pull requests page's view and filter row a child is, set with
/// <c>PullRequestFilterRow.Part</c>.</summary>
public enum FilterRowPart
{
    /// <summary>Not laid out by the panel (no space).</summary>
    None,

    /// <summary>The view picker: its content's width, within the panel's minimum and maximum.</summary>
    ViewPicker,

    /// <summary>The filter box: fills what is left.</summary>
    Search,

    /// <summary>Filters and Clear, right of the filter box.</summary>
    FilterButtons,

    /// <summary>Save view…, Rename… and Delete…, at the right end.</summary>
    ViewButtons,
}

/// <summary>
/// Lays out the Pull requests page's view picker, filter box and their buttons. On one row when the width allows it:
/// the picker at its content's width (at least <see cref="PickerMinWidth"/>, at most <see cref="PickerMaxWidth"/>, past
/// which its text trims), the filter box filling the rest (at least <see cref="SearchMinWidth"/>), then the filter
/// buttons and the view buttons. Narrower, two rows: the picker filling the first beside the view buttons, the filter
/// box filling the second beside the filter buttons. The keyboard order follows what is shown: left to right on one
/// row, row by row on two (<see cref="IsOneRow"/>).
/// </summary>
public sealed class PullRequestFilterRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PullRequestFilterRow, double>(nameof(Spacing));

    public static readonly StyledProperty<double> PickerMinWidthProperty =
        AvaloniaProperty.Register<PullRequestFilterRow, double>(nameof(PickerMinWidth));

    public static readonly StyledProperty<double> PickerMaxWidthProperty =
        AvaloniaProperty.Register<PullRequestFilterRow, double>(nameof(PickerMaxWidth), double.PositiveInfinity);

    public static readonly StyledProperty<double> SearchMinWidthProperty =
        AvaloniaProperty.Register<PullRequestFilterRow, double>(nameof(SearchMinWidth));

    /// <summary>Which part a child is.</summary>
    public static readonly AttachedProperty<FilterRowPart> PartProperty =
        AvaloniaProperty.RegisterAttached<PullRequestFilterRow, Control, FilterRowPart>("Part");

    public PullRequestFilterRow() => KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);

    static PullRequestFilterRow()
    {
        AffectsMeasure<PullRequestFilterRow>(SpacingProperty, PickerMinWidthProperty, PickerMaxWidthProperty, SearchMinWidthProperty);
        AffectsParentMeasure<PullRequestFilterRow>(PartProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double PickerMinWidth
    {
        get => GetValue(PickerMinWidthProperty);
        set => SetValue(PickerMinWidthProperty, value);
    }

    public double PickerMaxWidth
    {
        get => GetValue(PickerMaxWidthProperty);
        set => SetValue(PickerMaxWidthProperty, value);
    }

    public double SearchMinWidth
    {
        get => GetValue(SearchMinWidthProperty);
        set => SetValue(SearchMinWidthProperty, value);
    }

    /// <summary>Whether the last layout put everything on one row (else two).</summary>
    public bool IsOneRow { get; private set; } = true;

    public static FilterRowPart GetPart(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(PartProperty);
    }

    public static void SetPart(Control control, FilterRowPart value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(PartProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var picker = Find(FilterRowPart.ViewPicker);
        var search = Find(FilterRowPart.Search);
        var filters = Find(FilterRowPart.FilterButtons);
        var views = Find(FilterRowPart.ViewButtons);
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);

        foreach (var child in Children)
        {
            if (GetPart(child) == FilterRowPart.None)
            {
                child.Measure(default);
            }
        }

        picker?.Measure(unbounded);
        filters?.Measure(unbounded);
        views?.Measure(unbounded);

        var layout = Plan(availableSize.Width, picker, filters, views);
        UseOneRow(layout.OneRow, picker, search, filters, views);

        if (layout.OneRow)
        {
            picker?.Measure(new Size(layout.PickerWidth, availableSize.Height));
            search?.Measure(new Size(layout.SearchWidth, availableSize.Height));
            var height = Math.Max(Math.Max(HeightOf(picker), HeightOf(search)), Math.Max(HeightOf(filters), HeightOf(views)));
            return new Size(double.IsInfinity(availableSize.Width) ? layout.Total : availableSize.Width, height);
        }

        picker?.Measure(new Size(layout.PickerWidth, availableSize.Height));
        search?.Measure(new Size(layout.SearchWidth, availableSize.Height));
        var first = Math.Max(HeightOf(picker), HeightOf(views));
        var second = Math.Max(HeightOf(search), HeightOf(filters));
        return new Size(availableSize.Width, first + Spacing + second);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var picker = Find(FilterRowPart.ViewPicker);
        var search = Find(FilterRowPart.Search);
        var filters = Find(FilterRowPart.FilterButtons);
        var views = Find(FilterRowPart.ViewButtons);

        foreach (var child in Children)
        {
            if (GetPart(child) == FilterRowPart.None)
            {
                child.Arrange(default);
            }
        }

        var layout = Plan(finalSize.Width, picker, filters, views);
        UseOneRow(layout.OneRow, picker, search, filters, views);

        if (layout.OneRow)
        {
            var height = finalSize.Height;
            var x = 0.0;
            x = Place(picker, x, 0, layout.PickerWidth, height);
            x = Place(search, x, 0, layout.SearchWidth, height);
            x = Place(filters, x, 0, WidthOf(filters), height);
            Place(views, x, 0, WidthOf(views), height);
            return finalSize;
        }

        var first = Math.Max(HeightOf(picker), HeightOf(views));
        var second = Math.Max(HeightOf(search), HeightOf(filters));
        var right = finalSize.Width;
        Place(picker, 0, 0, layout.PickerWidth, first);
        Place(views, right - WidthOf(views), 0, WidthOf(views), first);
        Place(search, 0, first + Spacing, layout.SearchWidth, second);
        Place(filters, right - WidthOf(filters), first + Spacing, WidthOf(filters), second);
        return finalSize;
    }

    private Layout Plan(double width, Control? picker, Control? filters, Control? views)
    {
        var pickerWidth = picker is null ? 0 : Math.Clamp(picker.DesiredSize.Width, PickerMinWidth, Math.Max(PickerMinWidth, PickerMaxWidth));
        var fixedParts = new[] { picker is null ? 0 : pickerWidth, WidthOf(filters), WidthOf(views) };
        var shown = fixedParts.Count(w => w > 0) + 1; // the filter box always counts.
        var total = fixedParts.Sum() + SearchMinWidth + Spacing * (shown - 1);

        if (double.IsInfinity(width) || width >= total)
        {
            var searchWidth = double.IsInfinity(width) ? SearchMinWidth : width - (total - SearchMinWidth);
            return new Layout(true, pickerWidth, searchWidth, total);
        }

        var firstRowPicker = Math.Max(0, width - Gap(views));
        var secondRowSearch = Math.Max(0, width - Gap(filters));
        return new Layout(false, firstRowPicker, secondRowSearch, total);
    }

    // The width a part takes beside a filling one: its own and the spacing before it, nothing when it is not shown.
    private double Gap(Control? part) => WidthOf(part) > 0 ? WidthOf(part) + Spacing : 0;

    private double Place(Control? part, double x, double y, double width, double height)
    {
        if (part is null)
        {
            return x;
        }

        part.Arrange(new Rect(x, y, width, height));
        return width > 0 ? x + width + Spacing : x;
    }

    // Keyboard order: picker, filter box, filter buttons, view buttons on one row; picker, view buttons, filter box,
    // filter buttons on two.
    private void UseOneRow(bool oneRow, Control? picker, Control? search, Control? filters, Control? views)
    {
        IsOneRow = oneRow;
        SetOrder(picker, 0);
        SetOrder(search, oneRow ? 1 : 2);
        SetOrder(filters, oneRow ? 2 : 3);
        SetOrder(views, oneRow ? 3 : 1);
    }

    private static void SetOrder(Control? part, int index)
    {
        if (part is null)
        {
            return;
        }

        // A tab index orders only the stops and groups inside a group, so the panel and each button group are local
        // groups: Tab goes through a group in its own order, then on to the next by index.
        if (!part.Focusable && KeyboardNavigation.GetTabNavigation(part) != KeyboardNavigationMode.Local)
        {
            KeyboardNavigation.SetTabNavigation(part, KeyboardNavigationMode.Local);
        }

        if (KeyboardNavigation.GetTabIndex(part) != index)
        {
            KeyboardNavigation.SetTabIndex(part, index);
        }
    }

    private Control? Find(FilterRowPart part)
    {
        foreach (var child in Children)
        {
            if (GetPart(child) == part)
            {
                return child.IsVisible ? child : null;
            }
        }

        return null;
    }

    private static double WidthOf(Control? part) => part?.DesiredSize.Width ?? 0;

    private static double HeightOf(Control? part) => part?.DesiredSize.Height ?? 0;

    private readonly record struct Layout(bool OneRow, double PickerWidth, double SearchWidth, double Total);
}
