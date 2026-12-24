using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A row of tabs above a pane's content (the pull request pane's Overview, Comments, Files, Commits). The tabs are
/// declared as <see cref="TabBarItem"/> children. The view model is the only truth: each tab's
/// <see cref="TabBarItem.IsSelected"/> is bound one way from it, and a click, Enter or Space runs the tab's
/// <see cref="TabBarItem.Command"/>, which changes it; the bar never selects by itself. Left and Right move the
/// keyboard focus between the tabs.
/// </summary>
public class TabBar : ItemsControl
{
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<TabBarItem>(item, out recycleKey);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new TabBarItem();

    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarAutomationPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        // A tab whose count came in the same layout as another height for the bar (see TitleFirstRowPanel) kept its old
        // width, under the tab after it.
        var size = base.MeasureOverride(availableSize);
        ItemsPanelRoot?.InvalidateArrange();
        return size;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None)
        {
            Move(e);
        }

        // After: an ItemsControl moves the focus with the arrows by itself, and would leave OnMoved out.
        base.OnKeyDown(e);
    }

    private void Move(KeyEventArgs e)
    {
        var tabs = GetRealizedContainers().OfType<TabBarItem>().Where(t => t.IsVisible && t.IsEnabled).ToList();
        var current = tabs.FindIndex(t => t.IsFocused);
        if (current < 0 || MoveTo(e.Key, current, tabs.Count) is not { } wanted)
        {
            return;
        }

        var next = tabs[Math.Clamp(wanted, 0, tabs.Count - 1)];
        next.Focus(NavigationMethod.Directional);
        OnMoved(next);
        e.Handled = true;
    }

    /// <summary>Where <paramref name="key"/> moves the focus from item <paramref name="current"/> (clamped after), or null for a key of its own.</summary>
    protected virtual int? MoveTo(Key key, int current, int count) => key switch
    {
        Key.Left => current - 1,
        Key.Right => current + 1,
        _ => null,
    };

    /// <summary>A key moved the focus to <paramref name="item"/>.</summary>
    protected virtual void OnMoved(TabBarItem item)
    {
    }
}

/// <summary>
/// One tab of a <see cref="TabBar"/>: its title, an optional count (<c>Comments 3</c>), optionally led by a part that
/// needs attention in the waiting tone (<c>Comments 1/3</c>, <see cref="CountAttention"/>), and its shortcut, shown in
/// the tooltip with the count in words (<see cref="CountDescription"/>). <c>:selected</c> while
/// <see cref="IsSelected"/>, <c>:attention</c> while <see cref="CountAttention"/> is set, <c>:count-failed</c> while
/// <see cref="IsCountFailed"/> (the count in the failed tone: <c>Tests 6 failed</c>); it draws the focus ring on
/// <c>:focus-visible</c>.
/// </summary>
[PseudoClasses(":selected", ":attention", ":count-failed")]
public class TabBarItem : TemplatedControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(Title));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(Count));

    public static readonly StyledProperty<string?> CountAttentionProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(CountAttention));

    public static readonly StyledProperty<string?> CountDescriptionProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(CountDescription));

    public static readonly StyledProperty<string?> BadgeProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(Badge));

    public static readonly StyledProperty<string?> NoticeProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(Notice));

    public static readonly StyledProperty<string?> NoticeDescriptionProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(NoticeDescription));

    public static readonly StyledProperty<string?> ShortcutProperty =
        AvaloniaProperty.Register<TabBarItem, string?>(nameof(Shortcut));

    public static readonly StyledProperty<bool> IsCountFailedProperty =
        AvaloniaProperty.Register<TabBarItem, bool>(nameof(IsCountFailed));

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<TabBarItem, bool>(nameof(IsSelected));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<TabBarItem, ICommand?>(nameof(Command));

    public static readonly StyledProperty<ICommand?> ClickCommandProperty =
        AvaloniaProperty.Register<TabBarItem, ICommand?>(nameof(ClickCommand));

    public static readonly StyledProperty<object?> CommandParameterProperty =
        AvaloniaProperty.Register<TabBarItem, object?>(nameof(CommandParameter));

    static TabBarItem()
    {
        FocusableProperty.OverrideDefaultValue<TabBarItem>(true);
        IsSelectedProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        TitleProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        ShortcutProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        CountAttentionProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        CountDescriptionProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        BadgeProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        NoticeProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        NoticeDescriptionProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
        IsCountFailedProperty.Changed.AddClassHandler<TabBarItem>((tab, _) => tab.UpdateState());
    }

    public TabBarItem() => UpdateState();

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The tab's count, or null or empty for none.</summary>
    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    /// <summary>
    /// The part of the count that needs attention, shown before <see cref="Count"/> in the waiting tone and
    /// separated by a slash (<c>1</c> of <c>1/3</c>); null or empty for none.
    /// </summary>
    public string? CountAttention
    {
        get => GetValue(CountAttentionProperty);
        set => SetValue(CountAttentionProperty, value);
    }

    /// <summary>The count in words for the tooltip (<c>1 unresolved of 3 threads</c>); null or empty for none.</summary>
    public string? CountDescription
    {
        get => GetValue(CountDescriptionProperty);
        set => SetValue(CountDescriptionProperty, value);
    }

    /// <summary>A short count or text in a badge after the title (<c>4 not sent</c>), or null or empty for none.</summary>
    public string? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    /// <summary>What is only the user's own, after the count in the accent colour (<c>3 drafts</c>), or null or empty for none.</summary>
    public string? Notice
    {
        get => GetValue(NoticeProperty);
        set => SetValue(NoticeProperty, value);
    }

    /// <summary>In a narrow pane: what <see cref="Notice"/> says in full, for the tooltip; the notice is then only a number, after a pencil.</summary>
    public string? NoticeDescription
    {
        get => GetValue(NoticeDescriptionProperty);
        set => SetValue(NoticeDescriptionProperty, value);
    }

    /// <summary>The key that shows the tab (<c>2</c>), named in the tooltip.</summary>
    public string? Shortcut
    {
        get => GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    /// <summary>The count says something failed (<c>6 failed</c>): shown in the failed tone instead of muted.</summary>
    public bool IsCountFailed
    {
        get => GetValue(IsCountFailedProperty);
        set => SetValue(IsCountFailedProperty, value);
    }

    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Shows the tab: run on a click, Enter or Space.</summary>
    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Run by a pointer click instead of <see cref="Command"/>, where the two differ; else null.</summary>
    public ICommand? ClickCommand
    {
        get => GetValue(ClickCommandProperty);
        set => SetValue(ClickCommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Run(ClickCommand ?? Command);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None && e.Key is Key.Enter or Key.Space)
        {
            Run(Command);
            e.Handled = true;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarItemAutomationPeer(this);

    /// <summary>Shows the tab, as Enter does.</summary>
    internal void Show() => Run(Command);

    private void Run(ICommand? command)
    {
        if (command is not null && command.CanExecute(CommandParameter))
        {
            command.Execute(CommandParameter);
        }
    }

    /// <summary>The tooltip: <c>Comments: 1 unresolved of 3 threads (2)</c>, leaving out what is not set.</summary>
    public static string? Tip(string? title, string? description, string? shortcut)
    {
        var text = string.IsNullOrEmpty(description) ? title : $"{title}: {description}";
        return string.IsNullOrEmpty(shortcut) ? text : $"{text} ({shortcut})";
    }

    private void UpdateState()
    {
        PseudoClasses.Set(":selected", IsSelected);
        PseudoClasses.Set(":attention", !string.IsNullOrEmpty(CountAttention));
        PseudoClasses.Set(":count-failed", IsCountFailed);
        var description = string.IsNullOrEmpty(CountDescription) ? Badge : CountDescription;
        var notice = string.IsNullOrEmpty(NoticeDescription) ? Notice : NoticeDescription;
        ToolTip.SetTip(this, Tip(Title, string.IsNullOrEmpty(notice) ? description : string.IsNullOrEmpty(description) ? notice : $"{description}, {notice}", Shortcut));
    }
}

/// <summary>A tab bar as a screen reader sees it: a tab list (or a group, a menu's list) with one selected tab.</summary>
internal sealed class TabBarAutomationPeer(TabBar owner, AutomationControlType type = AutomationControlType.Tab) : ControlAutomationPeer(owner), ISelectionProvider
{
    public bool CanSelectMultiple => false;

    public bool IsSelectionRequired => true;

    public IReadOnlyList<AutomationPeer> GetSelection() =>
        [.. owner.GetRealizedContainers().OfType<TabBarItem>().Where(t => t.IsSelected).Select(CreatePeerForElement)];

    protected override AutomationControlType GetAutomationControlTypeCore() => type;
}

/// <summary>
/// A tab: its title, count (in words where it has them) and badge as the name, unless the view names it itself; its
/// selected state, and Select, which shows it.
/// </summary>
internal sealed class TabBarItemAutomationPeer(TabBarItem owner, AutomationControlType type = AutomationControlType.TabItem) : ControlAutomationPeer(owner), ISelectionItemProvider
{
    public bool IsSelected => owner.IsSelected;

    public ISelectionProvider? SelectionContainer =>
        owner.FindAncestorOfType<TabBar>() is { } bar ? CreatePeerForElement(bar).GetProvider<ISelectionProvider>() : null;

    public void Select()
    {
        if (owner.Command is { } command && command.CanExecute(owner.CommandParameter))
        {
            command.Execute(owner.CommandParameter);
        }
    }

    public void AddToSelection() => Select();

    // One tab is always selected: it cannot be taken away.
    public void RemoveFromSelection()
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => type;

    protected override string? GetNameCore()
    {
        if (AutomationProperties.GetName(owner) is { Length: > 0 } name)
        {
            return name;
        }

        var count = !string.IsNullOrEmpty(owner.CountDescription) ? owner.CountDescription
            : string.IsNullOrEmpty(owner.CountAttention) ? owner.Count
            : $"{owner.CountAttention}/{owner.Count}";
        return string.Join(", ", new[] { owner.Title, count, owner.Badge }.Where(part => !string.IsNullOrEmpty(part)));
    }

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;
}
