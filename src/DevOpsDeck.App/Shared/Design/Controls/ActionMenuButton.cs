using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A button with a menu (<see cref="Entries"/>). With <see cref="For"/> it is split: the main part does that action and the
/// arrow opens the menu ("Approve" and the other votes). Without it the whole button opens the menu and never does anything
/// itself (a state, a vote that was given, More). Enter, Space and a click open it, Alt+Down from either part; the arrows,
/// Home, End and Enter move and choose in it; Esc closes it, gives the focus back and goes no further. The class
/// <c>primary</c> colours it.
/// </summary>
public class ActionMenuButton : Panel, IActionRowItem
{
    public static readonly StyledProperty<BoundAction?> ForProperty =
        AvaloniaProperty.Register<ActionMenuButton, BoundAction?>(nameof(For));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ActionMenuButton, string?>(nameof(Text));

    public static readonly StyledProperty<string?> ShortTextProperty =
        AvaloniaProperty.Register<ActionMenuButton, string?>(nameof(ShortText));

    public static readonly StyledProperty<Control?> LeadingProperty =
        AvaloniaProperty.Register<ActionMenuButton, Control?>(nameof(Leading));

    public static readonly StyledProperty<IReadOnlyList<MenuEntry>?> EntriesProperty =
        AvaloniaProperty.Register<ActionMenuButton, IReadOnlyList<MenuEntry>?>(nameof(Entries));

    public static readonly StyledProperty<string?> MenuNameProperty =
        AvaloniaProperty.Register<ActionMenuButton, string?>(nameof(MenuName));

    /// <summary>What the menu's lines act on (the item's id). When it changes, the open menu closes and does nothing.</summary>
    public static readonly StyledProperty<object?> SubjectProperty =
        AvaloniaProperty.Register<ActionMenuButton, object?>(nameof(Subject));

    private readonly ActionFace _face = new() { HasQuietKeys = true, HasArrow = true };
    private readonly ActionMenuPart _main;
    private readonly ActionMenuPart _arrow;
    private MenuBase? _presenter;
    private readonly MenuFlyout _menu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    public ActionMenuButton()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _main = new ActionMenuPart(this, isArrow: false) { Content = _face };
        var icon = new GlyphIcon();
        icon.Bind(GlyphIcon.DataProperty, icon.GetResourceObservable("Icon.ChevronDown"));
        _arrow = new ActionMenuPart(this, isArrow: true) { Content = icon, IsVisible = false };
        _arrow.Classes.AddRange(["icon", "split-arrow"]);
        _arrow.Click += (_, _) => Open();
        _main.Click += (_, _) =>
        {
            if (!IsSplit)
            {
                Open();
            }
        };
        Children.Add(_main);
        Children.Add(_arrow);
        Classes.CollectionChanged += OnClassesChanged;
        _menu.Opened += (_, _) => OnOpenChanged(true);
        _menu.Closed += (_, _) => OnOpenChanged(false);
        ActionTips.Attach(_main, () => For is { } bound ? bound.Action.ToolTip : _face.ShowsWholeText ? null : FullText, () => For?.UnavailableReason);
    }

    /// <summary>The action the main part does; null: the whole button opens the menu.</summary>
    public BoundAction? For
    {
        get => GetValue(ForProperty);
        set => SetValue(ForProperty, value);
    }

    /// <summary>The button's text; without it the action's.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The text a narrow <see cref="ActionRow"/> shows instead; null: it does not shorten.</summary>
    public string? ShortText
    {
        get => GetValue(ShortTextProperty);
        set => SetValue(ShortTextProperty, value);
    }

    /// <summary>A small element before the text: a vote's icon, a state's dot.</summary>
    public Control? Leading
    {
        get => GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    /// <summary>The menu's lines.</summary>
    public IReadOnlyList<MenuEntry>? Entries
    {
        get => GetValue(EntriesProperty);
        set => SetValue(EntriesProperty, value);
    }

    /// <summary>What the menu's lines act on: the item's id.</summary>
    public object? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>What the menu holds, for the arrow's tooltip and a screen reader: <c>Other votes</c>.</summary>
    public string? MenuName
    {
        get => GetValue(MenuNameProperty);
        set => SetValue(MenuNameProperty, value);
    }

    /// <summary>Where the menu opens: from the button's left edge, or from its right for a button at the right of its line.</summary>
    public PlacementMode MenuPlacement
    {
        get => _menu.Placement;
        set => _menu.Placement = value;
    }

    /// <summary>The main part acts, and only the arrow opens the menu.</summary>
    public bool IsSplit => For is not null;

    /// <summary>The menu is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>What the button says, whatever of it shows.</summary>
    internal string? FullText => Text ?? For?.Action.Label;

    /// <summary>The lines when the menu opens; More's depend on what fits.</summary>
    internal Func<IReadOnlyList<MenuEntry>>? EntriesOnOpen { get; set; }

    ActionFace IActionRowItem.Face => _face;

    // The main action may be a line of the menu too (Approve): once is enough. A button that only opens its menu says what it
    // says ("You approved") as a line to read above them.
    IReadOnlyList<MenuEntry> IActionRowItem.Entries =>
    [
        .. For is not { } bound ? [new MenuEntry(FullText ?? string.Empty)]
            : Entries?.Any(e => e.Name == bound.Action.Name) == true ? Array.Empty<MenuEntry>()
            : [MenuEntry.For(bound) with { IsOff = !IsEnabled }],
        .. (Entries ?? []).Select(e => IsEnabled ? e : e with { IsOff = true }),
    ];

    // The parts have tooltips of their own.
    string? IActionRowItem.Reason => null;

    /// <summary>Opens the menu under the button, its first line that can be chosen focused.</summary>
    public void Open()
    {
        var entries = EntriesOnOpen?.Invoke() ?? Entries;
        if (IsOpen || entries is not { Count: > 0 } || !IsEffectivelyEnabled)
        {
            return;
        }

        _menu.Items.Clear();
        var subject = Subject;
        foreach (var item in ActionMenu.Items(entries, () => Equals(Subject, subject)))
        {
            _menu.Items.Add(item);
        }

        _menu.ShowAt(this);
    }

    /// <summary>Closes the menu.</summary>
    public void Close() => _menu.Hide();

    /// <summary>Gives the keyboard focus to the part that opens the menu.</summary>
    internal bool FocusOpener() => (IsSplit ? _arrow : _main).Focus(NavigationMethod.Directional);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && IsOpenKey(e))
        {
            Open();
            e.Handled = true;
        }
    }

    /// <summary>Alt+Down, as in a drop-down.</summary>
    internal static bool IsOpenKey(KeyEventArgs e) => (e.Key, e.KeyModifiers) == (Key.Down, KeyModifiers.Alt);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ForProperty || change.Property == TextProperty)
        {
            _face.Text = FullText;
            _face.Keys = For?.Action.Shortcut;
            _face.HasArrow = !IsSplit;
            _main.Command = For?.Command;
            _main.Classes.Set("split-main", IsSplit);
            _arrow.IsVisible = IsSplit;
        }
        else if (change.Property == ShortTextProperty)
        {
            _face.ShortText = ShortText;
        }
        else if (change.Property == LeadingProperty)
        {
            _face.Leading = Leading;
        }
        else if (change.Property == SubjectProperty)
        {
            Close();
        }
        else if (change.Property == MenuNameProperty)
        {
            ToolTip.SetTip(_arrow, MenuName);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _arrow.Measure(availableSize);
        _main.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - _arrow.DesiredSize.Width)));
        return new Size(_main.DesiredSize.Width + _arrow.DesiredSize.Width, Math.Max(_main.DesiredSize.Height, _arrow.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var main = Math.Max(0, finalSize.Width - _arrow.DesiredSize.Width);
        _main.Arrange(new Rect(0, 0, main, finalSize.Height));
        _arrow.Arrange(new Rect(main, 0, _arrow.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }

    private void OnClassesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var name in new[] { "primary", "preview-hover", "preview-focus" })
        {
            _main.Classes.Set(name, Classes.Contains(name));
            _arrow.Classes.Set(name, Classes.Contains(name) && name != "preview-focus");
        }
    }

    private void OnOpenChanged(bool isOpen)
    {
        IsOpen = isOpen;
        PseudoClasses.Set(":open", isOpen);
        var opener = IsSplit ? _arrow : _main;
        (ControlAutomationPeer.FromElement(opener) as ActionMenuPartAutomationPeer)?.OnOpenChanged(isOpen);
        if (isOpen)
        {
            var menu = MenuKeys.MenuOf(_menu.Items.OfType<Control>().FirstOrDefault());
            if (menu is not null && menu != _presenter)
            {
                _presenter = menu;
                MenuKeys.Attach(menu, () => this);
            }

            if (_menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled) is { } first)
            {
                _ = first.Focus(NavigationMethod.Directional);
            }
            else if (menu is not null)
            {
                // Every line is off: the menu itself has the keyboard, so Esc closes it and no key reaches the page.
                menu.Focusable = true;
                _ = menu.Focus(NavigationMethod.Directional);
            }
        }
    }
}

/// <summary>One of an <see cref="ActionMenuButton"/>'s two buttons.</summary>
internal sealed class ActionMenuPart(ActionMenuButton owner, bool isArrow) : Button
{
    public ActionMenuButton Owner => owner;

    /// <summary>It opens the menu, rather than doing the action.</summary>
    public bool IsOpener => isArrow || !owner.IsSplit;

    /// <summary>Its name for a screen reader: the button's text, and the menu's on the arrow.</summary>
    public string? SpokenName => isArrow ? owner.MenuName ?? $"More of {owner.FullText}"
        : AutomationProperties.GetName(owner) is { Length: > 0 } name ? name : owner.FullText;

    /// <summary>The main action's key.</summary>
    public string? SpokenKeys => isArrow ? null : owner.For?.Action.Shortcut;

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new ActionMenuPartAutomationPeer(this);
}

/// <summary>A part as a screen reader has it: the one that opens the menu says whether it is open.</summary>
internal sealed class ActionMenuPartAutomationPeer(ActionMenuPart part) : ButtonAutomationPeer(part), IExpandCollapseProvider
{
    public ExpandCollapseState ExpandCollapseState => State(part.Owner.IsOpen);

    public bool ShowsMenu => true;

    public void Expand() => part.Owner.Open();

    public void Collapse() => part.Owner.Close();

    public void OnOpenChanged(bool isOpen) =>
        RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, State(!isOpen), State(isOpen));

    protected override object? GetProviderCore(Type providerType) =>
        providerType == typeof(IExpandCollapseProvider) && !part.IsOpener ? null : base.GetProviderCore(providerType);

    protected override string? GetNameCore() => part.SpokenName;

    protected override string? GetAcceleratorKeyCore() => part.SpokenKeys;

    private static ExpandCollapseState State(bool isOpen) => isOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
}

/// <summary>The tooltip of a button that may be off: also shown then, with the reason under it as it is at that moment.</summary>
internal static class ActionTips
{
    public static void Attach(Control button, Func<object?> tip, Func<string?> reason)
    {
        ToolTip.SetShowOnDisabled(button, true);
        ToolTip.SetTip(button, tip() ?? string.Empty);
        ToolTip.AddToolTipOpeningHandler(button, (_, e) =>
        {
            var lines = new[] { tip() as string, reason() }.Where(line => !string.IsNullOrEmpty(line)).ToList();
            if (lines.Count == 0)
            {
                e.Cancel = true;
                return;
            }

            ToolTip.SetTip(button, string.Join(Environment.NewLine, lines));
        });
    }
}

/// <summary>A menu's lines as controls: an icon, the text with a reason under it, a tick on what is chosen now, the key.</summary>
public static class ActionMenu
{
    /// <summary>The lines, with a rule above each that starts a group (also drawn by the gallery).</summary>
    /// <param name="entries">What they say and do.</param>
    /// <param name="isCurrent">Whether what they act on is still what it was when the menu opened; asked before one runs.</param>
    public static IEnumerable<Control> Items(IReadOnlyList<MenuEntry> entries, Func<bool>? isCurrent = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries)
        {
            if (entry.StartsGroup)
            {
                yield return new Separator();
            }

            yield return Item(entry, isCurrent);
        }
    }

    private static MenuItem Item(MenuEntry entry, Func<bool>? isCurrent)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Text(entry.Text, entry.Command is null ? "secondary" : null));
        if (entry.Note is { Length: > 0 } note)
        {
            texts.Children.Add(Text(note, "small", "muted"));
        }

        if (entry.Reason is { Length: > 0 } reason)
        {
            texts.Children.Add(Text(reason, "small", "muted"));
        }

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        header.Bind(Grid.ColumnSpacingProperty, header.GetResourceObservable("Space.4"));
        header.Children.Add(texts);
        if (entry.IsCurrent)
        {
            Add(header, 1, Glyph("Icon.Check"));
        }

        if (!string.IsNullOrEmpty(entry.Keys))
        {
            Add(header, 2, new KeyHint { Keys = entry.Keys });
        }

        var item = new MenuItem { Header = header, Icon = Icon(entry), IsEnabled = entry.CanRun };
        AutomationProperties.SetName(item, entry.IsCurrent ? $"{entry.Text}, chosen now" : entry.Text);
        if ((entry.Reason ?? entry.Note) is { } why)
        {
            AutomationProperties.SetHelpText(item, why);
        }

        if (entry.Keys is { } keys)
        {
            AutomationProperties.SetAcceleratorKey(item, keys);
            MenuKeys.SetKeys(item, keys);
        }

        // Once the menu has closed and given the focus back, so a dialog the action opens keeps it.
        item.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (isCurrent?.Invoke() != false)
            {
                entry.Run();
            }
        });
        return item;
    }

    private static Control? Icon(MenuEntry entry) =>
        entry.Status is { } status ? new StatusDot { Status = status, ShowGlyph = true }
        : entry.Colour is { } colour ? new ColourDot { Colour = HexColourBrushConverter.Instance.Convert(colour, typeof(IBrush), null, System.Globalization.CultureInfo.InvariantCulture) as IBrush }
        : entry.Icon is { } key ? Glyph(key)
        : null;

    private static GlyphIcon Glyph(string key)
    {
        var icon = new GlyphIcon();
        icon.Bind(GlyphIcon.DataProperty, icon.GetResourceObservable(key));
        return icon;
    }

    private static TextBlock Text(string text, params string?[] classes)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.Classes.AddRange(classes.OfType<string>());
        return block;
    }

    private static void Add(Grid grid, int column, Control control)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }
}
