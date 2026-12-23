using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A part of a <see cref="PriorityRowPanel"/> line that adapts to the width it is given in steps (fewer tag chips, the
/// badges' compact form) instead of trimming its text.
/// </summary>
public interface IAdaptiveWidth
{
    /// <summary>The narrowest it can be and still show something; narrower, the panel drops it.</summary>
    double MinimumWidth { get; }

    /// <summary>The width it really takes when given <paramref name="width"/> (at most that).</summary>
    double Fit(double width);
}

/// <summary>
/// Lays out one line of a list row from left to right, the parts marked <c>DockRight</c> at the right end, and when the
/// line is too narrow lets the parts give way one at a time in the order their <c>GiveWay</c> says (1 first; 0 keeps
/// its width). A part trims down to its <c>Minimum</c> (a text trims with its ellipsis, an <see cref="IAdaptiveWidth"/>
/// part steps down) and, when even that does not fit, goes (unless <c>Drops</c> is false: then it stays at its minimum
/// and the next part gives way; when every part is at its minimum and the line is still too wide, those are cut below it,
/// in the same order, so the parts that keep their width always stay inside). The title is the last to give way and
/// never drops, so "the title comes first" holds. Hidden parts take no space. The pull request row's two lines use it;
/// work item and pipeline run rows use <see cref="TitleFirstRowPanel"/>.
/// </summary>
public sealed class PriorityRowPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PriorityRowPanel, double>(nameof(Spacing));

    /// <summary>When the part gives way: 1 first, then 2, …; 0 (the default) never.</summary>
    public static readonly AttachedProperty<int> GiveWayProperty =
        AvaloniaProperty.RegisterAttached<PriorityRowPanel, Control, int>("GiveWay");

    /// <summary>
    /// The narrowest the part may trim to before it goes. NaN (the default): an <see cref="IAdaptiveWidth"/> part's own
    /// minimum, else its natural width (it can only go, not trim).
    /// </summary>
    public static readonly AttachedProperty<double> MinimumProperty =
        AvaloniaProperty.RegisterAttached<PriorityRowPanel, Control, double>("Minimum", double.NaN);

    /// <summary>Whether the part goes when its minimum does not fit (true, the default) or stays at its minimum.</summary>
    public static readonly AttachedProperty<bool> DropsProperty =
        AvaloniaProperty.RegisterAttached<PriorityRowPanel, Control, bool>("Drops", true);

    /// <summary>Whether the part sits at the right end of the line (the age, badges), after the parts on the left.</summary>
    public static readonly AttachedProperty<bool> DockRightProperty =
        AvaloniaProperty.RegisterAttached<PriorityRowPanel, Control, bool>("DockRight");

    private readonly Dictionary<Control, double> _widths = [];

    static PriorityRowPanel()
    {
        AffectsMeasure<PriorityRowPanel>(SpacingProperty);
        AffectsParentMeasure<PriorityRowPanel>(GiveWayProperty, MinimumProperty, DropsProperty, DockRightProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static int GetGiveWay(Control control) => Checked(control).GetValue(GiveWayProperty);

    public static void SetGiveWay(Control control, int value) => Checked(control).SetValue(GiveWayProperty, value);

    public static double GetMinimum(Control control) => Checked(control).GetValue(MinimumProperty);

    public static void SetMinimum(Control control, double value) => Checked(control).SetValue(MinimumProperty, value);

    public static bool GetDrops(Control control) => Checked(control).GetValue(DropsProperty);

    public static void SetDrops(Control control, bool value) => Checked(control).SetValue(DropsProperty, value);

    public static bool GetDockRight(Control control) => Checked(control).GetValue(DockRightProperty);

    public static void SetDockRight(Control control, bool value) => Checked(control).SetValue(DockRightProperty, value);

    /// <summary>The width each part got in the last layout (0: dropped or hidden), for tests.</summary>
    public double WidthOf(Control child) => _widths.GetValueOrDefault(child);

    protected override Size MeasureOverride(Size availableSize)
    {
        // The parts are placed again after every measure (see TitleFirstRowPanel).
        InvalidateArrange();

        var parts = Children.Where(c => c.IsVisible).ToList();
        foreach (var child in parts)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }

        var natural = parts.ToDictionary(c => c, c => c.DesiredSize.Width);
        _widths.Clear();
        foreach (var child in Children)
        {
            _widths[child] = natural.GetValueOrDefault(child);
        }

        var overflow = Used() - availableSize.Width;
        foreach (var child in parts.Where(c => GetGiveWay(c) > 0).OrderBy(GetGiveWay))
        {
            if (overflow <= 0)
            {
                break;
            }

            var full = natural[child];
            if (full <= 0)
            {
                continue;
            }

            var minimum = Math.Clamp(MinimumOf(child), 0, full);
            if (overflow <= full - minimum)
            {
                var width = child is IAdaptiveWidth adaptive ? adaptive.Fit(full - overflow) : full - overflow;
                _widths[child] = width;
                overflow -= full - width;
            }
            else if (GetDrops(child))
            {
                _widths[child] = 0;
                overflow -= full + Spacing;
            }
            else
            {
                var width = child is IAdaptiveWidth adaptive ? adaptive.Fit(minimum) : minimum;
                _widths[child] = width;
                overflow -= full - width;
            }
        }

        // Still too wide with every part at its minimum (the crowded row at the narrowest pane): the parts that do not
        // drop are cut below their minimum, in the same order, so the parts that keep their width (id, age) stay inside.
        foreach (var child in parts.Where(c => GetGiveWay(c) > 0 && _widths[c] > 0).OrderBy(GetGiveWay))
        {
            if (overflow <= 0)
            {
                break;
            }

            var cut = Math.Min(overflow, _widths[child]);
            _widths[child] -= cut;
            overflow -= cut;
        }

        // Measure the parts that gave way again at their width, so a text lays out with its ellipsis.
        foreach (var child in parts.Where(c => _widths[c] < natural[c]))
        {
            child.Measure(new Size(_widths[child], availableSize.Height));
        }

        var height = parts.Count == 0 ? 0 : parts.Max(c => c.DesiredSize.Height);
        return new Size(double.IsInfinity(availableSize.Width) ? Used() : Math.Min(Used(), availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var child in Children)
        {
            child.ClipToBounds = true;
            if (!child.IsVisible || GetDockRight(child))
            {
                continue;
            }

            x = Place(child, x, finalSize.Height);
        }

        var right = Children.Where(c => c.IsVisible && GetDockRight(c) && _widths.GetValueOrDefault(c) > 0).ToList();
        var start = finalSize.Width - right.Sum(c => _widths[c]) - (Math.Max(0, right.Count - 1) * Spacing);
        x = Math.Max(x, start);
        foreach (var child in Children.Where(c => c.IsVisible && GetDockRight(c)))
        {
            x = Place(child, x, finalSize.Height);
        }

        return finalSize;
    }

    private double Place(Control child, double x, double height)
    {
        var width = Math.Max(0, _widths.GetValueOrDefault(child));
        var slot = new Rect(x, 0, width, height);
        child.Arrange(slot);

        // ClipToBounds clips a part to its own bounds only. A part with a size of its own (an icon's fixed Width) keeps
        // that size whatever slot it is given, centred on the slot, so a dropped one (no width) would still draw over its
        // neighbours: it is clipped to its slot as well.
        var bounds = child.Bounds;
        child.Clip = bounds.X < slot.X - 0.5 || bounds.Right > slot.Right + 0.5
            ? new RectangleGeometry(slot.Translate(new Vector(-bounds.X, -bounds.Y)))
            : null;
        return width <= 0 ? x : x + width + Spacing;
    }

    private double Used()
    {
        var shown = _widths.Where(p => p.Key.IsVisible && p.Value > 0).ToList();
        return shown.Sum(p => p.Value) + (Math.Max(0, shown.Count - 1) * Spacing);
    }

    private static double MinimumOf(Control child)
    {
        var minimum = GetMinimum(child);
        return !double.IsNaN(minimum) ? minimum
            : child is IAdaptiveWidth adaptive ? adaptive.MinimumWidth
            : child.DesiredSize.Width;
    }

    private static Control Checked(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control;
    }
}
