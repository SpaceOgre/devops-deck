using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The side pane's row of <see cref="ItemTab"/>s, laid out by <see cref="ItemTabStripLayout"/>: full tabs while they fit,
/// then the active one full and the others compact, then the rest behind a "+N" button at the right whose menu lists the
/// hidden tabs (picking one shows it, and it takes the last place on the strip). Items may be <see cref="ItemTab"/>s (the
/// gallery) or data, each given an <see cref="ItemTab"/> container (style it with the item's bindings). Left and Right move
/// the keyboard focus between the tabs shown.
/// </summary>
public class ItemTabStrip : ItemsControl
{
    /// <summary>How many tabs are behind the overflow button (0: no button).</summary>
    public static readonly DirectProperty<ItemTabStrip, int> HiddenCountProperty =
        AvaloniaProperty.RegisterDirect<ItemTabStrip, int>(nameof(HiddenCount), o => o.HiddenCount);

    /// <summary>The overflow button's text: <c>+5</c>.</summary>
    public static readonly DirectProperty<ItemTabStrip, string?> HiddenTextProperty =
        AvaloniaProperty.RegisterDirect<ItemTabStrip, string?>(nameof(HiddenText), o => o.HiddenText);

    private int _hiddenCount;
    private string? _hiddenText;
    private Button? _overflow;

    public int HiddenCount
    {
        get => _hiddenCount;
        private set
        {
            if (SetAndRaise(HiddenCountProperty, ref _hiddenCount, value))
            {
                HiddenText = value > 0 ? $"+{value}" : null;
            }
        }
    }

    public string? HiddenText
    {
        get => _hiddenText;
        private set => SetAndRaise(HiddenTextProperty, ref _hiddenText, value);
    }

    /// <summary>The tabs behind the overflow button, in order (the panel's last layout).</summary>
    public IReadOnlyList<ItemTab> HiddenTabs { get; private set; } = [];

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<ItemTab>(item, out recycleKey);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new ItemTab();

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnApplyTemplate(e);
        _overflow?.Click -= OnOverflowClick;
        _overflow = e.NameScope.Find<Button>("PART_Overflow");
        _overflow?.Click += OnOverflowClick;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right))
        {
            return;
        }

        var tabs = this.GetVisualDescendants().OfType<ItemTab>().Where(t => t.IsVisible).ToList();
        var current = tabs.FindIndex(t => t.IsFocused);
        if (current < 0)
        {
            return;
        }

        tabs[Math.Clamp(current + (e.Key == Key.Right ? 1 : -1), 0, tabs.Count - 1)].Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>The panel's layout: which tabs are hidden.</summary>
    internal void SetHidden(IReadOnlyList<ItemTab> hidden)
    {
        HiddenTabs = hidden;
        HiddenCount = hidden.Count;
    }

    // The hidden tabs as a menu: picking one shows it (it then takes the last place on the strip).
    private void OnOverflowClick(object? sender, RoutedEventArgs e)
    {
        if (_overflow is null || HiddenTabs.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var tab in HiddenTabs)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrEmpty(tab.Title) ? tab.Label : $"{tab.Label}  {tab.Title}",
                Icon = new ColourIcon { Data = tab.IconData, Colour = tab.IconColour },
            };
            item.Click += (_, _) =>
            {
                if (tab.Command?.CanExecute(null) == true)
                {
                    tab.Command.Execute(null);
                }
            };
            menu.Items.Add(item);
        }

        menu.ShowAt(_overflow);
    }
}

/// <summary>
/// The items panel of an <see cref="ItemTabStrip"/>: gives each tab its width and form from <see cref="ItemTabStripLayout"/>
/// (sizes from the tokens <c>Size.ItemTab.Max</c>, <c>.Min</c>, <c>.Compact</c> and <c>.Overflow</c>), lays them out left
/// to right, hides the ones that do not fit and tells the strip which, so its "+N" button (drawn over the room the rule
/// leaves at the right) shows them.
/// </summary>
public class ItemTabStripPanel : Panel
{
    private ItemTabStripPlan _plan = ItemTabStripPlan.Empty;

    protected override Size MeasureOverride(Size availableSize)
    {
        var tabs = Children.Select(TabOf).ToList();
        var active = tabs.FindIndex(t => t?.IsActive == true);
        var width = double.IsInfinity(availableSize.Width) ? double.MaxValue / 4 : availableSize.Width;
        _plan = ItemTabStripLayout.Compute(width, Children.Count, active, Metrics());
        var hidden = new List<ItemTab>();
        double height = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var slot = _plan.Slots[i];
            if (tabs[i] is { } tab)
            {
                tab.IsCompact = slot.Compact;
                tab.IsVisible = !slot.Hidden;
                if (slot.Hidden)
                {
                    hidden.Add(tab);
                }
            }

            Children[i].Measure(new Size(slot.Width, availableSize.Height));
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }

        this.FindAncestorOfType<ItemTabStrip>()?.SetHidden(hidden);
        var used = _plan.Slots.Sum(s => s.Width) + (_plan.Hidden > 0 ? Metrics().Overflow : 0);
        return new Size(double.IsInfinity(availableSize.Width) ? used : Math.Min(used, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (var i = 0; i < Children.Count && i < _plan.Slots.Count; i++)
        {
            var slot = _plan.Slots[i];
            Children[i].Arrange(slot.Hidden ? default : new Rect(x, 0, slot.Width, finalSize.Height));
            x += slot.Width;
        }

        return finalSize;
    }

    // The strip's containers are the tabs themselves (ItemTabStrip.NeedsContainerOverride).
    private static ItemTab? TabOf(Control child) => child as ItemTab;

    private ItemTabMetrics Metrics() => new(
        Token("Size.ItemTab.Max", ItemTabMetrics.Default.Max),
        Token("Size.ItemTab.Min", ItemTabMetrics.Default.Min),
        Token("Size.ItemTab.Compact", ItemTabMetrics.Default.Compact),
        Token("Size.ItemTab.Overflow", ItemTabMetrics.Default.Overflow));

    private double Token(string key, double fallback) =>
        this.TryFindResource(key, out var value) && value is double size ? size : fallback;
}
