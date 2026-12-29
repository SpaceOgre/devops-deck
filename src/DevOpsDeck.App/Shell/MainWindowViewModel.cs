using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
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
    private readonly OpenPages _open;
    private readonly ProjectPages _projects;
    private readonly FeatureContext _context;
    private readonly ShellActions _actions;
    private readonly ItemRefusals _refusals;
    private readonly ShellCommands _commands;
    private readonly PaletteRecent _recent;
    private readonly List<string> _visited = [];
    private string? _settingsReturnPage;
    private Pane _settingsReturnPane;

    // The project of the pages that show one at a time.
    private ActiveConnection? Project => Services.Shown.Connection;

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

        if (!FeatureRegistry.IsShownIn(page, Services.Settings.Current, _projects.ProjectOf(page)))
        {
            page = _registry.StartPage(Project) is { } start ? _registry.FindPage(start) : null;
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
        (Services, _open) = (services, new OpenPages(services.Shown));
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
        _projects = new ProjectPages(this, registry, _open);
        _commands = new ShellCommands(this, registry, _projects, _context, _recent, _visited, exit);
        Exits = new ExitGuard(this, () => _open.ViewModels, services);
        services.Access.IsHeld = () => services.Actions.IsBusy || services.Drafts.Any(d => d.Unsent is not null)
            || _open.ViewModels.OfType<IHoldsSend>().Any(p => p.HasUnsent);
        Exits.PropertyChanged += (_, e) => OnPropertyChanged(e);

        // Pages hand it to their panels, so a link in a detail pane opens beside.
        Panes.Opener = this;
        SidePane = new SidePaneViewModel(
            Panes,
            () => CurrentPage as IPanePage,
            [.. registry.ItemKinds.Select(k => k.Keys).OfType<KeyKind>()]);
        services.Actions.Editing.Watch(() => (CurrentPage, SidePane.ActiveTab, SidePane.Main.Tab), () => Palette.IsOpen || services.IsDialogOpen);
        SidePane.TabClosed += (_, tab) => _recent.Closed(tab);
        SidePane.Main.PageTitle = () => CurrentPageKey is { } key ? registry.FindPage(key)?.Title : null;
        SidePane.Main.ListPageOf = new ItemListPages(this, registry, _open.Find).Find;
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
        services.Connection.ProjectsChanged += (_, change) =>
        {
            Services.Shown.Follow();
            if (ChangedProjects.Close(this, _recent, change) is { } closed)
            {
                Leave(page => page.Owner == new PageOwner.OneProject(closed) || (page.Owner is PageOwner.AllProjects && !_open.IsOfAll(page.Page)));
            }

            FollowProjects();
        };
        services.Settings.Changed += OnSettingsChanged;
        FollowProjects();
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
        Services.Shown.Follow();
        FollowProjects();
        var key = _projects.StartOn(requested);
        Show(key, byUser: false);
        _projects.SayWhyNotStart(requested, key);
        Notifications.Start();
    }

    /// <summary>
    /// Shows the page registered as <paramref name="pageKey"/> because the user asked for it (the rail, the palette, a key,
    /// a button, a notification's click). One the project shown does not have shows for the first project that has it; one no
    /// project has (<see cref="PageDefinition.IsAvailable"/>) or that is turned off shows the start page instead. An
    /// unregistered key throws.
    /// </summary>
    [RelayCommand]
    public void NavigateTo(string pageKey)
    {
        _projects.Bring(pageKey);
        Show(pageKey, byUser: true);
    }

    /// <inheritdoc />
    public void NavigateTo(string pageKey, ActiveConnection project)
    {
        if (_registry.FindPage(pageKey) is { IsOfOneProject: true } page)
        {
            _projects.Show(page, project);
            return;
        }

        NavigateTo(pageKey);
    }

    /// <summary>Shows a page the project shown has; <paramref name="takesFocus"/>: it takes the keyboard from the side pane too.</summary>
    internal void ShowPage(string pageKey, bool takesFocus) => Show(pageKey, byUser: true, takesFocus);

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

    private void Show(string pageKey, bool byUser, bool takesFocus = false)
    {
        var page = _registry.FindPage(pageKey)
            ?? throw new ArgumentException($"No page named '{pageKey}' is registered.", nameof(pageKey));
        if (!IsAvailable(page))
        {
            if (_registry.StartPage(Project) is not { } start || _registry.FindPage(start) is not { } other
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

        // The same page for another project is another view model.
        var stays = CurrentPage is { } current && ReferenceEquals(current, _open.Find(page, Project));

        // A page is always shown in the normal layout, also the one an item had the main area of.
        SidePane.Main.Leave(show: stays);
        if (stays)
        {
            if (byUser)
            {
                Panes.Notice = null;
            }

            PageShown?.Invoke(this, new PageShownEventArgs(byUser, takesFocus));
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
        var viewModel = _open.Open(page, _context);
        (viewModel as IPageLifecycle)?.OnShowing();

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
        _projects.Update();
        PageShown?.Invoke(this, new PageShownEventArgs(byUser, takesFocus));
    }

    private object? _listWatched;

    private void OnPageListChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPanePage.HasList) or nameof(IPanePage.Projects) && sender is IPanePage page)
        {
            Panes.HasList = page.HasList;
            _projects.SayKeys();

            // Without a list the keys cannot stay on it: the page takes them.
            if (!page.HasList && Panes.IsListFocused)
            {
                Panes.Focus(Pane.Detail, withoutRing: true);
            }
        }
    }

    /// <inheritdoc />
    public bool ShowSummary(NotificationFeed feed, Guid? project = null) => _projects.ShowSummary(feed, project);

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
        Services.Connection.CliSignIn?.PersonAsks();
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
        Pane.Detail => SidePane.Main.Tab is { } main ? () => RefreshFocusedTab(main) : SubjectRefresh(),
        Pane.List => CurrentPage is IPanePage { HasList: true } and IRefreshable page ? page.Refresh : null,
        Pane.Side => SubjectRefresh() ?? (ShowsSidePane && SidePane.ActiveTab is { } tab ? () => RefreshFocusedTab(tab) : null),
    };

    // The page's selection, where the focused pane shows it.
    private Action? SubjectRefresh() => Panes.IsDetailFocused && (CurrentPage as IPanePage)?.SubjectContent is IPaneRefresh pane ? () => pane.RefreshFocused(SelectionLoad.Mark()) : null;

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
        Services.Connection.CliSignIn?.PersonAsks();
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
    /// reading or answering. The palette's own "Refresh" still refreshes. The window calls it once per press, never for a held F5.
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

        // The palette's results answer before a screenshot, as an open dialog's reads do.
        await Services.WhenDialogsIdleAsync();
        if (Palette.IsOpen)
        {
            await Palette.ResultsLoaded;
        }
    }

    /// <summary>The palette's entries for what is shown now (<see cref="ShellCommands.Build"/>). Built only when the palette opens.</summary>
    public IReadOnlyList<PaletteCommand> BuildCommands() => _commands.Build();

    /// <summary>What a close that has to wait says, above everything in the window (a dialog too); null otherwise.</summary>
    public string? ExitNotice => Exits.ExitNotice;

    /// <summary>The sending a close started (<see cref="SendBeforeExit"/>), for tests.</summary>
    public Task Exiting => Exits.Exiting;

    /// <inheritdoc cref="ExitGuard.AskBeforeExit"/>
    public bool AskBeforeExit(Action exit) => Exits.AskBeforeExit(exit);

    internal ExitGuard Exits { get; }

    /// <inheritdoc cref="ExitGuard.SendBeforeExit"/>
    public bool SendBeforeExit(Action exit) => Exits.SendBeforeExit(exit);

    /// <summary>Drops the cached view models of pages tied to the connection (after connecting or disconnecting).</summary>
    public void ResetConnectionPages()
    {
        SidePane.Main.Leave(show: false);

        // An open item's id belongs to the old organisation and project; the app's own items (help topics) stay.
        SidePane.CloseAll(keep: tab => _registry.FindItemKind(tab.Tab.Ref.Kind) is { IsLocal: true });
        _recent.Clear();
        // Its rows name the old connection's items (a search's hits, the selection's actions): closed, the search stopped.
        Palette.Close();
        Drop(o => o.Page.RequiresConnection || o.Page.RecreateOnConnectionChange);
    }

    // Drops the page view models, which stops their reads. The key of the page shown when it was one of them, with nothing shown then.
    private string? Drop(Predicate<OpenPage> isGone)
    {
        string? shown = null;
        foreach (var gone in _open.Take(isGone))
        {
            if (ReferenceEquals(gone.ViewModel, CurrentPage))
            {
                SidePane.Main.Leave(show: false);
                shown = gone.Page.Key;
                (gone.ViewModel as IPageLifecycle)?.OnHidden();
                CurrentPage = null;
                CurrentPageKey = null;
                SidePane.PageShown();
            }

            (gone.ViewModel as IDisposable)?.Dispose();
        }

        return shown;
    }

    // Drops them, and shows the page again when it was one of them: made anew, or the start page when it is not there any more.
    private void Leave(Predicate<OpenPage> isGone)
    {
        if (Drop(isGone) is { } shown)
        {
            Show(shown, byUser: false);
        }
    }

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        // A direct action's Undo belongs to the connection and profile it was sent with.
        Services.Actions.ForgetUndo();

        Services.CloseDialogs();
        var shown = CurrentPageKey;
        ResetConnectionPages();
        Services.Shown.Follow();
        FollowProjects();
        if (CurrentPage is null)
        {
            Show(
                shown is not null && _registry.FindPage(shown) is { } page && !page.RecreateOnConnectionChange && IsAvailable(page)
                    ? shown
                    : _registry.StartPage(Project) ?? HomePage,
                byUser: false);
        }
        else if (CurrentPageKey is { } key && _registry.FindPage(key) is { } current && !IsAvailable(current))
        {
            // A page kept across connections that this connection lacks: never leave the user on it.
            Show(_registry.StartPage(Project) ?? HomePage, byUser: false);
        }
    }

    private bool IsAvailable(PageDefinition page) => _projects.IsAvailable(page);

    // A setting turned a page off or on, moved it or changed what a page shows: the view model of a page that went (or
    // whose shape changed) goes, so it stops its reads; the rail follows. The page shown is built again, or left for the
    // start page when it is turned off.
    private void OnSettingsChanged(object? sender, Shared.Settings.AppSettings settings)
    {
        var shown = Drop(open => !FeatureRegistry.IsShownIn(open.Page, settings, ProjectOf(open)) || OpenPages.ShapeOf(open.Page, settings) != open.Shape);
        FollowProjects();
        if (shown is not null)
        {
            Show(shown, byUser: false);
            if (_registry.FindPage(shown) is { } left && left.SwitchedOnIn(settings) && left.LeftOutIn(settings, Project))
            {
                Panes.Notice = left.LeftOutNotice;
            }
        }
    }

    private ActiveConnection? ProjectOf(OpenPage open) => open.Owner is PageOwner.OneProject { Key: var key } ? Services.Connection.Projects.FirstOrDefault(p => p.Key == key) : _projects.ProjectOf(open.Page);

    // The rail's pages: those any project has, so it stays as it is when another one is shown.
    private IEnumerable<PageDefinition> RailPages() =>
        _registry.AvailablePages(Project, Services.Connection.Projects).Where(p => p.Placement != RailPlacement.None);

    // The row of projects and the rail.
    private void FollowProjects()
    {
        _projects.Update();
        var now = RailPages().Select(p => p.Key);
        if (!RailTop.Concat(RailBottom).Select(r => r.Key).SequenceEqual(now, StringComparer.OrdinalIgnoreCase))
        {
            BuildRail();
        }
    }

    // The rail holds the pages that exist for the connection and are on, in the user's order.
    private void BuildRail()
    {
        RailTop.Clear();
        RailBottom.Clear();
        foreach (var page in RailPages())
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
    internal bool IsPageCreated(string key) => _registry.FindPage(key) is { } page && _open.Find(page, Project) is not null;
}

/// <summary>What <see cref="MainWindowViewModel.PageShown"/> says: whether the user asked for the page.</summary>
public sealed class PageShownEventArgs(bool byUser, bool takesFocus = false) : EventArgs
{
    /// <summary>The page takes the keyboard also from the side pane: a project was chosen, which goes to the page's list.</summary>
    public bool TakesFocus { get; } = takesFocus;

    /// <summary>The user asked for it (the rail, the palette, a key, a button, a notification's click), not the app.</summary>
    public bool ByUser { get; } = byUser;
}
