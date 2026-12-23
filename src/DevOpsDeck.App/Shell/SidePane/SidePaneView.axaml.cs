using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell.SidePane;

/// <summary>
/// The side pane's view: the tab strip and the shown tab's content, drawn by the slice's own detail view through the
/// shell's view map (each slice registers its detail view model's view). Its keys go to the router as the side pane's
/// (<see cref="ListKeyboard.HandleKey"/> on the side pane's subject); a click or the keyboard focus in it focuses it, and
/// a focus moved to it by a key or an action moves the keyboard focus into it. A right click on a tab offers Open in the
/// main area, Close, Close others and Close all.
/// </summary>
public partial class SidePaneView : UserControl
{
    private PaneFocus? _panes;

    internal void SetExpanded(bool expanded) => StripRow.IsVisible = !expanded;

    /// <summary>The shown tab's view, which the window makes and keeps (<see cref="ItemViews"/>).</summary>
    internal void Place(Control? view) => ContentHost.Content = view;

    public SidePaneView()
    {
        InitializeComponent();
        AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (Pane is { HasTabs: true } pane)
                {
                    // The keyboard focus is here, so the side pane is the focused pane.
                    pane.Panes.Follow(Shared.Panes.Pane.Side);
                    if (!ListKeyboard.PressesButtonIn(MoveButton, e))
                    {
                        ListKeyboard.HandleKey(this, pane, pane.KeyMap(), e);
                    }
                }
            },
            RoutingStrategies.Tunnel);
        AddHandler(
            PointerPressedEvent,
            (_, e) =>
            {
                // A click on the selection's tab (narrow window) shows the detail pane: its command moves the focus there.
                if (Pane is { HasTabs: true } pane && !IsOnSelectionTab(e.Source))
                {
                    pane.Panes.Follow(Shared.Panes.Pane.Side);
                    if (!IsWithin(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual))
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
                if (Pane is { HasTabs: true } pane)
                {
                    pane.Panes.Follow(Shared.Panes.Pane.Side);
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        Strip.AddHandler(ContextRequestedEvent, OnTabContextRequested, RoutingStrategies.Bubble);
        AttachedToVisualTree += (_, _) => Watch();
        DetachedFromVisualTree += (_, _) => Watch();
    }

    private SidePaneViewModel? Pane => DataContext as SidePaneViewModel;

    /// <summary>The strip's height at <paramref name="width"/> (the narrow stage's inset over the detail pane).</summary>
    public double StripHeight(double width)
    {
        if (StripRow.Bounds.Height > 0)
        {
            return StripRow.Bounds.Height;
        }

        StripRow.Measure(new Size(double.IsFinite(width) ? width : double.PositiveInfinity, double.PositiveInfinity));
        return StripRow.DesiredSize.Height;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch();
    }

    private void Watch()
    {
        _panes?.FocusMoved -= OnFocusMoved;
        _panes = this.IsAttachedToVisualTree() ? Pane?.Panes : null;
        _panes?.FocusMoved += OnFocusMoved;
    }

    // Moved here by a key or an action (opening a tab): the keyboard focus follows, once the pane is laid out (it may only
    // just have been shown).
    private void OnFocusMoved(object? sender, Pane pane)
    {
        if (pane != Shared.Panes.Pane.Side || _panes?.IsPageBeside == true)
        {
            // Another pane's, or the page's selection shown under the strip: the page moves the keyboard focus into it.
            return;
        }

        // A move a click or the app itself started shows no focus ring; one a key started does.
        var method = _panes?.MovedWithoutRing == true ? NavigationMethod.Pointer : NavigationMethod.Directional;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_panes?.IsSideFocused == true && IsEffectivelyVisible
                    && !IsWithin(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual))
                {
                    Frame.Focus(method);
                }
            },
            DispatcherPriority.Loaded);
    }

    private static bool IsOnSelectionTab(object? source) =>
        (source as Visual)?.FindAncestorOfType<ItemTab>(includeSelf: true)?.DataContext is SelectionTab;

    private bool IsWithin(Visual? element) => element is not null && (ReferenceEquals(element, this) || this.IsVisualAncestorOf(element));

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ItemTab>(includeSelf: true) is not { DataContext: SidePaneTab tab } control)
        {
            return;
        }

        var menu = new ContextMenu
        {
            Items =
            {
                tab == Pane?.Main.Active
                    ? Item($"Back to {Pane.Main.BackText}", "Shift+Z", tab.MoveCommand)
                    : Item("Open in the main area", "Shift+Z", tab.MoveCommand),
                new Separator(),
                Item("Close", "Ctrl+W", tab.CloseCommand),
                Item("Close others", null, tab.CloseOthersCommand),
                Item("Close all", null, tab.CloseAllCommand),
            },
        };
        menu.Open(control);
        e.Handled = true;
    }

    private static MenuItem Item(string header, string? gesture, System.Windows.Input.ICommand command) => new()
    {
        Header = header,
        Command = command,
        InputGesture = gesture is null ? null : KeyGesture.Parse(gesture),
    };
}
