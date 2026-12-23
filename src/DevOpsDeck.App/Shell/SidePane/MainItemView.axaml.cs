using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell.SidePane;

/// <summary>
/// The item in the main area (<see cref="MainItemViewModel"/>): the bar with the way back and "Show in …", over the view
/// the item had beside. It is the window's detail pane: its keys go to the router as that, and a click or the keyboard
/// focus in it focuses it.
/// </summary>
public partial class MainItemView : UserControl
{
    private PaneFocus? _panes;

    public MainItemView()
    {
        InitializeComponent();
        AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (Item is { IsShown: true, Panes.Side: { } side } item)
                {
                    item.Panes.Follow(Pane.Detail);
                    if (!ListKeyboard.PressesButtonIn(Bar, e))
                    {
                        ListKeyboard.HandleKey(this, item, side.KeyMap(), e);
                    }
                }
            },
            RoutingStrategies.Tunnel);
        AddHandler(
            PointerPressedEvent,
            (_, _) =>
            {
                if (Item is { IsShown: true } item)
                {
                    item.Panes.Follow(Pane.Detail);
                    if (!HasKeyboard())
                    {
                        Frame.Focus(NavigationMethod.Pointer);
                    }
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            GotFocusEvent,
            (_, _) =>
            {
                if (Item is { IsShown: true } item)
                {
                    item.Panes.Follow(Pane.Detail);
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        AttachedToVisualTree += (_, _) => Watch();
        DetachedFromVisualTree += (_, _) => Watch();
        DataContextChanged += (_, _) => Watch();
    }

    private MainItemViewModel? Item => DataContext as MainItemViewModel;

    /// <summary>The item's view, which the window makes and keeps (<see cref="ItemViews"/>).</summary>
    internal void Place(Control? view) => ContentHost.Content = view;

    /// <summary>In full page (Z) the bar gives its room to the diff.</summary>
    internal void SetExpanded(bool expanded) => Bar.IsVisible = !expanded;

    private void Watch()
    {
        _panes?.FocusMoved -= OnFocusMoved;
        _panes = this.IsAttachedToVisualTree() ? Item?.Panes : null;
        _panes?.FocusMoved += OnFocusMoved;
    }

    // Moved here by a key or an action: the keyboard focus follows at once, before the page gives up its room (a page may
    // move the focus along inside itself when it gets narrower, as Settings' menu does); again once the item is laid out, for
    // one that only just came on screen.
    private void OnFocusMoved(object? sender, Pane pane)
    {
        if (pane != Pane.Detail || _panes is not { IsItemInMain: true, MovedWithoutRing: var quiet })
        {
            return;
        }

        TakeKeyboard(quiet);
        Dispatcher.UIThread.Post(() => TakeKeyboard(quiet), DispatcherPriority.Loaded);
    }

    private void TakeKeyboard(bool quiet)
    {
        if (_panes?.IsMainFocused == true && IsEffectivelyVisible && !HasKeyboard())
        {
            Frame.Focus(quiet ? NavigationMethod.Pointer : NavigationMethod.Directional);
        }
    }

    private bool HasKeyboard() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, this) || this.IsVisualAncestorOf(focused));
}
