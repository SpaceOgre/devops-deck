using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell.SidePane;

namespace DevOpsDeck.App.Shell;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _shell;
    private readonly ItemViews? _itemViews;

    // The item in the main area, and the one footer under it and the side pane: made when an item is first moved there, so a
    // start builds nothing for it.
    private MainItemView? _mainItem;
    private PaneFooter? _mainFooter;

    // The side pane's width while an item has the main area, once its divider was dragged there: not saved, gone on the way back.
    private double? _besideMainWidth;
    private Control? _watchedDetail;
    private Control? _expandedPane;
    private Action? _exitExpansion;

    // The keyboard focus around navigation (see GiveFocusToPage): what had it when the palette opened, how many navigations
    // the user made (to tell whether the palette ran one), whether the last input was a pointer press (no focus ring then),
    // and Enter held through a navigation (its repeats are not the new page's: the router would take them).
    private IInputElement? _beforePalette;
    private int _navigations;
    private int _navigationsAtPaletteOpen;
    private bool _pointerLast;
    private bool _enterDown;
    private bool _swallowEnter;

    // The rail button that had the keyboard focus last (its page key, or its name for the palette's), while nothing outside
    // the rail has had it since: a rebuilt rail (a page came or went) gives it back to the rail, not the page.
    private string? _railFocus;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(PaneStage.ExpansionRequestedEvent, OnPaneExpansionRequested);
        AddHandler(DiagramView.OpenRequestedEvent, OnDiagramOpened);
        AddHandler(DiagramView.CopyRequestedEvent, (_, e) => _ = _shell?.Services.Diagram.CopyAsync(e.Request));
        Columns.SizeChanged += (_, _) => LayOut();
        SideSplitter.DragCompleted += (_, _) =>
        {
            var width = Columns.ColumnDefinitions[3].ActualWidth;
            if (_shell?.SidePane.Main.IsShown == true)
            {
                _besideMainWidth = width;
            }
            else
            {
                _shell?.SidePaneWidth.Save(width);
            }

            LayOut();
        };
        Opened += (_, _) => Dispatcher.UIThread.Post(() => GiveFocusToPage(byUser: false, withoutRing: true), DispatcherPriority.Loaded);
        Rail.AddHandler(KeyDownEvent, OnRailKeyDown);
        Overlay.FocusFallback = () => Dispatcher.UIThread.Post(RestoreFocus, DispatcherPriority.Loaded);
        LinkFolder.FocusFallback = Overlay.FocusFallback;
        SendToClaude.FocusFallback = Overlay.FocusFallback;
        ReplaceToken.FocusFallback = Overlay.FocusFallback;
        ChangeProject.FocusFallback = Overlay.FocusFallback;
        AddHandler(PointerPressedEvent, (_, _) => (_pointerLast, _enterDown, _swallowEnter) = (true, false, false), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => InputWentElsewhere();

        // After OnWindowKeyDown: a window's own tunnel handlers run last added first, so this one has seen the key-down
        // when OnWindowKeyDown asks whether it is a repeat (a FocusReturnTests test fails otherwise).
        KeyRepeat.Attach(this);
        // F5, wherever the focus is (a text box too, whose text stays); a held F5 refreshes once, its repeats ignored. On
        // the way back up, handled or not, so KeyRepeat has seen this key-down whatever order the window's handlers run in.
        AddHandler(TextInputEvent, (_, _) => _shell?.Services.Actions.Editing.TypedInWindow(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnRefreshKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);

        AddHandler(GotFocusEvent, (_, e) => _railFocus = RailKey(e.Source as Visual), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // A diagram of a text, large: its view is made for the first one, so a start builds nothing for it.
    private void OnDiagramOpened(object? sender, DiagramRequestEventArgs e)
    {
        if (_shell?.Services.Diagram is not { } large)
        {
            return;
        }

        if (!Layers.Children.OfType<DiagramOverlay>().Any())
        {
            Layers.Children.Insert(Layers.Children.IndexOf(Overlay), new DiagramOverlay { FocusFallback = Overlay.FocusFallback, DataContext = large });
        }

        large.Open(e.Request);
    }

    // When F5 last went down (the shell's monotonic clock), and how close a key-down must follow it to be a repeat.
    private long? _lastRefreshKey;
    internal static readonly TimeSpan RefreshRepeatWithin = TimeSpan.FromSeconds(1);

    private void OnRefreshKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F5 || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) || DataContext is not MainWindowViewModel shell)
        {
            return;
        }

        // A repeat comes a few dozen milliseconds after the key-down before it. A key-up the window never saw (it landed in
        // a drop-down, its own top level) leaves F5 held as far as KeyRepeat knows: a press after a pause is a new one.
        e.Handled = true;
        var time = shell.Services.Time;
        var now = time.GetTimestamp();
        var repeat = KeyRepeat.IsRepeat(this, e) && _lastRefreshKey is { } last && time.GetElapsedTime(last, now) < RefreshRepeatWithin;
        _lastRefreshKey = now;
        if (!repeat)
        {
            shell.RefreshKey(focusedOnly: e.KeyModifiers == KeyModifiers.Shift);
        }
    }

    /// <summary>Creates the window with the slices' views registered for the page area and the side pane's tabs.</summary>
    public MainWindow(ViewLocator views)
        : this()
    {
        ArgumentNullException.ThrowIfNull(views);
        PageHost.DataTemplates.Add(views);

        // A two-phase action's form (Deploy) is a slice's view model: the confirm dialog draws it with the slice's view.
        Overlay.DataTemplates.Add(views);
        _itemViews = new ItemViews(views);
    }

    /// <summary>The widths the side pane was last laid out with (tests and screenshots read them).</summary>
    public PaneWidths SideLayout { get; private set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        EndExpansion();
        if (_shell is not null)
        {
            _shell.PropertyChanged -= OnShellChanged;
            _shell.Panes.PropertyChanged -= OnShellChanged;
            _shell.SidePane.PropertyChanged -= OnShellChanged;
            _shell.SidePane.Arranged -= OnArranged;
            _shell.PageShown -= OnPageShown;
            _shell.Services.SignInLine.Repaired -= OnSignInRepaired;
            _shell.Services.SignInLine.SettingsAsked -= OnSignInSettingsAsked;
            _shell.Palette.PropertyChanged -= OnPaletteChanged;
            _shell.RailTop.CollectionChanged -= OnRailRebuilt;
            _shell.RailBottom.CollectionChanged -= OnRailRebuilt;
        }

        _shell = DataContext as MainWindowViewModel;
        PaneFooter.SetSlowdown(this, _shell?.Services.Slowdown);
        if (_shell is not null)
        {
            _shell.PropertyChanged += OnShellChanged;
            _shell.Panes.PropertyChanged += OnShellChanged;
            _shell.SidePane.PropertyChanged += OnShellChanged;
            _shell.SidePane.Arranged += OnArranged;
            _shell.SidePane.Main.RememberPlaces = () => new ScrollPlaces(Columns).Restore;
            _shell.PageShown += OnPageShown;
            _shell.Services.SignInLine.Repaired += OnSignInRepaired;
            _shell.Services.SignInLine.SettingsAsked += OnSignInSettingsAsked;
            _shell.Palette.PropertyChanged += OnPaletteChanged;
            _shell.RailTop.CollectionChanged += OnRailRebuilt;
            _shell.RailBottom.CollectionChanged += OnRailRebuilt;
        }

        PlaceItems();
        LayOut();
    }

    // What could not be read meanwhile is read now, and who is signed in is checked, as after a start.
    private void OnSignInRepaired(object? sender, EventArgs e)
    {
        _ = _shell?.Services.Connection.VerifyAsync();
        _shell?.Refresh();

        // The line is gone, and its button may have had the keyboard.
        FocusKeeper.BringBack(this, () =>
        {
            RestoreFocus();
            return [];
        });
    }

    private void OnSignInSettingsAsked(object? sender, EventArgs e)
    {
        _shell?.NavigateTo(MainWindowViewModel.SettingsPage);
        _shell?.StartAction("tab:connection");
    }

    // A tab went to the main area or came back: its view goes with it, then everything is laid out once.
    private void OnArranged(object? sender, EventArgs e)
    {
        EndExpansion();
        if (_shell?.SidePane.Main.IsShown != true)
        {
            _besideMainWidth = null;
        }

        PlaceItems();
        LayOut();
    }

    private MainItemView MainArea()
    {
        if (_mainItem is null)
        {
            _mainItem = new MainItemView { Name = "MainItem", DataContext = _shell!.SidePane.Main };
            _mainFooter = new PaneFooter { Name = "MainFooter", Panes = _shell.Panes };
            Grid.SetColumn(_mainItem, 1);
            Grid.SetColumn(_mainFooter, 1);
            Grid.SetColumnSpan(_mainFooter, 3);
            Grid.SetRow(_mainFooter, 1);

            // Under the side pane, whose strip lies over it in a narrow window.
            Columns.Children.Insert(Columns.Children.IndexOf(PageHost) + 1, _mainItem);
            Columns.Children.Add(_mainFooter);
        }

        return _mainItem;
    }

    // The shown items' views in their places. A view has one parent: it leaves the old place before it takes the new one.
    private void PlaceItems()
    {
        if (_itemViews is not { } views)
        {
            return;
        }

        var side = _shell?.SidePane;
        var beside = views.For(side?.Content);
        var main = views.For(side?.Main.Content);
        Side.Place(null);
        _mainItem?.Place(null);
        Side.Place(beside);
        if (main is not null)
        {
            MainArea().Place(main);
        }

        views.Keep([side?.Content, side?.Main.Content, .. side?.Main.Kept.Select(t => t.Tab.Content) ?? []]);
    }

    // The page's view is built when the page area lays out: give the focus once that is done. Enter held through the
    // user's navigation (on the rail, in the palette) repeats; those repeats are swallowed until it is released. The focus
    // ring shows only after the user's navigation by a key (Enter on the rail, the palette, a shortcut): not after a click
    // and not when the app shows a page by itself (the start, --view, a connection or settings change).
    // Whether the ring shows is decided from the last input when the focus is given, not when the page was shown.
    private void OnPageShown(object? sender, PageShownEventArgs e)
    {
        EndExpansion();
        if (e.ByUser)
        {
            _navigations++;
            _beforePalette = null;
            _swallowEnter |= _enterDown;
        }

        Dispatcher.UIThread.Post(() => GiveFocusToPage(e.ByUser, _pointerLast || !e.ByUser, e.TakesFocus), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The window lost the activation: whatever the user does next (in another app, then Alt+Tab back) is input this window
    /// does not see, so a click before it is no longer the last input. The ring is shown again by default (a click on the
    /// way back sets it aside again), and a held Enter is forgotten. Internal for tests, which cannot deactivate a window.
    /// </summary>
    internal void InputWentElsewhere()
    {
        (_pointerLast, _enterDown, _swallowEnter) = (false, false, false);
        KeyRepeat.Forget(this);
    }

    // When Enter last went down.
    private long? _lastEnterKey;

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        _pointerLast = false;
        if (e.Key != Key.Enter)
        {
            (_enterDown, _swallowEnter) = (false, false);
            return;
        }

        // One press of Enter acts once. In the palette a row may open a level and select another: its repeat must not run
        // that one. A repeat comes soon after the key-down before it; a key-up the window never saw leaves Enter held as
        // far as we know, so a press after a pause is a new one.
        var follows = false;
        if (_shell?.Services.Time is { } time)
        {
            var now = time.GetTimestamp();
            follows = _lastEnterKey is { } last && time.GetElapsedTime(last, now) < RefreshRepeatWithin;
            _lastEnterKey = now;
        }

        _swallowEnter &= follows;
        if (_swallowEnter || (follows && _shell!.Palette.IsOpen && KeyRepeat.IsRepeat(this, e)))
        {
            e.Handled = true;
            return;
        }

        _enterDown = true;
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            (_enterDown, _swallowEnter) = (false, false);
        }
    }

    // The palette opened: remember what had the focus. It closed: unless it ran a navigation (which gives the page the
    // focus itself), give the focus back to that (a filter box, a code box, a row, a rail button), else to the page.
    private void OnPaletteChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PaletteViewModel.IsOpen) || _shell is null)
        {
            return;
        }

        if (_shell.Palette.IsOpen)
        {
            _beforePalette = FocusManager?.GetFocusedElement();
            _navigationsAtPaletteOpen = _navigations;
            return;
        }

        // Closed by Enter: the same press must not reach the page, a dialog or a picker the command opened.
        _swallowEnter |= _enterDown;

        Dispatcher.UIThread.Post(
            () =>
            {
                if (_navigations == _navigationsAtPaletteOpen)
                {
                    RestoreFocus();
                }
            },
            DispatcherPriority.Loaded);
    }

    // After the palette or a dialog the palette started: what had the focus before the palette when it is still there and
    // shown, else the page. A dialog open now keeps it.
    private void RestoreFocus()
    {
        if (_shell?.Services.Actions.IsConfirming == true || _shell?.Services.IsDialogOpen == true)
        {
            return;
        }

        if (_beforePalette is not TopLevel && Shared.Actions.ActionOverlay.CanTakeFocusBack(_beforePalette))
        {
            _beforePalette!.Focus(_pointerLast ? NavigationMethod.Pointer : NavigationMethod.Tab);
            return;
        }

        FocusPage(_pointerLast);
    }

    // The key of the rail button an element is (or is in), else null.
    private string? RailKey(Visual? element) =>
        element?.FindAncestorOfType<Button>(includeSelf: true) is { } button && button.GetVisualAncestors().Contains(Rail)
            ? button.CommandParameter as string ?? Avalonia.Automation.AutomationProperties.GetName(button)
            : null;

    // A page came or went (a connection or settings change) and the rail's buttons were built again: the button that had
    // the focus is gone, so the focus goes back to the rail (the same page's button, else the shown page's), not the page.
    private void OnRailRebuilt(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_railFocus is not { } key)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (_railFocus != key || !IsLost(FocusManager?.GetFocusedElement() as Visual))
                {
                    return;
                }

                var buttons = RailButtons();
                (buttons.FirstOrDefault(b => RailKey(b) == key)
                    ?? buttons.FirstOrDefault(b => b.CommandParameter as string == _shell?.CurrentPageKey))
                    ?.Focus(_pointerLast ? NavigationMethod.Pointer : NavigationMethod.Directional);
            },
            DispatcherPriority.Loaded);
    }

    // Nothing in the window has the keyboard focus, or what has it is gone or hidden.
    private static bool IsLost(Visual? focused) =>
        focused is null or TopLevel || !focused.IsAttachedToVisualTree() || focused is InputElement { IsEffectivelyVisible: false };

    /// <summary>
    /// Gives the shown page the keyboard focus when nothing else should keep it, so the router's keys (<see cref="ListKeyboard"/>)
    /// reach the page as they do after a click in it. A page with panes: its focused pane (the list on a page just shown:
    /// its selected row, else the list's frame). A page without (Settings, Connect): its first control that takes the
    /// focus. Only when the focus is free: none has it (the first show), what had it is gone or hidden (the page shown
    /// before), or, after a navigation the user asked for (<paramref name="byUser"/>), it is on the rail. A text box, an
    /// open dialog or the side pane keep it; after the app's own navigation (a connection or settings change) the rail
    /// keeps it too, also when it was built again meanwhile. <paramref name="withoutRing"/>: a click started it or the app
    /// showed the page by itself, so no focus ring is shown (a Tab afterwards shows it as usual).
    /// <paramref name="takesFocus"/>: a project was chosen, also from the side pane, whose focus the list takes then.
    /// </summary>
    public void GiveFocusToPage(bool byUser = true, bool withoutRing = false, bool takesFocus = false)
    {
        var focused = FocusManager?.GetFocusedElement() as Visual;
        var onRail = focused is not null && (ReferenceEquals(focused, Rail) || focused.GetVisualAncestors().Contains(Rail));

        // After the app's own navigation a focus lost with the rail's rebuild goes back to the rail (OnRailRebuilt).
        var free = byUser ? IsLost(focused) || onRail || takesFocus : IsLost(focused) && _railFocus is null;
        if (free)
        {
            FocusPage(withoutRing);
        }
    }

    private void FocusPage(bool withoutRing)
    {
        // A page without a list (Settings) is as a page without panes: its first control, unless the side pane has the focus.
        if (_shell?.CurrentPage is IPanePage page && (page.HasList || page.Panes.IsSideFocused))
        {
            // The page is shown already: what the footer says of it (why it is another than the one asked for) stays.
            var notice = page.Panes.Notice;
            page.Panes.Focus(page.Panes.Focused, withoutRing);
            page.Panes.Notice = notice;
            return;
        }

        PageHost.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(e => e is not Shared.Design.Controls.PaneFrame && e.Focusable && e.IsEffectivelyVisible && e.IsEffectivelyEnabled && KeyboardNavigation.GetIsTabStop(e))
            ?.Focus(withoutRing ? NavigationMethod.Pointer : NavigationMethod.Tab);
    }

    // Up and Down move between the rail's buttons (Tab still goes on into the page); Home and End go to the first and last.
    private void OnRailKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down or Key.Home or Key.End))
        {
            return;
        }

        var buttons = RailButtons();
        var current = buttons.FindIndex(b => b.IsFocused);
        if (current < 0)
        {
            return;
        }

        var next = e.Key switch
        {
            Key.Up => Math.Max(0, current - 1),
            Key.Down => Math.Min(buttons.Count - 1, current + 1),
            Key.Home => 0,
            _ => buttons.Count - 1,
        };
        buttons[next].Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>The rail's buttons from top to bottom: the pages', then the palette's, then Settings.</summary>
    public List<Button> RailButtons() =>
        Rail.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible)
            .OrderBy(b => b.TranslatePoint(default, Rail)?.Y ?? 0)
            .ToList();

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shell?.SidePane.IsArranging == true)
        {
            // OnArranged lays out once it is all done.
            return;
        }

        if (ReferenceEquals(sender, _shell?.SidePane) && e.PropertyName == nameof(Shared.Items.SidePaneViewModel.Active))
        {
            EndExpansion();
            PlaceItems();
        }

        if (e.PropertyName is nameof(MainWindowViewModel.ShowsSidePane) or nameof(PaneFocus.Focused) or nameof(Shared.Items.SidePaneViewModel.ShowsSelection)
            or nameof(PaneFocus.IsListHidden) or nameof(PaneFocus.IsSideHidden) or nameof(PaneFocus.HasList) or nameof(Shared.Items.SidePaneViewModel.ShowsItem))
        {
            LayOut();
        }
    }

    private void OnPaneExpansionRequested(object? sender, PaneExpansionEventArgs e)
    {
        if (e.Source is not Control pane)
        {
            return;
        }

        if (e.Exit is null)
        {
            if (ReferenceEquals(pane, _expandedPane))
            {
                EndExpansion();
            }

            return;
        }

        EndExpansion();
        var isPage = pane.GetVisualAncestors().Contains(PageHost);
        if (isPage && _shell?.Panes.IsItemInMain == true)
        {
            // The page's selection, beside the item in the main area: it is the tab shown there, also when an item's was.
            _shell.SidePane.ShowSelection();
        }

        _expandedPane = pane;
        _exitExpansion = e.Exit;
        pane.DetachedFromVisualTree += OnExpandedPaneDetached;
        LayOut();
        if (_shell is { } shell)
        {
            shell.Panes.SetExpanded(EndExpansion);

            // The pane on screen takes the keys: whose it is decides, not where the focus was.
            shell.Panes.Focus(isPage ? shell.Panes.WindowPaneOf(Pane.Detail) : pane.GetVisualAncestors().Contains(Side) ? Pane.Side : Pane.Detail, _pointerLast);
        }
    }

    private void OnExpandedPaneDetached(object? sender, VisualTreeAttachmentEventArgs e) => EndExpansion();

    private void EndExpansion()
    {
        if (_expandedPane is not { } pane)
        {
            return;
        }

        pane.DetachedFromVisualTree -= OnExpandedPaneDetached;
        var exit = _exitExpansion;
        _expandedPane = null;
        _exitExpansion = null;
        _shell?.Panes.SetExpanded(null);
        exit?.Invoke();
        LayOut();

        // What had the keyboard may be gone with it (another tab closed the diff): then the focused pane takes it.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_shell is { CurrentPage: IPanePage } shell && !shell.Palette.IsOpen && IsLost(FocusManager?.GetFocusedElement() as Visual))
                {
                    shell.Panes.Focus(shell.Panes.Focused, _pointerLast);
                }
            },
            DispatcherPriority.Background);
    }

    // The side pane's place by PaneLayout: its own column beside the page (wide); in a narrow window the stage, over the
    // page's detail pane (its place and width, which the page's list rule gives as PaneLayout does), with its strip above
    // the detail pane (the page area's PaneStage.TopInset) and, while the selection's tab is shown, nothing more (the
    // page's own detail pane shows under the strip); or nowhere (no tab, or a page without a detail pane: the tabs are
    // kept). The list hidden (Ctrl+B) is the page's to hide (PaneStage.ListHidden on the page area), the side pane hidden
    // (Ctrl+Alt+B) is laid out as no tab; both only hide, so nothing is rebuilt or read again.
    private void LayOut()
    {
        var side = Columns.ColumnDefinitions[3];
        var splitter = Columns.ColumnDefinitions[2];
        var page = Columns.ColumnDefinitions[1];
        var limits = ListPaneSplitter.Limits(this);
        var available = Columns.Bounds.Width - Columns.ColumnDefinitions[0].ActualWidth;
        Columns.SetValue(PaneStage.ExpansionActiveProperty, _expandedPane is not null);
        if (_expandedPane is { } expanded)
        {
            var fromSide = expanded.GetVisualAncestors().Contains(Side);
            var fromMain = expanded.GetVisualAncestors().OfType<MainItemView>().Any();
            Collapse();
            PaneStage.SetListHidden(PageHost, !(fromSide || fromMain) || _shell?.Panes.IsListHidden == true);
            PaneStage.SetTopInset(PageHost, 0);
            PageHost.IsVisible = !fromSide && !fromMain;
            Grid.SetColumn(PageHost, 1);
            _mainItem?.IsVisible = fromMain;
            _mainItem?.SetExpanded(fromMain);
            _mainItem?.Margin = default;
            Side.SetExpanded(fromSide);
            Side.IsVisible = fromSide;
            Side.Margin = default;
            Side.Width = double.NaN;
            Side.HorizontalAlignment = HorizontalAlignment.Stretch;
            Side.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(Side, 1);
            return;
        }

        Side.SetExpanded(false);
        _mainItem?.SetExpanded(false);
        var shows = _shell?.ShowsSidePane == true;
        if (LayOutMain(available, shows, limits))
        {
            return;
        }

        PageHost.IsVisible = true;
        // A page without a list (Settings) is laid out as one whose list is hidden: the page beside the side pane.
        var listHidden = _shell?.CurrentPage is IPanePage panePage && (_shell.Panes.IsListHidden || !panePage.HasList);
        PaneStage.SetListHidden(PageHost, listHidden);
        var widths = PaneLayout.Compute(
            available,
            _shell?.ListPane.Value ?? ListPaneSplitter.Token(this, "Size.ListPane", 560),
            _shell?.SidePaneWidth.Value ?? ListPaneSplitter.Token(this, "Size.SidePane", 440),
            shows,
            limits,
            listHidden);
        SideLayout = widths;
        _shell?.SidePane.IsStage = widths.Mode == PaneMode.Narrow;
        Side.Margin = default;

        switch (widths.Mode)
        {
            case PaneMode.Wide:
                page.MinWidth = listHidden ? limits.DetailMin : limits.ListMin + limits.Splitter + limits.DetailMin;
                splitter.Width = GridLength.Auto;
                side.MinWidth = limits.SideMin;
                side.MaxWidth = PaneLayout.SideMax(available, limits, listHidden);
                side.Width = new GridLength(widths.Side);
                Grid.SetColumn(Side, 3);
                Side.HorizontalAlignment = HorizontalAlignment.Stretch;
                Side.VerticalAlignment = VerticalAlignment.Stretch;
                Side.Width = double.NaN;
                PaneStage.SetTopInset(PageHost, 0);
                SideSplitter.IsVisible = true;
                Side.IsVisible = true;
                break;
            case PaneMode.Narrow:
                Collapse();
                Grid.SetColumn(Side, 1);
                Side.HorizontalAlignment = HorizontalAlignment.Right;

                // The detail pane's own width while it is laid out (it follows a drag of the page's divider), else the rule's;
                // and it ends where the detail pane ends, so the page's footer under the panes stays uncovered.
                var detail = Watch(DetailPane());
                Side.Width = detail is { Bounds.Width: > 0 } ? detail.Bounds.Width : widths.Side;
                Side.Margin = new Thickness(0, 0, 0, BelowDetail(detail));
                Side.VerticalAlignment = _shell?.SidePane.ShowsSelection == true ? VerticalAlignment.Top : VerticalAlignment.Stretch;
                PaneStage.SetTopInset(PageHost, Side.StripHeight(Side.Width));
                Side.IsVisible = true;
                break;
            case PaneMode.TwoColumns:
                Collapse();
                PaneStage.SetTopInset(PageHost, 0);
                Side.IsVisible = false;
                break;
        }

    }

    // One column: the side pane's and its divider's give their room to the page's.
    private void Collapse()
    {
        Columns.ColumnDefinitions[1].MinWidth = 0;
        Columns.ColumnDefinitions[2].Width = new GridLength(0);
        var side = Columns.ColumnDefinitions[3];
        side.MinWidth = 0;
        side.MaxWidth = double.PositiveInfinity;
        side.Width = new GridLength(0);
        SideSplitter.IsVisible = false;
    }

    // An item in the main area (PaneLayout.Place): the item takes the page's place, and the page, its list hidden, is laid
    // out under the side pane's strip as its detail pane is in a narrow window, wherever the side pane is. Nothing is
    // rebuilt: the page only moves, so its list keeps its scroll place. False in the normal layout, whose rows and columns
    // it puts back.
    private bool LayOutMain(double available, bool shows, PaneLimits limits)
    {
        var moved = _shell?.SidePane is { Main.IsShown: true };
        PaneStage.SetFooterHidden(PageHost, moved);
        _mainFooter?.IsVisible = moved;
        _mainItem?.IsVisible = moved;
        var rows = moved ? 1 : 2;
        Grid.SetRowSpan(PageHost, rows);
        Grid.SetRowSpan(Side, rows);
        Grid.SetRowSpan(SideSplitter, rows);
        if (!moved)
        {
            Grid.SetColumn(PageHost, 1);
            return false;
        }

        var side = _shell!.SidePane;
        var saved = _besideMainWidth ?? _shell.SidePaneWidth.Value;
        var widths = PaneLayout.Compute(available, 0, saved ?? ListPaneSplitter.Token(this, "Size.SidePane", 440), shows, limits, listHidden: true);
        SideLayout = widths;
        side.IsStage = widths.Mode == PaneMode.Narrow;
        if (widths.Mode == PaneMode.Wide)
        {
            var column = Columns.ColumnDefinitions[3];
            Columns.ColumnDefinitions[1].MinWidth = limits.DetailMin;
            Columns.ColumnDefinitions[2].Width = GridLength.Auto;
            column.MinWidth = limits.SideMin;
            column.MaxWidth = PaneLayout.SideMax(available, limits, listHidden: true);
            column.Width = new GridLength(widths.Side);
            SideSplitter.IsVisible = true;
        }
        else
        {
            Collapse();
        }

        var places = PaneLayout.Place(widths.Mode, side.ShowsSelection, side.ShowsItem);
        PaneStage.SetListHidden(PageHost, true);
        Side.Margin = default;
        Side.Width = double.NaN;
        Side.HorizontalAlignment = HorizontalAlignment.Stretch;
        Side.VerticalAlignment = places.IsStripOnly ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        Put(Side, places.Strip);
        Put(PageHost, places.Page);
        Put(MainArea(), places.Item);
        var strip = places.Strip == PanePlace.Hidden ? 0 : Side.StripHeight(widths.Side);
        PaneStage.SetTopInset(PageHost, places.Page == PanePlace.Hidden ? 0 : strip);
        MainArea().Margin = new Thickness(0, places.Item == places.Strip ? strip : 0, 0, 0);
        return true;

        static void Put(Control part, PanePlace place)
        {
            part.IsVisible = place != PanePlace.Hidden;
            Grid.SetColumn(part, place == PanePlace.Side ? 3 : 1);
        }
    }

    // How much of the page area lies below the detail pane (its footer), so the stage stops where the detail pane does.
    private double BelowDetail(Control? detail)
    {
        if (detail is not { Bounds.Height: > 0 } || detail.TranslatePoint(new Point(0, detail.Bounds.Height), PageHost) is not { } bottom)
        {
            return 0;
        }

        return Math.Max(0, PageHost.Bounds.Height - bottom.Y);
    }

    // The page's detail pane (marked by ListKeyboard.Attach), or null on a page without one.
    private Control? DetailPane() =>
        PageHost.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => PaneStage.GetIsDetail(c) && c.IsAttachedToVisualTree());

    // Lays out again when the detail pane's size changes (a drag of the page's divider, another page).
    private Control? Watch(Control? detail)
    {
        if (!ReferenceEquals(detail, _watchedDetail))
        {
            _watchedDetail?.SizeChanged -= OnDetailSizeChanged;
            _watchedDetail = detail;
            _watchedDetail?.SizeChanged += OnDetailSizeChanged;
        }

        return detail;
    }

    private void OnDetailSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if ((e.WidthChanged || e.HeightChanged) && SideLayout.Mode == PaneMode.Narrow && _shell?.SidePane.Main.IsShown != true)
        {
            LayOut();
        }
    }
}
