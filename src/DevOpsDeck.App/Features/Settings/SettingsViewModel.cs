using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>The Settings page's own pages, as its menu lists them; the names are the <c>tab:</c> actions'.</summary>
public enum SettingsTab
{
    /// <summary>Theme, the close button, completed pull requests, technical details.</summary>
    General,

    /// <summary>The page the app starts on, which pages and home blocks show, and in what order.</summary>
    Pages,

    /// <summary>The notification switches and the test notification.</summary>
    Notifications,

    /// <summary>Organisation, project, team, the token, what is stored and leaving.</summary>
    Connection,

    /// <summary>The connection's team profile: its sections, forms, the JSON, Apply, Import and Export.</summary>
    Profile,

    /// <summary>The repositories linked to folders on this computer, and what opens a file.</summary>
    LocalFolders,

    /// <summary>Where "Send to Claude" opens, and its prompt texts.</summary>
    Claude,

    /// <summary>The version and its updates, the folders and the log.</summary>
    About,
}

/// <summary>
/// The Settings page: a menu (<see cref="SettingsTab"/>) and the page chosen in it, each with a view model of its own. A
/// page without a list (<see cref="IPanePage.HasList"/>): the side pane opens beside it (a help topic) with its keys and
/// the one footer, and the page's own controls keep every other key.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject, IActionPage, IPanePage, ILoadingPage, IPageLifecycle, IHoldsDraft, IDisposable
{
    /// <summary>The <c>--action</c> and palette prefix that opens a page: <c>tab:notifications</c>, <c>tab:general</c>.</summary>
    public const string TabActionPrefix = "tab:";

    /// <summary>The former Token tab: Connection has it now, and its action name still works.</summary>
    private const string TokenTabName = "token";

    private readonly AppServices _services;
    private readonly INavigator _navigator;

    /// <summary>Whether the page that opened Settings is still available.</summary>
    public bool CanGoBack => _navigator.CanBack;

    /// <summary>Returns to the page that opened Settings, when one remains available.</summary>
    [RelayCommand]
    private void Back() => _navigator.Back();

    /// <param name="services">The app's services.</param>
    /// <param name="navigator">Pages, and items opened beside (a help topic).</param>
    /// <param name="notifications">The notification service; null where there is none (tests).</param>
    /// <param name="panes">The window's pane focus; null: one of its own (tests of the page alone).</param>
    /// <param name="registry">The app's pages, for Pages and "Start on"; null where there are none (tests).</param>
    public SettingsViewModel(AppServices services, INavigator navigator, NotificationService? notifications = null, PaneFocus? panes = null, FeatureRegistry? registry = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(navigator);
        Panes = panes ?? new PaneFocus();
        Panes.PropertyChanged += OnPanesChanged;
        _services = services;
        _navigator = navigator;
        Pages = registry is null ? null : new PagesViewModel(services, registry);
        General = new GeneralSettingsViewModel(services, navigator);
        Notifications = new NotificationSettingsViewModel(services, navigator, notifications);
        Connection = new ConnectionSettingsViewModel(services, navigator);
        Profile = new ProfileEditorViewModel(services, navigator, Panes);
        LocalFolders = new LocalFoldersViewModel(services);
        Claude = new ClaudeSettingsViewModel(services.Settings);
        About = new AboutSettingsViewModel(services, navigator);
        Profile.PropertyChanged += OnProfileChanged;
        services.Settings.Changed += OnSettingsChanged;
        services.Connection.ProjectsChanged += OnProjectsChanged;
        services.Connection.PropertyChanged += OnConnectionChanged;
        services.Slowdown.PropertyChanged += OnSlowdownChanged;
    }

    public GeneralSettingsViewModel General { get; }

    /// <summary>Null without the app's pages.</summary>
    public PagesViewModel? Pages { get; }

    public NotificationSettingsViewModel Notifications { get; }

    public ConnectionSettingsViewModel Connection { get; }

    public ProfileEditorViewModel Profile { get; }

    public LocalFoldersViewModel LocalFolders { get; }

    public ClaudeSettingsViewModel Claude { get; }

    public AboutSettingsViewModel About { get; }

    /// <summary>The window's pane focus: the page is its one pane, the side pane beside it.</summary>
    public PaneFocus Panes { get; }

    /// <summary>The page's name as the footer's chip and the narrow strip's first tab show it.</summary>
    public const string PageSubjectName = "Settings";

    /// <inheritdoc />
    public string SubjectName => PageSubjectName;

    /// <inheritdoc />
    public IPaneSubject Subject => _subject;

    private readonly SettingsSubject _subject = new();

    /// <inheritdoc />
    public bool HasList => false;

    /// <summary>Team profile's own row of projects (<see cref="ProfileEditorViewModel.Projects"/>); null on the other tabs, and with one project.</summary>
    public ProjectSwitch? Projects => IsProfileTab && Profile.Projects.Count > 0 ? Profile.Projects : null;

    /// <summary>Shows the profile of another project on Team profile; false when it cannot (its changes are not applied) or there is none.</summary>
    public bool ChooseProject(int number) => Projects is not null && Profile.Choose(number);

    /// <summary>
    /// Whether the page draws the pane focus and the footer: only while something is open beside (the side pane has a tab),
    /// so Settings alone looks as it always did.
    /// </summary>
    public bool ShowsPanes => Panes.SideSubject is not null;

    /// <summary>
    /// The footer shows with something beside, for a notice (a notification's click that opens no page), and while Azure
    /// DevOps is slowing the user down.
    /// </summary>
    public bool ShowsFooter => ShowsPanes || Panes.HasNotice || _services.Slowdown.IsSlowed;

    /// <summary>The page's frame shows the focus: the keys go to the page, and the side pane is beside it.</summary>
    public bool IsPaneActive => ShowsPanes && Panes.IsDetailFocused;

    /// <inheritdoc />
    public object? MoveSelection(int delta) => null;

    /// <inheritdoc />
    public IPaneLinks? Links => null;

    /// <summary>The page shown; General when Settings opens.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsGeneralTab), nameof(IsPagesTab), nameof(IsNotificationsTab), nameof(IsConnectionTab), nameof(IsProfileTab),
        nameof(IsLocalFoldersTab), nameof(IsClaudeTab), nameof(IsAboutTab), nameof(IsWidePage), nameof(Projects))]
    public partial SettingsTab Tab { get; set; }

    public bool IsGeneralTab => Tab == SettingsTab.General;

    public bool IsPagesTab => Tab == SettingsTab.Pages;

    public bool IsNotificationsTab => Tab == SettingsTab.Notifications;

    public bool IsConnectionTab => Tab == SettingsTab.Connection;

    public bool IsProfileTab => Tab == SettingsTab.Profile;

    public bool IsLocalFoldersTab => Tab == SettingsTab.LocalFolders;

    public bool IsClaudeTab => Tab == SettingsTab.Claude;

    public bool IsAboutTab => Tab == SettingsTab.About;

    /// <summary>Whether the page shown needs the width of the menu too (<see cref="SettingsLayout"/>).</summary>
    public bool IsWidePage => IsProfileTab && Profile.IsWide;

    /// <summary>A page's name, as the menu has it.</summary>
    public static string TitleOf(SettingsTab tab) => tab switch
    {
        SettingsTab.Profile => "Team profile",
        SettingsTab.LocalFolders => "Folders and editor",
        SettingsTab.General or SettingsTab.Pages or SettingsTab.Notifications or SettingsTab.Connection
            or SettingsTab.Claude or SettingsTab.About => tab.ToString(),
    };

    /// <summary>
    /// Completes once the lists being read and a check of the token have ended (screenshots wait for it).
    /// </summary>
    public async Task WhenLoadedAsync()
    {
        await Profile.WhenPickListsLoadedAsync();
        await LocalFolders.Loaded;
        await LocalFolders.Searched;
        await Connection.WhenIdleAsync();
    }

    /// <inheritdoc />
    public string? UnappliedChanges => Profile.UnsavedChanges;

    /// <inheritdoc />
    public void ShowDraft() => Tab = SettingsTab.Profile;

    /// <inheritdoc />
    public void DiscardDraft() => Profile.Discard();

    [RelayCommand]
    public void SelectTab(string? name)
    {
        if (Find(name) is { } tab)
        {
            Tab = tab;
        }
    }

    public void OnShown()
    {
        OnPropertyChanged(nameof(CanGoBack));
        Shown(Tab);
    }

    public void OnHidden() => Left(Tab);

    partial void OnTabChanging(SettingsTab oldValue, SettingsTab newValue)
    {
        if (oldValue != newValue)
        {
            Left(oldValue);
        }
    }

    partial void OnTabChanged(SettingsTab value)
    {
        _subject.Title = TitleOf(value);
        Shown(value);
    }

    private void Shown(SettingsTab tab)
    {
        if (tab == SettingsTab.LocalFolders)
        {
            _ = LocalFolders.ShowAsync();
        }
        else if (tab == SettingsTab.Notifications)
        {
            Notifications.OnShown();
        }
        else if (tab == SettingsTab.Profile)
        {
            Profile.OnShown();
        }
    }

    private void Left(SettingsTab tab)
    {
        if (tab == SettingsTab.Profile)
        {
            Profile.Left();
        }
        else if (tab == SettingsTab.Connection)
        {
            Connection.OnHidden();
        }
    }

    /// <summary>The <c>--action</c> prefix that turns the master switch on or off: <c>notifications:on</c>.</summary>
    public const string NotificationsActionPrefix = "notifications:";

    /// <summary>The <c>--action</c> prefix that sets what the close button does: <c>close:exit</c> or <c>close:tray</c>.</summary>
    public const string CloseActionPrefix = "close:";

    /// <summary><c>--action merge-queue-page:on|off</c> sets the merge queue page's switch on Pages (only with a merge queue in the profile).</summary>
    public const string MergeQueuePageActionPrefix = "merge-queue-page:";

    /// <summary><c>--action technical-details:on|off</c> sets "Show technical details".</summary>
    public const string TechnicalDetailsActionPrefix = "technical-details:";

    /// <summary>The <c>--action</c> that sends the test notification.</summary>
    public const string TestNotificationActionName = "test-notification";

    /// <summary>
    /// What <see cref="StartAction"/> last started and did not wait for (Disconnect, Clear stored lists, Replace, Remove the
    /// registration): it ends once the view model has acted on the outcome (Disconnect has opened Connect), which is after
    /// the pipeline's <see cref="ActionPipeline.LastRun"/>. Tests wait on it.
    /// </summary>
    public Task Started { get; private set; } = Task.CompletedTask;

    /// <summary>Why a profile action would not be done now (no connection, no profile, JSON that does not read), or null.</summary>
    public string? WhyNot(string name) =>
        name?.StartsWith("profile:", StringComparison.OrdinalIgnoreCase) == true ? Profile.WhyNot(name) : null;

    /// <summary>
    /// The page's <c>--action</c> names (the table in <c>docs/agents/running-and-screenshots.md</c>): <c>tab:&lt;page&gt;</c>
    /// opens one, and an action on a page shows it first. Disconnect, Clear stored lists, Change and Replace open their dialog.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (After(name, TabActionPrefix) is { } page)
        {
            if (Find(page) is not { } tab)
            {
                return false;
            }

            Tab = tab;
            return true;
        }

        if (PagesViewModel.IsAction(name))
        {
            Tab = SettingsTab.Pages;
            return Pages?.StartAction(name) ?? false;
        }

        if (name.StartsWith("local-", StringComparison.OrdinalIgnoreCase))
        {
            Tab = SettingsTab.LocalFolders;
            return LocalFolders.StartAction(name);
        }

        if (name.StartsWith("claude-", StringComparison.OrdinalIgnoreCase))
        {
            Tab = SettingsTab.Claude;
            return Claude.StartAction(name);
        }

        if (name.StartsWith("profile:", StringComparison.OrdinalIgnoreCase) || Is(name, ProfileEditorViewModel.ImportActionName))
        {
            Tab = SettingsTab.Profile;
            return Profile.StartAction(name);
        }

        if (name.StartsWith(UpdateExamples.ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!UpdateExamples.IsElsewhere(name[UpdateExamples.ActionPrefix.Length..]))
            {
                Tab = SettingsTab.About;
            }

            return About.StartAction(name);
        }

        if (After(name, NotificationsActionPrefix) is { } notify)
        {
            return OnOff(notify, on => Notifications.IsOn = on);
        }

        if (After(name, TechnicalDetailsActionPrefix) is { } details)
        {
            return OnOff(details, on => General.ShowTechnicalDetails = on);
        }

        if (After(name, MergeQueuePageActionPrefix) is { } queue)
        {
            return _services.Connection.Projects.Any(p => !string.IsNullOrWhiteSpace(p.Profile.MergeQueue?.StatusContext))
                && OnOff(queue, on => _ = _services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = on } }));
        }

        if (After(name, CloseActionPrefix) is { } close)
        {
            CloseWindowAction? action = Is(close, "exit") ? CloseWindowAction.Exit : Is(close, "tray") ? CloseWindowAction.KeepRunningInTray : null;
            if (action is { } chosen)
            {
                General.SetCloseAction(chosen);
            }

            return action is not null;
        }

        if (Is(name, TestNotificationActionName))
        {
            Notifications.SendTest();
            return Notifications.IsAvailable;
        }

        if (Is(name, RemoveNotificationRegistration.ActionName))
        {
            if (!Notifications.CanRemoveRegistration)
            {
                return false;
            }

            Started = Notifications.RemoveRegistrationAsync();
            return true;
        }

        return _services.Connection.Primary is not null && StartConnectionAction(name);
    }

    public void Dispose()
    {
        Panes.PropertyChanged -= OnPanesChanged;
        Profile.PropertyChanged -= OnProfileChanged;
        Profile.Dispose();
        LocalFolders.Dispose();
        Connection.Dispose();
        Notifications.Dispose();
        About.Dispose();
        _services.Settings.Changed -= OnSettingsChanged;
        _services.Connection.ProjectsChanged -= OnProjectsChanged;
        _services.Connection.PropertyChanged -= OnConnectionChanged;
        _services.Slowdown.PropertyChanged -= OnSlowdownChanged;
    }

    // What another project refuses is named with it.
    private void OnProjectsChanged(object? sender, ProjectsChange change)
    {
        Pages?.Read();
        FollowFolders();
    }

    private void FollowFolders()
    {
        if (LocalFolders.Follow() && IsLocalFoldersTab)
        {
            _ = LocalFolders.ShowAsync();
        }
    }

    private bool StartConnectionAction(string name)
    {
        // The dialogs open over whatever page is shown.
        if (Is(name, Disconnect.ActionName))
        {
            Started = Connection.DisconnectAsync();
            return true;
        }

        if (Is(name, ClearCache.ActionName))
        {
            Started = Connection.ClearCacheAsync();
            return true;
        }

        if (Is(name, ConnectionSettingsViewModel.SwitchActionName))
        {
            Connection.SwitchOrganization();
            return true;
        }

        if (Is(name, ConnectionSettingsViewModel.ChangeProjectActionName))
        {
            Tab = SettingsTab.Connection;
            Started = Connection.ChangeProjectAsync();
            return true;
        }

        if (Is(name, ConnectionSettingsViewModel.AddProjectActionName))
        {
            Tab = SettingsTab.Connection;
            if (!Connection.Projects.CanAdd)
            {
                return false;
            }

            Started = Connection.Projects.AddAsync();
            return true;
        }

        if (Is(name, ConnectionSettingsViewModel.ReplaceTokenActionName))
        {
            Tab = SettingsTab.Connection;
            Started = Connection.ReplaceTokenAsync();
            return true;
        }

        if (Is(name, ConnectionSettingsViewModel.ChangeSignInActionName))
        {
            Tab = SettingsTab.Connection;
            Started = Connection.ChangeSignInAsync();
            return true;
        }

        if (Is(name, TokenTabViewModel.ScopesActionName))
        {
            Tab = SettingsTab.Connection;
            Connection.Token.ShowsScopes = true;
            return true;
        }

        if (Is(name, TokenTabViewModel.CheckActionName))
        {
            Tab = SettingsTab.Connection;
            if (Connection.Token.CheckCommand.CanExecute(null))
            {
                Connection.Token.CheckCommand.Execute(null);
            }

            return true;
        }

        return false;
    }

    // Names only: a number is not one, though an enum would read it.
    private static SettingsTab? Find(string? name) =>
        Is(name, TokenTabName) ? SettingsTab.Connection
        : Enum.GetNames<SettingsTab>().FirstOrDefault(n => Is(n, name)) is { } found ? Enum.Parse<SettingsTab>(found)
        : null;

    private static bool Is(string? name, string? other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    private static string? After(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : null;

    private static bool OnOff(string value, Action<bool> set)
    {
        if (!Is(value, "on") && !Is(value, "off"))
        {
            return false;
        }

        set(Is(value, "on"));
        return true;
    }

    private void OnSlowdownChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(ShowsFooter));

    private void OnPanesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PaneFocus.SideSubject) or nameof(PaneFocus.Focused))
        {
            OnPropertyChanged(nameof(ShowsPanes));
            OnPropertyChanged(nameof(IsPaneActive));
            OnPropertyChanged(nameof(ShowsFooter));
        }

        if (e.PropertyName is nameof(PaneFocus.Notice))
        {
            OnPropertyChanged(nameof(ShowsFooter));
        }
    }

    private void OnProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProfileEditorViewModel.IsWide))
        {
            OnPropertyChanged(nameof(IsWidePage));
        }
        else if (e.PropertyName is nameof(ProfileEditorViewModel.Projects))
        {
            OnPropertyChanged(nameof(Projects));
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        OnPropertyChanged(nameof(CanGoBack));
        General.Read();
        Notifications.Read();
        Pages?.Read();
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CanGoBack));
        Pages?.Read();
        Notifications.ShowStatus();
        FollowFolders();
    }
}
