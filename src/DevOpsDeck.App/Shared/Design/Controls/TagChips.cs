using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A pull request's tags as neutral <see cref="Badge"/>s in one line: at most <see cref="MaxShown"/>, and as many of
/// those as the width allows, then a "+N" chip for the rest (its tooltip names them). Narrower than "+N" alone it shows
/// nothing; in a <see cref="PriorityRowPanel"/> line that is its minimum, below which the panel drops it. Each chip's
/// tooltip is its tag.
/// </summary>
public sealed class TagChips : Panel, IAdaptiveWidth
{
    public static readonly StyledProperty<IReadOnlyList<string>?> TagsProperty =
        AvaloniaProperty.Register<TagChips, IReadOnlyList<string>?>(nameof(Tags));

    public static readonly StyledProperty<int> MaxShownProperty =
        AvaloniaProperty.Register<TagChips, int>(nameof(MaxShown), 3);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<TagChips, double>(nameof(Spacing));

    private readonly List<Badge> _chips = [];

    // One "+N" chip per possible N (index N - 1), so measuring never changes a chip's text.
    private readonly List<Badge> _more = [];

    private int _shown;

    static TagChips()
    {
        AffectsMeasure<TagChips>(MaxShownProperty, SpacingProperty);
    }

    public IReadOnlyList<string>? Tags
    {
        get => GetValue(TagsProperty);
        set => SetValue(TagsProperty, value);
    }

    public int MaxShown
    {
        get => GetValue(MaxShownProperty);
        set => SetValue(MaxShownProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>How many tags the last layout showed as chips, for tests.</summary>
    public int ShownCount => _shown;

    /// <summary>The "+N" chip alone; 0 without tags.</summary>
    public double MinimumWidth => _chips.Count == 0 ? 0 : _more[_chips.Count - 1].DesiredSize.Width;

    public double Fit(double width) => Layout(width).Width;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TagsProperty)
        {
            Build();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (var child in Children)
        {
            child.Measure(infinite);
        }

        var (width, shown) = Layout(availableSize.Width);
        _shown = shown;
        var height = Children.Count == 0 ? 0 : Children.Max(c => c.DesiredSize.Height);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (_, shown) = Layout(finalSize.Width);
        _shown = shown;
        var x = 0.0;
        for (var i = 0; i < _chips.Count; i++)
        {
            x = Place(_chips[i], i < shown, x, finalSize.Height);
        }

        for (var n = 1; n <= _more.Count; n++)
        {
            var visible = shown < _chips.Count && n == _chips.Count - shown && Fits(shown, finalSize.Width);
            x = Place(_more[n - 1], visible, x, finalSize.Height);
        }

        return finalSize;
    }

    private double Place(Badge chip, bool visible, double x, double height)
    {
        if (!visible)
        {
            chip.Arrange(default);
            return x;
        }

        var width = chip.DesiredSize.Width;
        chip.Arrange(new Rect(x, (height - chip.DesiredSize.Height) / 2, width, chip.DesiredSize.Height));
        return x + width + Spacing;
    }

    // The width taken and the number of tag chips shown within the given width.
    private (double Width, int Shown) Layout(double available)
    {
        if (_chips.Count == 0)
        {
            return (0, 0);
        }

        for (var shown = Math.Min(MaxShown, _chips.Count); shown >= 0; shown--)
        {
            var width = WidthFor(shown);
            if (width <= available + 0.5)
            {
                return (width, shown);
            }
        }

        return (0, 0);
    }

    private bool Fits(int shown, double available) => WidthFor(shown) <= available + 0.5;

    private double WidthFor(int shown)
    {
        var parts = _chips.Take(shown).Select(c => c.DesiredSize.Width).ToList();
        if (shown < _chips.Count)
        {
            parts.Add(_more[_chips.Count - shown - 1].DesiredSize.Width);
        }

        return parts.Sum() + (Math.Max(0, parts.Count - 1) * Spacing);
    }

    private void Build()
    {
        Children.Clear();
        _chips.Clear();
        _more.Clear();
        var tags = Tags ?? [];
        foreach (var tag in tags)
        {
            var chip = new Badge { Text = tag, Tone = BadgeTone.Neutral };
            ToolTip.SetTip(chip, tag);
            _chips.Add(chip);
        }

        for (var n = 1; n <= tags.Count; n++)
        {
            var hidden = string.Join(", ", tags.Skip(tags.Count - n));
            var more = new Badge { Text = "+" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), Tone = BadgeTone.Neutral };
            ToolTip.SetTip(more, (n == 1 ? "1 more tag: " : $"{n} more tags: ") + hidden);
            _more.Add(more);
        }

        Children.AddRange(_chips);
        Children.AddRange(_more);
        InvalidateMeasure();
    }
}
