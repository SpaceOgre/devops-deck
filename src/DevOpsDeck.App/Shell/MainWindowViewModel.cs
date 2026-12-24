using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The shell: the icon rail, the page shown, and the command palette. Pages come from the feature slices
/// through <see cref="FeatureRegistry"/>. Holds no Avalonia types so it can be tested as a plain class.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, INavigator
{
    public const string HomePage = "home";

    /// <summary>Home's action that shows one project, named by its id.</summary>
    public const string HomeProjectAction = "only-project:";
    public const string ConnectPage = "connect";
    public const string SettingsPage = "settings";

    private readonly FeatureRegistry _registry;
    private readonly Dictionary<string, object> _pageViewModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly FeatureContext _context;
    private readonly ShellActions _actions;
    private readonly ItemRefusals _refusals;
    private readonly ShellCommands _commands;
    private readonly ExitGuard _exitGuard;
    private readonly PaletteRecent _recent;
    private readonly List<string> _visited = [];
    private string? _settingsReturnPage;
    private Pane _settingsReturnPane;

    // What each cached view model was built from (PageDefinition.Shape).
    private readonly Dictionary<string, string> _shapes = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool CanBack => BackTarget() is not null;

    // Where Back goes: the page Settings was opened from, or the start page when that one is off or left out; null when
    // there is nowhere to go.
    private PageDefinition? BackTarget()
    {
        if (_settingsReturnPage is not { } key || _registry.FindPage(key) is not { } page)
        {
            return null;
        }

        if (!FeatureRegistry.IsShownIn(page, Services.Settings.Current))
        {
            page = _registry.StartPage(Services.Connection.Primary) is { } start ? _registry.FindPage(start) : null;
            if (page is null || string.Equals(page.Key, SettingsPage, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return IsAvailable(page) && (!page.RequiresConnection || Services.Connection.Primary is not null) ? page : null;
    }

    [ObservableProperty]
    public partial object? CurrentPage { get; private set; }

    [ObservableProperty]
    public partial string? CurrentPageKey { get; private set; }

    /// <param name="registry">The slices' pages, views and commands.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="exit">Closes the app (the palette's Exit); null leaves Exit out.</param>
    public MainWindowViewModel(FeatureRegistry registry, AppServices services, IAppExit? exit = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(services);
        _registry = registry;
        _registry.Settings ??= () => services.Settings.Current;
        Services = services;
        _recent = new PaletteRecent(services.Time);
        Notifications = new NotificationService(registry.NotificationFeeds, services, this);
        _context = new FeatureContext(services, this) { Panes = Panes, Notifications = Notifications };
        Palette = new PaletteViewModel
        {
            Lookup = new PaletteItems(registry, _context),
            Search = new PaletteSearch(registry, _context),
            Time = services.Time,
        };

        _refusals = new ItemRefusals(registry, services);
        _actions = new ShellActions(this, registry);
        _commands = new ShellCommands(this, registry, _context, _recent, _visited, exit);
        _exitGuard = new ExitGuard(this, () => _pageViewModels.Values, services);
        services.Access.IsHeld = () => services.Actions.IsBusy || services.Drafts.Any(d => d.Unsent is not null)
            || _pageViewModels.Values.OfType<IHoldsSend>().Any(p => p.HasUnsent);
        _exitGuard.PropertyChanged += (_, e) => OnPropertyChanged(e);

        // Pages hand it to their panels, so a link in a detail pane opens beside.
        Panes.Opener = this;
        SidePane = new SidePaneViewModel(
            Panes,
            () => CurrentPage as IPanePage,
            [.. registry.ItemKinds.Select(k => k.Keys).OfType<KeyKind>()]);
        SidePane.TabClosed += (_, tab) => _recent.Closed(tab);
        SidePane.Main.PageTitle = () => CurrentPageKey is { } key ? registry.FindPage(key)?.Title : null;
        SidePane.Main.ListPageOf = new ItemListPages(this, registry, key => _pageViewModels.GetValueOrDefault(key)).Find;
        SidePane.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SidePaneViewModel.HasTabs))
            {
                OnPropertyChanged(nameof(ShowsSidePane));
            }
        };
        Panes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PaneFocus.IsSideHidden))
            {
                OnPropertyChanged(nameof(ShowsSidePane));

                // Shown again: as when a page with the side pane is shown again, a tab read a minute ago or more is read again.
                if (ShowsSidePane)
                {
                    SidePane.OnShown();
                }
                else
                {
                    SidePane.OnHidden();
                }
            }
        };
        ListPane = new Shared.Settings.ListPaneWidth(services.Settings);
        SidePaneWidth = new Shared.Settings.SidePaneWidth(services.Settings);
        Title = $"{AppName} {Version}";

        News = new UpdateNews(this);

        services.Connection.Changed += OnConnectionChanged;
        services.Connection.ProjectsChanged += (_, removed) =>
        {
            if (removed is not null)
            {
                RemovedProjects.Close(this, _recent);
            }
        };
        services.Settings.Changed += OnSettingsChanged;
        BuildRail();
    }

    public static string AppName => AppVersion.AppName;

    public string Version { get; } = AppVersion.Current;

    public string Title { get; }

    public AppServices Services { get; }

    /// <summary>What the window says of a new version of the app.</summary>
    public UpdateNews News { get; }

    public ObservableCollection<RailItemViewModel> RailTop { get; } = [];

    public ObservableCollection<RailItemViewModel> RailBottom { get; } = [];

    /// <summary>The command palette: its commands (<see cref="BuildCommands"/>) and the items its text names (<see cref="PaletteItems"/>).</summary>
    public PaletteViewModel Palette { get; }

    /// <summary>
    /// Which pane of the page shown has the focus (the list or the detail pane): one per window, back to the list
    /// whenever another page is shown. Pages get it through <see cref="FeatureContext.Panes"/>.
    /// </summary>
    public PaneFocus Panes { get; } = new();

    /// <summary>
    /// Raised after a page is shown, also when the page asked for is already shown (its rail button clicked again, "Go to"
    /// in the palette). <see cref="PageShownEventArgs.ByUser"/> says whether the user asked for it (<see cref="NavigateTo"/>:
    /// the rail, the palette, a key, a button, a notification's click) or the app did (the start, a connection or settings
    /// change that took the page away). The window gives the page the keyboard focus after the user's navigation unless
    /// something else holds it (a text box, a dialog), so the page's keys work at once however it was reached; after the
    /// app's own it only picks up a focus that was lost.
    /// </summary>
    public event EventHandler<PageShownEventArgs>? PageShown;

    /// <summary>
    /// The notification service: started with the window (<see cref="Start"/>), it holds leases only while a kind is on.
    /// </summary>
    public NotificationService Notifications { get; }

    /// <summary>
    /// The side pane: the items <see cref="OpenBeside"/> opened, one tab each. One per window, kept when another page is
    /// shown, closed when the connection changes; drawn beside the detail pane of a page with a list and a detail pane.
    /// </summary>
    public SidePaneViewModel SidePane { get; }

    /// <summary>
    /// Whether the side pane is drawn: it has a tab, the page shown has a list and a detail pane, and it is not hidden
    /// (<see cref="PaneFocus.IsSideHidden"/>, Ctrl+Alt+B: its tabs are kept).
    /// </summary>
    public bool ShowsSidePane => SidePane.HasTabs && CurrentPage is IPanePage && !Panes.IsSideHidden;

    /// <summary>The list's saved width (the layout rule needs it to place the side pane over the detail pane in a narrow window).</summary>
    public Shared.Settings.ListPaneWidth ListPane { get; }

    /// <summary>The side pane's saved width (<c>sidePaneWidth</c>).</summary>
    public Shared.Settings.SidePaneWidth SidePaneWidth { get; }

    /// <summary>
    /// The page to start on: <paramref name="requested"/> (<c>--view</c>) if it exists for the connection and is on, else
    /// the start page (<see cref="FeatureRegistry.StartPage"/>). A
    /// page that needs a connection opens Connect while there is none. Then the notification service starts following the
    /// settings.
    /// </summary>
    public void Start(string? requested = null)
    {
        // The saved connection is loaded after the window's view model is built and raises no Changed, so the rail
        // built in the constructor would lack the pages only that connection has (Deployments).
        BuildRail();
        var key = requested is not null && _registry.FindPage(requested) is { } page && IsAvailable(page) ? requested : _registry.StartPage(Services.Connection.Primary) ?? HomePage;
        Show(key, byUser: false);
        Notifications.Start();
    }

    /// <summary>
    /// Shows the page registered as <paramref name="pageKey"/> because the user asked for it (the rail, the palette, a key,
    /// a button, a notification's click); a page that does not exist for the connection
    /// (<see cref="PageDefinition.IsAvailable"/>) or is turned off shows the start page instead. An unregistered key throws.
    /// </summary>
    [RelayCommand]
    public void NavigateTo(string pageKey) => Show(pageKey, byUser: true);

    /// <summary>Returns from Settings to the page it was opened from, if still available.</summary>
    [RelayCommand]
    public void Back()
    {
        if (!string.Equals(CurrentPageKey, SettingsPage, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (BackTarget() is not { } target)
        {
            return;
        }

        // Another page than the one left (it was turned off): its list has the focus.
        var pane = string.Equals(target.Key, _settingsReturnPage, StringComparison.OrdinalIgnoreCase) ? _settingsReturnPane : Pane.List;
        _settingsReturnPage = null;
        Show(target.Key, byUser: true);
        Panes.Focus(pane == Pane.Side && !ShowsSidePane ? Pane.Detail : pane);
    }

    private void Show(string pageKey, bool byUser)
    {
        var page = _registry.FindPage(pageKey)
            ?? throw new ArgumentException($"No page named '{pageKey}' is registered.", nameof(pageKey));
        if (!IsAvailable(page))
        {
            if (_registry.StartPage(Services.Connection.Primary) is not { } start || _registry.FindPage(start) is not { } other
                || ReferenceEquals(other, page))
            {
                return;
            }

            page = other;
        }

        if (page.RequiresConnection && Services.Connection.Primary is null && _registry.FindPage(ConnectPage) is { } connect)
        {
            page = connect;
        }

        var stays = string.Equals(CurrentPageKey, page.Key, StringComparison.OrdinalIgnoreCase);

        // A page is always shown in the normal layout, also the one an item had the main area of.
        SidePane.Main.Leave(show: stays);
        if (stays)
        {
            PageShown?.Invoke(this, new PageShownEventArgs(byUser));
            return;
        }

        if (string.Equals(page.Key, SettingsPage, StringComparison.OrdinalIgnoreCase))
        {
            _settingsReturnPage = CurrentPageKey;
            _settingsReturnPane = Panes.Focused;
        }
        else
        {
            _settingsReturnPage = null;
        }

        (CurrentPage as IPageLifecycle)?.OnHidden();
        if (!_pageViewModels.TryGetValue(page.Key, out var viewModel))
        {
            viewModel = page.CreateViewModel(_context);
            _pageViewModels[page.Key] = viewModel;
            _shapes[page.Key] = page.Shape?.Invoke(Services.Settings.Current) ?? string.Empty;
        }

        // A page without a list (Settings) is all detail pane: the focus starts there. A page whose views differ in that
        // (the Sprints page's Plan) says so as it changes.
        (_listWatched as System.ComponentModel.INotifyPropertyChanged)?.PropertyChanged -= OnPageListChanged;
        _listWatched = viewModel;
        (_listWatched as System.ComponentModel.INotifyPropertyChanged)?.PropertyChanged += OnPageListChanged;
        Panes.HasList = viewModel is not IPanePage { HasList: false };
        Panes.Reset();

        CurrentPageKey = page.Key;
        CurrentPage = viewModel;
        _visited.Remove(page.Key);
        _visited.Insert(0, page.Key);
        SidePane.PageShown();
        OnPropertyChanged(nameof(ShowsSidePane));
        if (ShowsSidePane)
        {
            SidePane.OnShown();
        }
        else
        {
            SidePane.OnHidden();
        }

        foreach (var item in RailTop.Concat(RailBottom))
        {
            item.IsActive = string.Equals(item.Key, page.Key, StringComparison.OrdinalIgnoreCase);
        }

        (viewModel as IPageLifecycle)?.OnShown();
        PageShown?.Invoke(this, new PageShownEventArgs(byUser));
    }

    private object? _listWatched;

    private void OnPageListChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IPanePage.HasList) && sender is IPanePage page)
        {
            Panes.HasList = page.HasList;

            // Without a list the keys cannot stay on it: the page takes them.
            if (!page.HasList && Panes.IsListFocused)
            {
                Panes.Focus(Pane.Detail, withoutRing: true);
            }
        }
    }

    /// <inheritdoc />
    public bool ShowSummary(NotificationFeed feed, Guid? project = null)
    {
        ArgumentNullException.ThrowIfNull(feed);
        var settings = Services.Settings.Current;
        var connection = Services.Connection.Primary;
        var of = project is null ? connection : Services.Connection.Projects.FirstOrDefault(p => p.ProjectId == project);
        if (of is null && connection is not null)
        {
            Panes.Notice = "Cannot open the summary: its project is no longer one the app works with.";
            return false;
        }

        // The other pages are the first project's: a summary of another one is on home, with that project chosen.
        IEnumerable<string> pages = of is { IsFirst: false } ? [HomePage] : feed.OtherPages.Prepend(feed.SummaryPage);
        string? off = null;
        string? leftOut = null;
        foreach (var key in pages)
        {
            if (_registry.FindPage(key) is not { } page || !page.AvailableFor(connection))
            {
                continue;
            }

            var block = feed.HomeBlock is { } name ? page.BlockTurnedOff?.Invoke(settings, name) : null;
            if (_registry.IsAvailable(page, connection) && block is null)
            {
                NavigateTo(key);
                if (key == HomePage && project is not null && Services.Connection.Projects.Count > 1)
                {
                    (CurrentPage as IPanePage)?.StartAction(HomeProjectAction + project.Value.ToString("N"));
                }

                return true;
            }

            leftOut ??= off is null && page.SwitchedOnIn(settings) && page.LeftOutIn(settings) ? page.LeftOutNotice : null;

            // Only the first page is named: the summary's own.
            off ??= _registry.IsAvailable(page, connection) ? $"The {block} block of {page.Title}" : page.Title;
        }

        Panes.Notice = leftOut ?? $"{off ?? "The page"} is turned off. Settings › Pages turns it on.";
        return true;
    }

    [RelayCommand]
    public void OpenPalette()
    {
        if (!Services.IsDialogOpen)
        {
            Palette.Open(BuildCommands());
        }
    }

    /// <summary>
    /// The palette's "Refresh", and F5 through <see cref="RefreshKey"/>: refreshes the page's lists; while the side pane
    /// shows a tab, reads that tab's item from Azure DevOps again (<see cref="IItemTab.Reload"/>: a run beside the page, a
    /// work item, a help topic), once even when the page's lists hold it; and each pane reads again what it read on demand
    /// for its item (<see cref="IPaneRefresh"/>: a pull request's conversation, commits and files, a work item's texts and
    /// discussion, a version's contents, an open job's timeline and log), the selection's on the page at once and a tab's
    /// once the page's lists it asked for are in (and a tab's once its item is read too), so the reads those started for
    /// the pane's item are its own and nothing is read twice: one mark of the moment F5 was pressed goes to both. A newer
    /// F5, another page or tab, or a closed tab leaves the pane alone.
    /// </summary>
    [RelayCommand]
    public void Refresh()
    {
        var since = SelectionLoad.Mark();
        var press = ++_refreshes;
        var page = CurrentPage;
        var lists = Services.Sync.RefreshedAsync(() => (page as IRefreshable)?.Refresh());
        if ((page as IPanePage)?.SubjectContent is IPaneRefresh subject)
        {
            _paneRefreshes.Later(lists, subject, since, () => press == _refreshes && ReferenceEquals((CurrentPage as IPanePage)?.SubjectContent, subject));
        }

        var tabRefresh = ++_tabRefreshes;
        foreach (var tab in ShownTabs())
        {
            tab.Reload();
            RefreshTabContent(tab, Task.WhenAll(lists, tab.Loaded), since, tabRefresh);
        }
    }

    /// <summary>The item tabs on screen: the one in the main area, and the side pane's shown one.</summary>
    internal IEnumerable<IItemTab> ShownTabs() =>
        new[] { SidePane.Main.Tab, ShowsSidePane ? SidePane.ActiveTab : null }.OfType<IItemTab>();

    // F5 presses so far: a pane's refresh still waiting when another press comes is left to that one.
    private long _refreshes;
    private long _tabRefreshes;

    private readonly PaneRefreshes _paneRefreshes = new();

    private void RefreshTabContent(IItemTab tab, Task first, long since, long tabRefresh)
    {
        var refresh = _refreshes;
        if (tab.Content is IPaneRefresh pane)
        {
            _paneRefreshes.Later(first, pane, since, () => refresh == _refreshes && tabRefresh == _tabRefreshes
                && ShownTabs().Contains(tab) && ReferenceEquals(tab.Content, pane));
        }
    }

    private Action? FocusedRefresh() => Panes.Focused switch
    {
        Pane.Detail when SidePane.Main.Tab is { } main => () => RefreshFocusedTab(main),
        Pane.List when CurrentPage is IPanePage { HasList: true } and IRefreshable page => page.Refresh,
        Pane.Detail or Pane.Side when Panes.IsDetailFocused && (CurrentPage as IPanePage)?.SubjectContent is IPaneRefresh pane =>
            () => pane.RefreshFocused(SelectionLoad.Mark()),
        Pane.Side when ShowsSidePane && SidePane.ActiveTab is { } tab => () => RefreshFocusedTab(tab),
        _ => null,
    };

    /// <summary>Whether the focused pane has something of its own to read again.</summary>
    internal bool CanRefreshFocusedPane => FocusedRefresh() is not null;

    private void RefreshFocusedTab(IItemTab tab)
    {
        var since = SelectionLoad.Mark();
        tab.ReloadItem();
        RefreshTabContent(tab, tab.Loaded, since, ++_tabRefreshes);
    }

    public void RefreshFocusedPane()
    {
        if (FocusedRefresh() is { } refresh)
        {
            refresh();
        }
        else if (CurrentPage is IPanePage { HasList: true, SubjectContent: not null } && Panes.IsDetailFocused)
        {
            Panes.Notice = "This detail uses the list's data. F5 refreshes the list.";
        }
    }

    /// <summary>
    /// F5 refreshes the page and Shift+F5 refreshes the focused pane, except while a confirm dialog or a form is open (or an
    /// action is being sent) or the palette is open, when it does nothing, so nothing changes behind what the user is
    /// reading or answering. The palette's own "Refresh" still refreshes. The window calls it once per press: a held F5's
    /// repeats are ignored.
    /// </summary>
    public void RefreshKey(bool focusedOnly = false)
    {
        if (Services.Actions.IsBusy || Palette.IsOpen || Services.IsDialogOpen)
        {
            return;
        }

        if (focusedOnly)
        {
            RefreshFocusedPane();
        }
        else
        {
            Refresh();
        }
    }

    /// <summary>
    /// Starts a named action of what is shown (<c>--action approve</c>): the window's own (<see cref="ShellActions"/>), else
    /// the focused pane's; false if there is none by that name.
    /// </summary>
    public bool StartAction(string name) => _actions.Start(name);

    /// <inheritdoc />
    public IItemTab? OpenBeside(ItemRef item) => Open(item).Tab;

    /// <inheritdoc />
    public IItemTab? OpenBeside(ItemRef item, Func<Task> inBrowser) => Open(item, inBrowser).Tab;

    /// <inheritdoc />
    public bool ShowChoices(string prompt, IReadOnlyList<ItemChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var group = new PaletteGroup(PaletteGroupKind.Choices, string.Empty, "Icon.ChevronRight");
        Palette.Open([.. choices.Select(c => new PaletteCommand(c.Title, c.Run) { Detail = c.Detail, Group = group })], prompt);
        return true;
    }

    /// <inheritdoc />
    public bool IsShowing(IItemTab tab) => SidePane.IsShowing(tab);

    /// <summary>
    /// Hides or shows the list of the page shown (Ctrl+B does the same through the router): only hidden, nothing in it
    /// changes. Hiding it while it has the focus moves the focus (<see cref="PaneFocus.FocusAfterHide"/>). False on a page
    /// without a list and a detail pane.
    /// </summary>
    public bool SetListHidden(bool hidden)
    {
        if (CurrentPage is not IPanePage { HasList: true } page || Panes.IsItemInMain)
        {
            return false;
        }

        Panes.EndExpansion();
        Panes.SetListHidden(hidden, Panes.FocusAfterHide(Pane.List, page.SubjectName is not null));
        return true;
    }

    /// <summary>
    /// Hides or shows the side pane (Ctrl+Alt+B): only hidden, its tabs and their contents stay. Hiding it while it has the
    /// focus moves the focus back where it came from. False on a page without a list and a detail pane, or without a tab.
    /// </summary>
    public bool SetSideHidden(bool hidden)
    {
        if (CurrentPage is not IPanePage page || !SidePane.HasTabs)
        {
            return false;
        }

        Panes.EndExpansion();
        Panes.SetSideHidden(hidden, Panes.FocusAfterHide(Pane.Side, page.SubjectName is not null || !page.HasList));
        return true;
    }

    /// <summary>Whether the item opened beside, or shows as the list's selection already.</summary>
    internal bool TryOpenBeside(ItemRef item) => Open(item).How != Opened.Not;

    private enum Opened
    {
        Not,
        Tab,
        Selection,
    }

    // Opens a tab for the item, or, when the item is the list's selection (the detail pane shows it already), focuses the
    // detail pane: one item is never shown twice side by side by a link.
    private (Opened How, IItemTab? Tab) Open(ItemRef item, Func<Task>? inBrowser = null)
    {
        if (_registry.FindItemKind(item.Kind) is not { } kind)
        {
            Panes.Notice = $"Cannot open {item.InProject}: no page knows that kind of item.";
            return (Opened.Not, null);
        }

        // The app's own items (a help topic) need no connection; every other kind's id belongs to one.
        if (Services.Connection.Primary is null && !kind.IsLocal)
        {
            Panes.Notice = $"Cannot open {item.InProject}: not connected to Azure DevOps.";
            return (Opened.Not, null);
        }

        if ((kind.IsLocal ? _context : _context.For(item)) is not { } context)
        {
            Panes.Notice = $"Cannot open {item.InProject}: its project is no longer one the app works with.";
            return (Opened.Not, null);
        }

        if (kind.Create(context, item.Id) is not { } tab)
        {
            Panes.Notice = $"Cannot open {item.InProject}: '{item.Id}' is not a {kind.Title} id.";
            return (Opened.Not, null);
        }

        // Beside or in the detail pane, it needs a pane a full-page diff covers.
        Panes.EndExpansion();

        // The kind spells the id its own way (!4821 and 4821 are one pull request): compare the tab's.
        if (CurrentPage is IPanePage { Subject: { } subject } page && subject.Ref == tab.Ref)
        {
            tab.Dispose();
            page.ClaimSelection();

            // The detail pane, or the selection's tab beside an item in the main area.
            Panes.SetSideHidden(Panes.IsSideHidden && !Panes.IsItemInMain, Panes.Focused);
            SidePane.ShowSelection();
            return (Opened.Selection, null);
        }

        // The side pane takes the focus where it is drawn (a page with a list and a detail pane).
        var shown = SidePane.Open(tab, kind.Keys, focus: CurrentPage is IPanePage);
        SidePane.Explain(shown, _refusals.Explain, inBrowser);
        _recent.Opened(shown, kind.IsLocal);
        return (Opened.Tab, shown);
    }

    /// <summary>
    /// Completes once the page shown has loaded its data, and the side pane's shown tab its item (screenshots wait for
    /// this); after F5, also once each pane has started its own reads and they are in.
    /// </summary>
    public async Task WhenIdleAsync()
    {
        // What is checked again may bring a page back.
        await Services.Access.Checked;

        // First: the loads awaited below include the ones these start.
        await _paneRefreshes.Waiting;

        if (CurrentPage is ILoadingPage loading)
        {
            await loading.WhenLoadedAsync();
        }

        foreach (var tab in ShownTabs().ToList())
        {
            await tab.WhenIdleAsync();
            await ((tab.Content as IPaneRefresh)?.WhenReadAsync() ?? Task.CompletedTask);
        }

        await (((CurrentPage as IPanePage)?.SubjectContent as IPaneRefresh)?.WhenReadAsync() ?? Task.CompletedTask);

        // An open form's dry run (Deploy, Redeploy) answers before a screenshot, and the palette's results their reads.
        await Services.Actions.WhenFormIdleAsync();
        await Services.WhenDialogsIdleAsync();
        if (Palette.IsOpen)
        {
            await Palette.ResultsLoaded;
        }
    }

    /// <summary>The palette's entries for what is shown now (<see cref="ShellCommands.Build"/>). Built only when the palette opens.</summary>
    public IReadOnlyList<PaletteCommand> BuildCommands() => _commands.Build();

    /// <summary>What a close that has to wait says, above everything in the window (a dialog too); null otherwise.</summary>
    public string? ExitNotice => _exitGuard.ExitNotice;

    /// <summary>The sending a close started (<see cref="SendBeforeExit"/>), for tests.</summary>
    public Task Exiting => _exitGuard.Exiting;

    /// <inheritdoc cref="ExitGuard.AskBeforeExit"/>
    public bool AskBeforeExit(Action exit) => _exitGuard.AskBeforeExit(exit);

    /// <inheritdoc cref="ExitGuard.SendBeforeExit"/>
    public bool SendBeforeExit(Action exit) => _exitGuard.SendBeforeExit(exit);

    /// <inheritdoc cref="ExitGuard.WaitAgain"/>
    public void WaitAgain() => _exitGuard.WaitAgain();

    /// <summary>Drops the cached view models of pages tied to the connection (after connecting or disconnecting).</summary>
    public void ResetConnectionPages()
    {
        SidePane.Main.Leave(show: false);

        // An open item's id belongs to the old organisation and project; the app's own items (help topics) stay.
        SidePane.CloseAll(keep: tab => _registry.FindItemKind(tab.Tab.Ref.Kind) is { IsLocal: true });
        _recent.Clear();
        // Its rows name the old connection's items (a search's hits, the selection's actions): closed, the search stopped.
        Palette.Close();
        foreach (var page in _registry.Pages.Where(p => p.RequiresConnection || p.RecreateOnConnectionChange))
        {
            if (_pageViewModels.Remove(page.Key, out var viewModel))
            {
                if (ReferenceEquals(viewModel, CurrentPage))
                {
                    (viewModel as IPageLifecycle)?.OnHidden();
                    CurrentPage = null;
                    CurrentPageKey = null;
                    SidePane.PageShown();
                }

                (viewModel as IDisposable)?.Dispose();
            }
        }
    }

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        // A direct action's Undo belongs to the connection and profile it was sent with.
        Services.Actions.ForgetUndo();

        Services.CloseDialogs();
        var shown = CurrentPageKey;
        ResetConnectionPages();
        BuildRail();
        if (CurrentPage is null)
        {
            Show(
                shown is not null && _registry.FindPage(shown) is { } page && !page.RecreateOnConnectionChange && IsAvailable(page)
                    ? shown
                    : _registry.StartPage(Services.Connection.Primary) ?? HomePage,
                byUser: false);
        }
        else if (CurrentPageKey is { } key && _registry.FindPage(key) is { } current && !IsAvailable(current))
        {
            // A page kept across connections that this connection lacks: never leave the user on it.
            Show(_registry.StartPage(Services.Connection.Primary) ?? HomePage, byUser: false);
        }
    }

    private bool IsAvailable(PageDefinition page) => _registry.IsAvailable(page, Services.Connection.Primary);

    // A setting turned a page off or on, moved it or changed what a page shows: the view model of a page that went (or
    // whose shape changed) goes, so it stops its reads; the rail follows. The page shown is built again, or left for the
    // start page when it is turned off.
    private void OnSettingsChanged(object? sender, Shared.Settings.AppSettings settings)
    {
        string? shown = null;
        foreach (var page in _registry.Pages.Where(p => _pageViewModels.ContainsKey(p.Key)).ToList())
        {
            var off = !FeatureRegistry.IsShownIn(page, settings);
            if (!off && (page.Shape?.Invoke(settings) ?? string.Empty) == _shapes.GetValueOrDefault(page.Key, string.Empty))
            {
                continue;
            }

            _pageViewModels.Remove(page.Key, out var viewModel);
            if (ReferenceEquals(viewModel, CurrentPage))
            {
                SidePane.Main.Leave(show: false);
                shown = page.Key;
                (viewModel as IPageLifecycle)?.OnHidden();
                CurrentPage = null;
                CurrentPageKey = null;
                SidePane.PageShown();
            }

            (viewModel as IDisposable)?.Dispose();
        }

        var rail = RailTop.Concat(RailBottom).Select(r => r.Key);
        var now = _registry.AvailablePages(Services.Connection.Primary).Where(p => p.Placement != RailPlacement.None).Select(p => p.Key);
        if (!rail.SequenceEqual(now, StringComparer.OrdinalIgnoreCase))
        {
            BuildRail();
        }

        if (shown is not null)
        {
            Show(shown, byUser: false);
            if (_registry.FindPage(shown) is { } left && left.SwitchedOnIn(settings) && left.LeftOutIn(settings))
            {
                Panes.Notice = left.LeftOutNotice;
            }
        }
    }

    // The rail holds the pages that exist for the connection and are on, in the user's order.
    private void BuildRail()
    {
        RailTop.Clear();
        RailBottom.Clear();
        foreach (var page in _registry.AvailablePages(Services.Connection.Primary).Where(p => p.Placement != RailPlacement.None))
        {
            var item = new RailItemViewModel(page.Key, page.Title, page.IconKey, page.Shortcut, NavigateToCommand)
            {
                IsActive = string.Equals(page.Key, CurrentPageKey, StringComparison.OrdinalIgnoreCase),
            };
            (page.Placement == RailPlacement.Top ? RailTop : RailBottom).Add(item);
        }

        News.Mark();
    }

    /// <summary>For tests: whether a page's view model has been created and is cached.</summary>
    internal bool IsPageCreated(string key) => _pageViewModels.ContainsKey(key);
}

/// <summary>What <see cref="MainWindowViewModel.PageShown"/> says: whether the user asked for the page.</summary>
public sealed class PageShownEventArgs(bool byUser) : EventArgs
{
    /// <summary>The user asked for it (the rail, the palette, a key, a button, a notification's click), not the app.</summary>
    public bool ByUser { get; } = byUser;
}
