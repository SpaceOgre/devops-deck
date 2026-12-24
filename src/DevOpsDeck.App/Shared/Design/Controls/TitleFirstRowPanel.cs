using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>The part of a <see cref="TitleFirstRowPanel"/> row a child is, set with <c>TitleFirstRowPanel.Role</c>.</summary>
public enum RowRole
{
    /// <summary>Not laid out by the panel (no space).</summary>
    None,

    /// <summary>The status dot or type icon at the start; keeps its width.</summary>
    Leading,

    /// <summary>The title: trims last.</summary>
    Title,

    /// <summary>
    /// The id after the title; keeps its width, and goes whole when the title beside it would be under
    /// <see cref="RowFit.MinimumTitleBesideId"/> (a run's long name): a cut id says nothing, and the row's tooltip has it.
    /// </summary>
    Id,

    /// <summary>Repository, author or assignee: trims first, then goes.</summary>
    Metadata,

    /// <summary>The badges at the right end.</summary>
    Badges,

    /// <summary>The badges' compact form, shown instead of <see cref="Badges"/> when the row is narrow. Without one,
    /// the badges keep their width.</summary>
    CompactBadges,

    /// <summary>The age at the right end; keeps its width.</summary>
    Age,
}

/// <summary>
/// Lays out a list row whose title matters most (pull requests, work items) by <see cref="RowFit"/>'s priorities. Each
/// child says which part it is with the attached <c>Role</c> (<see cref="RowRole"/>); a part that is left out gets no
/// space, and without compact badges the badges keep their width.
/// </summary>
public sealed class TitleFirstRowPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<TitleFirstRowPanel, double>(nameof(Spacing));

    /// <summary>Below this width the repository and author text is dropped rather than trimmed further.</summary>
    public static readonly StyledProperty<double> MinimumMetadataWidthProperty =
        AvaloniaProperty.Register<TitleFirstRowPanel, double>(nameof(MinimumMetadataWidth));

    /// <summary>
    /// When above zero, the title trims first, down to this width, and the badges are the status in two forms
    /// (<see cref="RowFit.ComputeTitleFirst"/>): the full one, then the compact one, and neither is trimmed. Zero keeps the
    /// default order, where the metadata trims first.
    /// </summary>
    public static readonly StyledProperty<double> MinimumTitleWidthProperty =
        AvaloniaProperty.Register<TitleFirstRowPanel, double>(nameof(MinimumTitleWidth));

    /// <summary>Which part of the row a child is.</summary>
    public static readonly AttachedProperty<RowRole> RoleProperty =
        AvaloniaProperty.RegisterAttached<TitleFirstRowPanel, Control, RowRole>("Role");

    private RowLayout _layout;
    private bool _dropsId;

    static TitleFirstRowPanel()
    {
        AffectsMeasure<TitleFirstRowPanel>(SpacingProperty, MinimumMetadataWidthProperty, MinimumTitleWidthProperty);
        AffectsParentMeasure<TitleFirstRowPanel>(RoleProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double MinimumMetadataWidth
    {
        get => GetValue(MinimumMetadataWidthProperty);
        set => SetValue(MinimumMetadataWidthProperty, value);
    }

    public double MinimumTitleWidth
    {
        get => GetValue(MinimumTitleWidthProperty);
        set => SetValue(MinimumTitleWidthProperty, value);
    }

    public static RowRole GetRole(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(RoleProperty);
    }

    public static void SetRole(Control control, RowRole value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(RoleProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Where the parts stand follows this measure. Avalonia keeps the old places when a panel measured for a new constraint
        // is then given the same slot as before.
        InvalidateArrange();

        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (var child in Children)
        {
            child.Measure(infinite);
        }

        var fixedParts = new[] { Part(RowRole.Leading), Part(RowRole.Id), Part(RowRole.Age) }.Where(c => c is not null).ToList();
        var parts = new RowParts(
            fixedParts.Sum(c => c!.DesiredSize.Width),
            fixedParts.Count,
            Natural(RowRole.Title),
            Natural(RowRole.Metadata),
            Natural(RowRole.Badges),
            Natural(Compact()));
        _layout = double.IsInfinity(availableSize.Width)
            ? new RowLayout(parts.Title, parts.Metadata, parts.Badges, 0)
            : MinimumTitleWidth > 0
                ? RowFit.ComputeTitleFirst(availableSize.Width, Spacing, parts, MinimumTitleWidth)
                : RowFit.Compute(availableSize.Width, Spacing, parts, MinimumMetadataWidth);
        var id = Natural(RowRole.Id);
        _dropsId = id > 0 && MinimumTitleWidth <= 0 && _layout.Title < Math.Min(parts.Title, RowFit.MinimumTitleBesideId);
        if (_dropsId)
        {
            parts = parts with { Fixed = parts.Fixed - id, FixedCount = parts.FixedCount - 1 };
            _layout = RowFit.Compute(availableSize.Width, Spacing, parts, MinimumMetadataWidth);
        }

        // Measure the trimmed parts again at their width, so the text lays out with its ellipsis.
        Part(RowRole.Title)?.Measure(new Size(_layout.Title, availableSize.Height));
        Part(RowRole.Metadata)?.Measure(new Size(_layout.Metadata, availableSize.Height));
        var height = Children.Count == 0 ? 0 : Children.Max(c => c.DesiredSize.Height);
        var used = parts.Fixed + _layout.Title + _layout.Metadata + _layout.Badges + _layout.CompactBadges;
        return new Size(double.IsInfinity(availableSize.Width) ? used : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children.Where(c => GetRole(c) == RowRole.None))
        {
            child.Arrange(default);
        }

        // Every part draws only inside its slot: a part with a fixed size inside it (the author's avatar in the
        // metadata) would otherwise draw past a trimmed slot, or past a dropped one onto the age.
        foreach (var child in Children.Where(c => GetRole(c) != RowRole.None))
        {
            child.ClipToBounds = true;
        }

        var x = 0.0;
        void Place(Control? child, double width)
        {
            if (child is null)
            {
                return;
            }

            if (width <= 0)
            {
                child.Arrange(new Rect(x, 0, 0, finalSize.Height));
                return;
            }

            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Spacing;
        }

        Place(Part(RowRole.Leading), Natural(RowRole.Leading));
        Place(Part(RowRole.Title), _layout.Title);
        Place(Part(RowRole.Id), _dropsId ? 0 : Natural(RowRole.Id));
        Place(Part(RowRole.Metadata), _layout.Metadata);

        // Badges and age sit at the right end. Without compact badges, the badges are their own compact form.
        var right = finalSize.Width;
        if (Part(RowRole.Age) is { } age)
        {
            right -= age.DesiredSize.Width;
            age.Arrange(new Rect(right, 0, age.DesiredSize.Width, finalSize.Height));
        }

        var badges = Part(RowRole.Badges);
        var compact = Compact();
        var (shown, width) = _layout.Badges > 0 ? (badges, _layout.Badges) : (compact, _layout.CompactBadges);
        foreach (var hidden in new[] { badges, compact }.Where(c => c is not null && c != shown))
        {
            hidden!.Arrange(new Rect(right, 0, 0, finalSize.Height));
        }

        if (shown is not null)
        {
            right -= width > 0 ? width + (Part(RowRole.Age) is null ? 0 : Spacing) : 0;
            shown.Arrange(new Rect(right, 0, Math.Max(0, width), finalSize.Height));
        }

        return finalSize;
    }

    private Control? Part(RowRole role) => Children.FirstOrDefault(c => GetRole(c) == role);

    private Control? Compact() => Part(RowRole.CompactBadges) ?? Part(RowRole.Badges);

    private double Natural(RowRole role) => Natural(Part(role));

    private static double Natural(Control? child) => child?.DesiredSize.Width ?? 0;
}
