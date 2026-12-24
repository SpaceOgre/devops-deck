using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A page's menu down its left side: <see cref="SideMenuItem"/>s under plain headings (any other control among its
/// items). One Tab stop, the shown page's item; Up, Down, Home and End move and show the page at once
/// (<see cref="ShowsOnMove"/>), and Tab goes on into the page. The view model is the only truth, as in a
/// <see cref="TabBar"/>.
/// </summary>
public class SideMenu : TabBar
{
    public static readonly StyledProperty<bool> ShowsOnMoveProperty =
        AvaloniaProperty.Register<SideMenu, bool>(nameof(ShowsOnMove), true);

    /// <summary>Whether moving to an item shows its page; off in a drop-down, where Enter picks.</summary>
    public bool ShowsOnMove
    {
        get => GetValue(ShowsOnMoveProperty);
        set => SetValue(ShowsOnMoveProperty, value);
    }

    /// <summary>The item of the page shown, or null.</summary>
    public SideMenuItem? Selected => GetRealizedContainers().OfType<SideMenuItem>().FirstOrDefault(i => i.IsSelected);

    // Headings are items too, as they are.
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<Control>(item, out recycleKey);

    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarAutomationPeer(this, AutomationControlType.List);

    protected override int? MoveTo(Key key, int current, int count) => key switch
    {
        Key.Up => current - 1,
        Key.Down => current + 1,
        Key.Home => 0,
        Key.End => count - 1,
        _ => null,
    };

    protected override void OnMoved(TabBarItem item)
    {
        if (ShowsOnMove)
        {
            item.Show();
        }
    }

    internal void OnSelectedChanged() => KeyboardNavigation.SetTabOnceActiveElement(this, Selected);
}

/// <summary>One page of a <see cref="SideMenu"/>: its icon and title, and a dot while there is news on it.</summary>
public class SideMenuItem : TabBarItem
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<SideMenuItem, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<bool> HasNewsProperty =
        AvaloniaProperty.Register<SideMenuItem, bool>(nameof(HasNews));

    static SideMenuItem()
    {
        IsSelectedProperty.Changed.AddClassHandler<SideMenuItem>((item, _) => (item.Parent as SideMenu)?.OnSelectedChanged());
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Whether the dot shows; say what it means in <see cref="TabBarItem.CountDescription"/>, which the tooltip and a screen reader get.</summary>
    public bool HasNews
    {
        get => GetValue(HasNewsProperty);
        set => SetValue(HasNewsProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarItemAutomationPeer(this, AutomationControlType.ListItem);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (Parent as SideMenu)?.OnSelectedChanged();
    }
}
