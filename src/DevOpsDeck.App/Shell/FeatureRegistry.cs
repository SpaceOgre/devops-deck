using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell;

/// <summary>Where a page's entry sits on the icon rail.</summary>
public enum RailPlacement
{
    /// <summary>Not on the rail; reached through navigation or the palette (Connect).</summary>
    None,

    /// <summary>The main group at the top.</summary>
    Top,

    /// <summary>The group at the bottom (Settings).</summary>
    Bottom,
}

/// <summary>A page a feature slice adds to the shell.</summary>
/// <param name="Key">The page's name, used by navigation and <c>--view</c> (<c>home</c>, <c>settings</c>).</param>
/// <param name="Title">The rail tooltip and the palette's "Go to" entry.</param>
/// <param name="IconKey">The icon's resource key in <c>Icons.axaml</c> (<c>Icon.Settings</c>).</param>
/// <param name="Placement">Where the rail shows it.</param>
/// <param name="CreateViewModel">Creates the page's view model the first time it is shown.</param>
public sealed record PageDefinition(
    string Key,
    string Title,
    string IconKey,
    RailPlacement Placement,
    Func<FeatureContext, object> CreateViewModel)
{
    /// <summary>
    /// The page shows data from Azure DevOps: without a connection the shell opens Connect instead, and the
    /// view model is dropped (and disposed) when the connection changes.
    /// </summary>
    public bool RequiresConnection { get; init; }

    /// <summary>The page's view model is dropped when the connection changes, even if it works without one (Connect).</summary>
    public bool RecreateOnConnectionChange { get; init; }

    /// <summary>
    /// The page shows one project at a time, the one chosen in its row of projects (<see cref="ShownProject"/>): its view
    /// model is made with that project's connection (<see cref="FeatureContext.Connection"/>) and kept for each project, and
    /// it opens only for the projects that have it. False (the default): the page is of the whole app (home, Settings).
    /// </summary>
    public bool IsOfOneProject { get; init; }

    /// <summary>
    /// Makes the view model of a page of one project that shows all of them together ("All" in its row, Alt+1), over
    /// <see cref="Shared.Connection.ConnectionService.Projects"/>. Null (the default): the page has no "All".
    /// </summary>
    public Func<FeatureContext, object>? CreateForAll { get; init; }

    /// <summary>A shortcut shown next to the page in the palette, such as <c>Ctrl+,</c>.</summary>
    public string? Shortcut { get; init; }

    /// <summary>
    /// Whether the page exists for a connection (null while there is none): a page that needs something only some
    /// connections have (a profile's deployments section) is left off the rail, the palette and <c>--view</c> without it,
    /// and navigating to it shows home. Asked again whenever the connection changes. Null (the default): always.
    /// </summary>
    public Func<ActiveConnection?, bool>? IsAvailable { get; init; }

    /// <summary>
    /// What the page needs when <see cref="IsAvailable"/> says no, completing "deployments needs …" (<c>a profile with a
    /// deployments section</c>), for <c>--view</c>'s error.
    /// </summary>
    public string? Needs { get; init; }

    /// <summary>
    /// A switch of the page's own in the user's settings (the merge queue's, kept where it was saved before Settings ›
    /// Pages), read instead of <see cref="Shared.Settings.PageLayoutSettings.Off"/>; <see cref="Switch"/> writes it. Null
    /// (the default): the page's switch is the list's.
    /// </summary>
    public Func<Shared.Settings.AppSettings, bool>? IsSwitchedOn { get; init; }

    /// <summary>Writes <see cref="IsSwitchedOn"/>'s switch.</summary>
    public Func<Shared.Settings.AppSettings, bool, Shared.Settings.AppSettings>? Switch { get; init; }

    /// <summary>
    /// What of the settings the page's view model is built from (home's blocks): when it changes the view model is
    /// dropped and built again. Null (the default): nothing.
    /// </summary>
    public Func<Shared.Settings.AppSettings, string>? Shape { get; init; }

    /// <summary>
    /// The kinds of item the page's lists hold (<c>pullrequest</c>), for "Show in Pull requests" on an item in the main
    /// area; the page is an <see cref="IItemListPage"/> then. Empty (the default): the page offers itself for none.
    /// </summary>
    public IReadOnlyList<string> ListsKinds { get; init; } = [];

    /// <summary>
    /// The title of the page's block (home's <c>runs</c>) when the settings turn it off, else null. Null (the default):
    /// the page has no blocks.
    /// </summary>
    public Func<Shared.Settings.AppSettings, string, string?>? BlockTurnedOff { get; init; }

    /// <summary>
    /// The part of Azure DevOps the page shows: when that is refused the page is left out, unless the user shows it anyway
    /// (<see cref="AccessSettings"/>). Null (the default): the page is never left out.
    /// </summary>
    public AccessArea? Area { get; init; }

    /// <summary>
    /// Whether the user can order the page and turn it off (Settings › Pages): every page of the rail's top group.
    /// Settings, at the bottom, is always on, and Connect is not listed.
    /// </summary>
    public bool IsListed => Placement == RailPlacement.Top;

    /// <summary>Whether the page exists for <paramref name="connection"/> (see <see cref="IsAvailable"/>).</summary>
    public bool AvailableFor(ActiveConnection? connection) => IsAvailable?.Invoke(connection) ?? true;

    /// <summary>Whether <paramref name="settings"/> leave the page on (see <see cref="IsSwitchedOn"/>); true without settings.</summary>
    public bool SwitchedOnIn(Shared.Settings.AppSettings? settings) =>
        settings is null || !IsListed || (IsSwitchedOn?.Invoke(settings) ?? !settings.PageOptions.IsOff(Key));

    /// <summary>Whether the page is left out for <paramref name="project"/> because Azure DevOps refused what it shows there; the user's own switch is <see cref="SwitchedOnIn"/>.</summary>
    public bool LeftOutIn(Shared.Settings.AppSettings? settings, ActiveConnection? project) =>
        settings is not null && project is not null && AccessSettings.Of(settings, project.Key).LeavesOut(AccessSettings.PageKey(Key), Area);

    /// <summary>What the footer says when the page is asked for while it is left out.</summary>
    public string LeftOutNotice => $"{Title} is left out: Azure DevOps refused to show {Area?.Refused}. Settings › Pages says more.";

    /// <summary>Why <paramref name="project"/>, one of several, does not have the page, for the footer.</summary>
    public string WhyNotFor(ActiveConnection project, Shared.Settings.AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(project);
        return !AvailableFor(project) ? $"{project.Project} has no {Title} page: it needs {Needs ?? "something this project does not have"}."
            : !SwitchedOnIn(settings) ? $"{Title} is turned off. Settings › Pages turns it on."
            : $"{Title} is left out in {project.Project}: Azure DevOps refused to show {Area?.Refused}. Settings › Pages says more.";
    }

    /// <summary><paramref name="settings"/> with the page turned on or off.</summary>
    public Shared.Settings.AppSettings Switched(Shared.Settings.AppSettings settings, bool on)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Switch?.Invoke(settings, on) ?? settings with { Pages = settings.PageOptions.WithPage(Key, on) };
    }
}

/// <summary>
/// How a slice shows its own kind of item beside the selection (the side pane): <see cref="Create"/> builds the tab for
/// one id. Registered with <see cref="ShellBuilder.AddItemKind"/>; <see cref="INavigator.OpenBeside"/> finds it by
/// <see cref="Kind"/>.
/// </summary>
/// <param name="Kind">The kind's name, lower case, the slice's own constant (<c>workitem</c>); see <see cref="ItemRef"/>.</param>
/// <param name="Title">The kind in words, for messages (<c>work item</c>).</param>
/// <param name="Create">
/// Builds the tab for an id in the context's project (<see cref="FeatureContext.Connection"/>), without reading anything yet (the tab reads when shown); null when the id is not one of this
/// kind's (<c>abc</c> for a pull request) or there is no connection.
/// </param>
public sealed record ItemKindDefinition(string Kind, string Title, Func<FeatureContext, string, IItemTab?> Create)
{
    /// <summary>
    /// The kind's keys (the slice's <c>XxxKeyboard.Kind</c>), which the router asks while a tab of this kind is the side
    /// pane's active one; null: the kind maps no key (every action key is refused there).
    /// </summary>
    public KeyKind? Keys { get; init; }

    /// <summary>
    /// The kind of address (<see cref="ItemAddresses"/>) this kind shows, so a pasted link of it opens here; null: none.
    /// </summary>
    public ItemAddressKind? Address { get; init; }

    /// <summary>
    /// What the command palette's result row shows for an id, read cheaply (a running list's row, else one read by id;
    /// see <see cref="ItemPeek"/>); throws the client's <c>AdoApiException</c> when the item cannot be read. Null: the
    /// row shows the id only.
    /// </summary>
    public Func<FeatureContext, int, CancellationToken, Task<ItemPeek>>? Peek { get; init; }

    /// <summary>
    /// The content's action (its <c>StartAction</c> name) that shows the part of the item an address names once the tab
    /// has read it (a pull request's file: <c>open-file:/src/Retry.cs</c>); null for none. Null: the kind shows no part.
    /// </summary>
    public Func<ItemAddress, string?>? PartAction { get; init; }

    /// <summary>
    /// The app's own item, not one of Azure DevOps (a help topic): it opens without a connection, and its tabs stay open
    /// when the connection changes (every other kind's tabs close then: their ids belong to the old organisation). False
    /// (the default) for every kind read from Azure DevOps.
    /// </summary>
    public bool IsLocal { get; init; }

    /// <summary>The part of Azure DevOps the kind belongs to, so an item of a refused part is explained, not shown as an error.</summary>
    public AccessArea? Area { get; init; }

    /// <summary>The page in the browser of an id, where the id alone makes the address; null: only the link that opened it knows.</summary>
    public Func<ActiveConnection, string, Uri?>? WebAddress { get; init; }
}

/// <summary>One entry of the command palette.</summary>
/// <param name="Title">What the entry does, as the user reads it (<c>Theme: dark</c>).</param>
/// <param name="Run">Runs the command; the palette has closed by then.</param>
public sealed record PaletteCommand(string Title, Action Run)
{
    /// <summary>Muted text after the title, such as the current state.</summary>
    public string? Detail { get; init; }

    /// <summary>The keyboard shortcut that does the same, shown as a key hint.</summary>
    public string? Shortcut { get; init; }

    /// <summary>Other words the filter finds it by, not shown (<c>quit close</c> for Exit).</summary>
    public string? Keywords { get; init; }

    /// <summary>The group it is listed under, given by <see cref="ShellCommands.Build"/>.</summary>
    public PaletteGroup? Group { get; init; }

    /// <summary>The row's text when it differs from <see cref="Title"/>: without the kind or subject its group names already.</summary>
    public string? Label { get; init; }

    /// <summary>Its icon, a key in <c>Icons.axaml</c>; null: the group's.</summary>
    public string? IconKey { get; init; }

    /// <summary>The icon's colour from data (a work item type's), or null.</summary>
    public Shared.Design.HexColour? IconColour { get; init; }

    /// <summary>For a file: its kind, whose icon and colour (<c>FileIcon</c>) show instead of <see cref="IconKey"/>.</summary>
    public Shared.Design.FileKind? FileKind { get; init; }

    /// <summary>
    /// Its place among its group's rows when the palette has just opened (the lowest first, at most
    /// <see cref="PaletteGroup.QuickLimit"/> of a group); null: not among them.
    /// </summary>
    public int? QuickRank { get; init; }

    /// <summary>The level the row opens instead of running (<c>All pages…</c>), or null.</summary>
    public PaletteLevel? Opens { get; init; }

    /// <summary>The text the row searches Azure DevOps for, in a level of its own; null for every other row.</summary>
    public string? SearchFor { get; init; }

    /// <summary>What Shift+Enter and Ctrl+click do when it differs from <see cref="Run"/>: open the row in the browser.</summary>
    public Action? RunInBrowser { get; init; }

    /// <summary>The item a Recent row opens: left out when the typed text's result already shows it.</summary>
    public Shared.Items.ItemRef? Item { get; init; }

    /// <summary>
    /// The command as <paramref name="action"/>'s: its icon, and its place among the just-opened rows when the slice marks
    /// it as a main action (<see cref="Shared.Actions.ActionDescriptor.Main"/>) and it applies now.
    /// </summary>
    public PaletteCommand For(Shared.Actions.ActionDescriptor action, bool canRun)
    {
        ArgumentNullException.ThrowIfNull(action);
        return this with { IconKey = action.Icon, QuickRank = action.Main > 0 && canRun ? action.Main : null };
    }
}

/// <summary>
/// Moves between pages, and opens items beside the selection (<see cref="IItemOpener.OpenBeside"/>: builds the tab through
/// the kind's <see cref="ItemKindDefinition"/> and shows it in the side pane). The shell implements it; view models and
/// commands call it.
/// </summary>
public interface INavigator : IItemOpener
{
    /// <summary>The view model of the page shown now, so palette commands can read its selection; null before the first page.</summary>
    object? CurrentPage { get; }

    /// <summary>Shows the page registered as <paramref name="pageKey"/>, for the project shown where it shows one at a time.</summary>
    void NavigateTo(string pageKey);

    /// <summary>
    /// Shows it for <paramref name="project"/>. When that has no such page its start page shows instead, never the page of
    /// another project.
    /// </summary>
    void NavigateTo(string pageKey, ActiveConnection project) => NavigateTo(pageKey);

    /// <summary>
    /// A click on a summary notification of <paramref name="feed"/>'s kind: its page, or while that is turned off the
    /// best page that shows the data, or a notice that says what is off. The page shows its
    /// <paramref name="project"/>. False when the project is no longer one the app works with; the notice says so.
    /// </summary>
    bool ShowSummary(NotificationFeed feed, Guid? project = null)
    {
        NavigateTo(feed.SummaryPage);
        return true;
    }

    /// <summary>Returns from Settings to the previous page when available.</summary>
    void Back() { }

    /// <summary>Whether Settings has an available return destination.</summary>
    bool CanBack => false;

    /// <summary>Starts a named action of the page shown (an <see cref="IActionPage"/>); false if it has none by that name.</summary>
    bool StartAction(string name);
}

/// <summary>What a feature's factories get: the app's services, navigation and the window's pane focus.</summary>
/// <param name="Services">The services every slice may use.</param>
/// <param name="Navigator">Page navigation.</param>
public sealed record FeatureContext(AppServices Services, INavigator Navigator)
{
    /// <summary>Which pane of the page has the focus: the window's (<see cref="MainWindowViewModel.Panes"/>); a new one in tests.</summary>
    public PaneFocus Panes { get; init; } = new();

    /// <summary>The window's notification service (Settings' Notifications page); null in tests that build pages alone.</summary>
    public NotificationService? Notifications { get; init; }

    private ActiveConnection? _of;

    /// <summary>
    /// The connection of what is made or read: the item's project's for an item kind (<see cref="For"/>), else that of the
    /// project shown (<see cref="ShownProject"/>), so a page is made with it. Null while not connected.
    /// </summary>
    public ActiveConnection? Connection => _of ?? Services.Shown.Connection;

    /// <summary>This context for the first project: what the palette finds by a number or a search.</summary>
    public FeatureContext OfFirst() => this with { _of = Services.Connection.Primary };

    /// <summary>
    /// This context for <paramref name="item"/>'s project; null when the app does not work with that project (any more), or is
    /// not connected.
    /// </summary>
    public FeatureContext? For(Shared.Items.ItemRef item) =>
        Services.Connection.Of(item) is { } connection ? this with { _of = connection } : null;

    /// <summary>The connection, for a read that cannot do without one (an item's peek, a search): its failure is shown as any other read's.</summary>
    public ActiveConnection RequireConnection() =>
        Connection ?? throw new AdoApiException(AdoErrorKind.Unexpected, "Not connected to Azure DevOps.");
}

/// <summary>A page view model that wants to know when it is shown or hidden (to sync faster while visible).</summary>
public interface IPageLifecycle
{
    /// <summary>
    /// The page is about to be shown: one kept for its project takes over what was chosen meanwhile and is saved for all
    /// projects (the view, the scope, the saved views).
    /// </summary>
    void OnShowing()
    {
    }

    void OnShown();

    void OnHidden();
}

/// <summary>A page view model the palette's "Refresh" (and F5) can refresh.</summary>
public interface IRefreshable
{
    void Refresh();
}

/// <summary>
/// A page view model with actions that can be started by name: from the palette, and by <c>--action</c> (which
/// opens an action's confirm dialog for a screenshot).
/// </summary>
public interface IActionPage
{
    /// <summary>Starts the action named <paramref name="name"/> (<c>approve</c>) on the selected item; false if unknown or not possible.</summary>
    bool StartAction(string name);

    /// <summary>
    /// Why <see cref="StartAction"/> would not do <paramref name="name"/> now, in a sentence for the footer's notice
    /// ("There is no team profile yet: …"), or null when it would (or the page does not say).
    /// </summary>
    string? WhyNot(string name) => null;
}

/// <summary>A page view model that loads data after it is shown; screenshots wait for it.</summary>
public interface ILoadingPage
{
    Task WhenLoadedAsync();
}

/// <summary>
/// The pages and palette commands the feature slices registered. Holds no Avalonia types, so the shell's view
/// model and its tests use it as a plain class; views are registered separately with <see cref="ViewLocator"/>.
/// </summary>
public sealed class FeatureRegistry
{
    private readonly List<PageDefinition> _pages = [];
    private readonly List<Func<FeatureContext, IEnumerable<PaletteCommand>>> _commandSources = [];
    private readonly List<Func<FeatureContext, object, IEnumerable<PaletteCommand>>> _subjectCommandSources = [];
    private readonly List<(string PageKey, Func<FeatureContext, IEnumerable<PaletteCommand>> Source)> _pageCommandSources = [];
    private readonly List<ItemKindDefinition> _itemKinds = [];
    private readonly List<NotificationFeed> _notificationFeeds = [];
    private readonly List<PaletteSearchSource> _searchSources = [];

    /// <summary>The groups of the palette's search, in the order registered.</summary>
    public IReadOnlyList<PaletteSearchSource> SearchSources => _searchSources;

    /// <summary>Adds a group of the palette's search; a heading is registered once.</summary>
    public void AddSearchSource(PaletteSearchSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_searchSources.Any(s => s.Heading == source.Heading))
        {
            throw new InvalidOperationException($"A search group named '{source.Heading}' is already registered.");
        }

        _searchSources.Add(source);
    }

    public IReadOnlyList<PageDefinition> Pages => _pages;

    /// <summary>The palette commands that apply on every page (see <see cref="AddCommands"/>).</summary>
    public IReadOnlyList<Func<FeatureContext, IEnumerable<PaletteCommand>>> CommandSources => _commandSources;

    /// <summary>The commands of the page <paramref name="pageKey"/> (ignoring case; see <see cref="AddPageCommands"/>), none for another or no page.</summary>
    public IEnumerable<Func<FeatureContext, IEnumerable<PaletteCommand>>> PageCommandSources(string? pageKey) =>
        _pageCommandSources.Where(s => string.Equals(s.PageKey, pageKey, StringComparison.OrdinalIgnoreCase)).Select(s => s.Source);

    /// <summary>The slices' commands on one subject, a detail view model (see <see cref="AddSubjectCommands"/>).</summary>
    public IReadOnlyList<Func<FeatureContext, object, IEnumerable<PaletteCommand>>> SubjectCommandSources => _subjectCommandSources;

    public IReadOnlyList<ItemKindDefinition> ItemKinds => _itemKinds;

    /// <summary>The kinds of notification the slices find, one feed each.</summary>
    public IReadOnlyList<NotificationFeed> NotificationFeeds => _notificationFeeds;

    /// <summary>Adds the feed of one kind of notification; a kind is registered once.</summary>
    public void AddNotificationKind(NotificationFeed feed)
    {
        ArgumentNullException.ThrowIfNull(feed);
        if (_notificationFeeds.Any(f => f.Kind == feed.Kind))
        {
            throw new InvalidOperationException($"The notification kind '{NotificationKinds.Name(feed.Kind)}' is already registered.");
        }

        _notificationFeeds.Add(feed);
    }

    public void AddPage(PageDefinition page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_pages.Any(p => string.Equals(p.Key, page.Key, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"A page named '{page.Key}' is already registered.");
        }

        _pages.Add(page);
    }

    /// <summary>
    /// Adds palette commands that apply on every page (themes, clearing the cache); <paramref name="source"/> runs each
    /// time the palette opens, so titles can show state. A page's own commands go through <see cref="AddPageCommands"/>.
    /// </summary>
    public void AddCommands(Func<FeatureContext, IEnumerable<PaletteCommand>> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _commandSources.Add(source);
    }

    /// <summary>
    /// Adds the palette commands of one page (its views, scope and filters): <paramref name="source"/> runs each time the
    /// palette opens while the page <paramref name="pageKey"/> is shown, and never on another page.
    /// </summary>
    public void AddPageCommands(string pageKey, Func<FeatureContext, IEnumerable<PaletteCommand>> source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageKey);
        ArgumentNullException.ThrowIfNull(source);
        _pageCommandSources.Add((pageKey, source));
    }

    /// <summary>
    /// Adds the palette commands that act on one subject: <paramref name="source"/> gets a detail view model (the page's
    /// selection's, <see cref="Shared.Panes.IPanePage.SubjectContent"/>, or a side pane tab's content) and gives the
    /// commands that act on it, none for a type that is not the slice's or a pane with nothing selected. Each command must
    /// act on that view model only (its <c>StartAction</c>), never on the page: the shell names it by its subject when
    /// there are two and lists the focused pane's first. Runs each time the palette opens.
    /// </summary>
    public void AddSubjectCommands(Func<FeatureContext, object, IEnumerable<PaletteCommand>> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _subjectCommandSources.Add(source);
    }

    /// <summary>Adds a kind of item that can be opened beside the selection; a kind is registered once.</summary>
    public void AddItemKind(ItemKindDefinition kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (FindItemKind(kind.Kind) is not null)
        {
            throw new InvalidOperationException($"An item kind named '{kind.Kind}' is already registered.");
        }

        if (kind.Address is { } address && FindItemKind(address) is not null)
        {
            throw new InvalidOperationException($"An item kind for {address} addresses is already registered.");
        }

        _itemKinds.Add(kind);
    }

    /// <summary>The kind registered as <paramref name="kind"/> (ignoring case), or null.</summary>
    public ItemKindDefinition? FindItemKind(string? kind) =>
        _itemKinds.FirstOrDefault(k => string.Equals(k.Kind, kind, StringComparison.OrdinalIgnoreCase));

    /// <summary>The kind that shows <paramref name="address"/> addresses (<see cref="ItemKindDefinition.Address"/>), or null.</summary>
    public ItemKindDefinition? FindItemKind(ItemAddressKind address) =>
        _itemKinds.FirstOrDefault(k => k.Address == address);

    public PageDefinition? FindPage(string key) =>
        _pages.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The user's settings now, for the pages a setting can turn off (<see cref="PageDefinition.IsSwitchedOn"/>); null
    /// (tests that build a registry alone): every switch is on.
    /// </summary>
    public Func<Shared.Settings.AppSettings>? Settings { get; set; }

    /// <summary>
    /// Whether <paramref name="page"/> exists for <paramref name="connection"/>, the settings leave it on and Azure DevOps
    /// has not refused what it shows.
    /// </summary>
    public bool IsAvailable(PageDefinition page, ActiveConnection? connection)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.AvailableFor(connection) && IsShownIn(page, Settings?.Invoke(), connection);
    }

    /// <summary>
    /// The project <paramref name="page"/> opens for: the one shown, or, when that has no such page, the first that has it. A
    /// page of the whole app, and one no project has: the one shown.
    /// </summary>
    public ActiveConnection? ProjectWith(PageDefinition page, ActiveConnection? shown, IReadOnlyList<ActiveConnection> projects)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(projects);
        return !page.IsOfOneProject || IsAvailable(page, shown) ? shown : projects.FirstOrDefault(p => IsAvailable(page, p)) ?? shown;
    }

    /// <summary>Whether <paramref name="page"/> is there for any of <paramref name="projects"/>.</summary>
    public bool IsAvailableIn(PageDefinition page, ActiveConnection? shown, IReadOnlyList<ActiveConnection> projects) =>
        IsAvailable(page, ProjectWith(page, shown, projects));

    /// <summary>The pages the rail has: those any of <paramref name="projects"/> has, in the user's order, whichever is shown.</summary>
    public IEnumerable<PageDefinition> AvailablePages(ActiveConnection? shown, IReadOnlyList<ActiveConnection> projects) =>
        OrderedPages().Where(p => IsAvailableIn(p, shown, projects));

    /// <summary>Whether <paramref name="settings"/> show <paramref name="page"/> for <paramref name="connection"/>: on, and not left out there.</summary>
    public static bool IsShownIn(PageDefinition page, Shared.Settings.AppSettings? settings, ActiveConnection? connection)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.SwitchedOnIn(settings) && !page.LeftOutIn(settings, connection);
    }

    /// <summary>The areas whose refusal leaves out a page that <paramref name="connection"/> has and the user has on.</summary>
    public IEnumerable<AccessArea> LeftOutAreas(ActiveConnection? connection)
    {
        var settings = Settings?.Invoke();
        return _pages.Where(p => p.AvailableFor(connection) && p.SwitchedOnIn(settings) && p.LeftOutIn(settings, connection)).Select(p => p.Area!).Distinct();
    }

    /// <summary>The pages that exist for <paramref name="connection"/> and are not turned off, in the user's order.</summary>
    public IEnumerable<PageDefinition> AvailablePages(ActiveConnection? connection) =>
        OrderedPages().Where(p => IsAvailable(p, connection));

    /// <summary>
    /// Every page, with those the user can order (<see cref="PageDefinition.IsListed"/>) in their order (Settings ›
    /// Pages), each other one at its registration place.
    /// </summary>
    public IReadOnlyList<PageDefinition> OrderedPages()
    {
        var listed = _pages.Where(p => p.IsListed).ToList();
        var order = Shared.Settings.PageLayoutSettings.Arrange([.. listed.Select(p => p.Key)], Settings?.Invoke().PageOptions.Order);
        var next = 0;
        return [.. _pages.Select(p => p.IsListed ? FindPage(order[next++])! : p)];
    }

    /// <summary>
    /// The page the app starts on, and shows in place of one that is not there: the one chosen under "Start on" (home
    /// until one is), else the first of the rail that exists and is on, else Settings; null in a registry with none.
    /// </summary>
    public string? StartPage(ActiveConnection? connection)
    {
        var chosen = Settings?.Invoke().PageOptions.Start ?? MainWindowViewModel.HomePage;
        if (FindPage(chosen) is { IsListed: true } page && IsAvailable(page, connection))
        {
            return page.Key;
        }

        return AvailablePages(connection).FirstOrDefault(p => p.IsListed)?.Key ?? FindPage(MainWindowViewModel.SettingsPage)?.Key;
    }

    /// <summary>
    /// Why <c>--view <paramref name="view"/></c> cannot open with <paramref name="connection"/>, or null when it can: an
    /// unknown page lists the pages that exist; a page this connection lacks says what it needs.
    /// </summary>
    public string? ViewProblem(string view, ActiveConnection? connection, IReadOnlyList<ActiveConnection>? projects = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        connection = FindPage(view) is { } asked && projects is not null ? ProjectWith(asked, connection, projects) : connection;
        var choices = AppArguments.ViewChoices(AvailablePages(connection).Select(p => p.Key));
        return FindPage(view) switch
        {
            null => $"{AppArguments.ViewArgument}: unknown page '{view}'; expected {choices}.",
            { } page when !page.AvailableFor(connection) =>
                $"{AppArguments.ViewArgument}: {page.Key} needs {page.Needs ?? "something this connection does not have"}; expected {choices}.",
            { } page when !page.SwitchedOnIn(Settings?.Invoke()) =>
                $"{AppArguments.ViewArgument}: {page.Key} is turned off in Settings › Pages; expected {choices}.",
            { } page when page.LeftOutIn(Settings?.Invoke(), connection) =>
                $"{AppArguments.ViewArgument}: {page.Key} is left out, Azure DevOps refused to show {page.Area!.Refused}; expected {choices}.",
            _ => null,
        };
    }
}
