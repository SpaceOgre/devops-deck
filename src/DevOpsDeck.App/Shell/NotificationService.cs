using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Turns fresh list values into notifications: the shell composes the feeds the slices register
/// (<see cref="ShellBuilder.AddNotificationKind"/>), as it composes their item kinds. It holds a feed (a lease on the slice's list) for each kind that is on
/// in each project the app works with, and only while there is a connection, so with everything off it costs no request and holds nothing. On each fresh
/// value it asks the slice's rule what is new against the memory (<see cref="INotificationMemory"/>), records what the
/// value holds, and hands the events to the <see cref="INotifier"/>: one by one up to <see cref="MaxSeparate"/> per
/// kind and check, else one summary. A first check of a kind on a connection (no baseline: the first run, a kind just
/// turned on, after Clear stored lists, on another organisation or another project) records everything and notifies nothing.
/// Start it on the UI thread: leases start sources there, and fresh values arrive there.
/// </summary>
public sealed class NotificationService : IDisposable
{
    /// <summary>More events than this of one kind in one check become one summary.</summary>
    public const int MaxSeparate = 3;

    /// <summary>How long a notification stays in the notification centre.</summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromDays(1);

    /// <summary>The note under the status line while the close button exits the app (the default).</summary>
    public const string WhenTheyArrive = "While DevOpsDeck is running, also minimised";

    /// <summary>The same while the close button keeps the app running in the tray.</summary>
    public const string WhenTheyArriveInTray = "While DevOpsDeck is running, also with the window closed";

    /// <summary>How long Pause notifications lasts.</summary>
    public static readonly TimeSpan PauseLength = TimeSpan.FromHours(1);

    /// <summary>The status line while another instance shows the notifications.</summary>
    public const string OtherInstanceText =
        "Another DevOpsDeck window shows the notifications and receives their clicks; this one shows none. Close the other one, then turn Notify me off and on again here.";

    private readonly IReadOnlyList<NotificationFeed> _feeds;
    private readonly SettingsStore _settings;
    private readonly ConnectionService _connections;
    private readonly SyncEngine _sync;
    private readonly INotificationMemory _memory;
    private readonly INotifier _notifier;
    private readonly INotificationRegistrar _registrar;
    private readonly INavigator _navigator;
    private readonly IAppLog _log;
    private readonly TimeProvider _time;
    private readonly Dictionary<(NotificationKind Kind, ProjectKey Project), Subscription> _subscriptions = [];

    // What is checked in the first project (or would be, once connected).
    private HashSet<NotificationKind> _on = [];
    private Task _chain = Task.CompletedTask;
    private bool _started;
    private bool _enabled;
    private string? _shownFor;
    private bool _toldNotShown;
    private bool _toldPaused;
    private DateTimeOffset? _pausedUntil;
    private bool _disposed;

    public NotificationService(IReadOnlyList<NotificationFeed> feeds, AppServices services, INavigator navigator)
    {
        ArgumentNullException.ThrowIfNull(feeds);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(navigator);
        _feeds = feeds;
        _settings = services.Settings;
        _connections = services.Connection;
        _sync = services.Sync;
        _memory = services.NotificationMemory;
        _notifier = services.Notifier;
        _registrar = services.NotificationRegistrar;
        _navigator = navigator;
        _log = services.Log;
        _time = services.Time;
    }

    /// <summary>Raised when what <see cref="StatusText"/> says may have changed.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>The kinds with a feed now (each holds a lease on its list, in one project or several).</summary>
    public IReadOnlyCollection<NotificationKind> Subscribed => [.. _subscriptions.Keys.Select(k => k.Kind).Distinct()];

    /// <summary>Whether there is a registration with the operating system to remove (Windows, not fixture mode).</summary>
    public bool CanRemoveRegistration => _registrar.CanRegister;

    /// <summary>
    /// The status line of the Notifications page: what is missing for notifications to arrive (later also Windows' own
    /// on or off). Nothing is said about the master switch: the switch says it.
    /// </summary>
    public string StatusText
    {
        get
        {
            var settings = _settings.Current.NotificationOptions;
            if (!settings.Enabled)
            {
                return "Off. Nothing is checked for notifications.";
            }

            if (_connections.Primary is null)
            {
                return "Not connected: nothing is checked until you connect.";
            }

            if (!NotificationKinds.All.Any(settings.IsOn))
            {
                return "Every kind is off: nothing is checked.";
            }

            if (Checked.All(p => KindsOn(_settings.Current, p).Count == 0))
            {
                return "Nothing is checked: Azure DevOps refuses to show what the kinds that are on are about.";
            }

            if (_registrar.Outcome == RegistrationOutcome.OtherInstance)
            {
                return OtherInstanceText;
            }

            if (PausedUntil is { } until)
            {
                return $"Paused until {LocalTime(until)} from the tray: what arrives meanwhile is noted without a notification.";
            }

            return _notifier.Status.Text;
        }
    }

    /// <summary>
    /// <see cref="StatusText"/> when it says why notifications do not arrive, or null: they do, or the master switch is off,
    /// which the switch says.
    /// </summary>
    public string? StatusProblem =>
        !_settings.Current.NotificationOptions.Enabled || (StatusText == _notifier.Status.Text && _notifier.Status.ShowsNative)
            ? null
            : StatusText;

    /// <summary>
    /// Until when notifications are paused (the tray's "Pause notifications for 1 hour"), or null when they are not (also
    /// once that time has passed). In memory only: a restart ends a pause.
    /// </summary>
    public DateTimeOffset? PausedUntil => _pausedUntil is { } until && until > _time.GetUtcNow() ? until : null;

    /// <summary>
    /// Pauses notifications for <see cref="PauseLength"/>: the lists keep polling and every check still records what it
    /// finds, so nothing that arrived meanwhile is notified when the pause ends (no flood); only the notifier is not called.
    /// </summary>
    public void Pause()
    {
        _pausedUntil = _time.GetUtcNow() + PauseLength;
        _toldPaused = false;
        _log.Info("notifications", "Paused for 1 hour from the tray.");
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ends a pause now.</summary>
    public void Resume()
    {
        if (_pausedUntil is null)
        {
            return;
        }

        _pausedUntil = null;
        _log.Info("notifications", "Resumed.");
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary><paramref name="at"/> as a local clock time ("10:30"), in the time zone of the app's clock.</summary>
    public string LocalTime(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Says once, as a notification, where the app went when its window was first closed to the tray: only when
    /// notifications are on and show outside the app (else nothing native can show, and the Settings line and the in-app
    /// toast given when the setting was chosen have said it). True when it was shown. A click opens nothing of its own;
    /// it brings the window back, as every click does.
    /// </summary>
    public bool ShowStillRunning()
    {
        if (!_settings.Current.NotificationOptions.Enabled || !_notifier.Status.ShowsNative || _registrar.Outcome == RegistrationOutcome.OtherInstance)
        {
            return false;
        }

        _notifier.Show(new NotificationToast(
            NotificationKind.ReviewRequested,
            "tray",
            "DevOpsDeck is still running",
            "Closing the window keeps it in the tray (the notification area). Exit is in its menu.",
            null,
            null,
            _connections.Primary?.CacheKey ?? string.Empty,
            1,
            _time.GetUtcNow() + Expiry)
        { IsTest = true });
        return true;
    }

    /// <summary>Follows the settings and the connection from now on, and drops the memory of every kind that is off.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        _settings.Changed += OnSettingsChanged;
        _connections.Changed += OnConnectionChanged;
        _connections.ProjectsChanged += OnProjectsChanged;
        _on = KindsOn(_settings.Current, _connections.Primary);
        _enabled = _settings.Current.NotificationOptions.Enabled;
        _shownFor = _connections.Primary?.CacheKey;
        foreach (var kind in NotificationKinds.All.Where(k => !_on.Contains(k)))
        {
            ForgetOff(kind, _settings.Current);
        }

        if (_enabled)
        {
            // Registered at every start while notifications are on (it rewrites what moved, the exe's path), and never for
            // someone who never turns them on.
            _ = _registrar.Register();
        }

        // Also of a saved project whose token is gone: connecting with another one must not be checked against its memory.
        if ((_connections.Primary?.Key ?? SavedFirst()) is { } first)
        {
            UseFirst(first);
        }

        Reconcile();
    }

    private ProjectKey? SavedFirst() =>
        _connections.WithoutToken is { } saved && AdoOrganization.TryParse(saved.OrganizationUrl, out var organization, out _)
            ? new ProjectKey(organization.BaseUri.AbsoluteUri, saved.ProjectId)
            : null;

    /// <summary>Reads again what the notifier says (Windows' own setting), for the Notifications page when it is shown.</summary>
    public void RefreshStatus()
    {
        _notifier.RefreshStatus();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes the registration with the operating system (Settings' "Remove the registration", <c>--unregister</c> does
    /// the same without a window): turns "Notify me" off, then clears the app's notifications and deletes its keys and
    /// icon, so nothing shows until notifications are turned on again (which registers anew). Returns what was removed.
    /// </summary>
    public IReadOnlyList<string> RemoveRegistration()
    {
        var current = _settings.Current.NotificationOptions;
        if (current.Enabled)
        {
            _ = _settings.Update(s => s with { Notifications = current with { Enabled = false } });
        }

        var removed = _registrar.Unregister();
        StatusChanged?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    /// <summary>
    /// What a click on a toast does, once the window is in front: opens its item beside the page, or for a summary its
    /// kind's page. False when it opens nothing: the test notification, or an item that cannot be opened now (no
    /// connection, an id the kind cannot read: <see cref="INavigator.OpenBeside"/> then says why in the footer).
    /// </summary>
    public bool Open(NotificationActivation activation)
    {
        ArgumentNullException.ThrowIfNull(activation);
        if (activation.Kind is not { } kind)
        {
            return false;
        }

        if (activation.Item is { } item)
        {
            return _navigator.OpenBeside(item) is not null;
        }

        if (_feeds.FirstOrDefault(f => f.Kind == kind) is { } feed)
        {
            _navigator.ShowSummary(feed);
            return true;
        }

        return false;
    }

    /// <summary>Completes once every check started so far is evaluated and handed to the notifier (tests, screenshots).</summary>
    public Task WhenIdleAsync() => _chain;

    /// <summary>
    /// Sends an invented sample through the notifier, in the text the setting chooses, so the user sees what a
    /// notification says. Returns the notifier's status, which says whether anything showed outside the app.
    /// </summary>
    public NotifierStatus SendTest()
    {
        // The test shows the way a real one would, so it needs the registration too: asking for a test is asking to be
        // registered, also while "Notify me" is still off.
        if (_registrar.Register() == RegistrationOutcome.OtherInstance)
        {
            return new NotifierStatus(false, OtherInstanceText);
        }

        var idsOnly = _settings.Current.NotificationOptions.Text == NotificationTextMode.IdsOnly;
        _notifier.Show(new NotificationToast(
            NotificationKind.ReviewRequested,
            "test",
            "Test notification",
            idsOnly ? "!1234 · sample-repository" : "!1234 An invented pull request · sample-repository",
            null,
            null,
            _connections.Primary?.CacheKey ?? string.Empty,
            1,
            _time.GetUtcNow() + Expiry)
        { IsTest = true });
        _notifier.RefreshStatus();
        StatusChanged?.Invoke(this, EventArgs.Empty);
        return _notifier.Status;
    }

    /// <summary>
    /// Opens what a notification is about, as a click does (<see cref="Open(NotificationActivation)"/> is what a toast's
    /// click calls, from its arguments): its item beside the page, or for a summary its page. False when it opens nothing:
    /// a test, a notification found on another connection than the current one, or an item no slice can open.
    /// </summary>
    public bool Open(NotificationToast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        if (toast.IsTest || _connections.Primary is not { } current || current.CacheKey != toast.Connection)
        {
            return false;
        }

        if (toast.Item is { } item)
        {
            return _navigator.OpenBeside(item with { Project = toast.Project ?? item.Project }) is not null;
        }

        if (toast.PageKey is { } page)
        {
            if (_feeds.FirstOrDefault(f => f.Kind == toast.Kind && f.SummaryPage == page) is { } summary)
            {
                _navigator.ShowSummary(summary);
            }
            else
            {
                _navigator.NavigateTo(page);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// The events of one check as they are shown: as they are up to <see cref="MaxSeparate"/>, else one summary that
    /// opens <paramref name="summaryPage"/>, timed as the newest event.
    /// </summary>
    public static IReadOnlyList<NotificationEvent> Coalesce(IReadOnlyList<NotificationEvent> events, string summaryPage)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count <= MaxSeparate)
        {
            return events;
        }

        var kind = events[0].Kind;
        var count = events.Sum(e => e.Count);
        var text = new NotificationText(NotificationKinds.Summary(kind, count), "Open DevOpsDeck to see them.");
        return
        [
            new NotificationEvent(kind, $"{NotificationKinds.Name(kind)}:summary", null, text, text, events.Max(e => e.At))
            {
                PageKey = summaryPage,
                Count = count,
            },
        ];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _connections.Changed -= OnConnectionChanged;
        _connections.ProjectsChanged -= OnProjectsChanged;
        foreach (var subscription in _subscriptions.Values)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        var enabled = settings.NotificationOptions.Enabled;
        if (enabled && !_enabled)
        {
            // Turned on: registered now, the first time it is needed; then Windows knows the app, so its setting reads anew.
            _ = _registrar.Register();
            _notifier.RefreshStatus();
        }
        else if (!enabled && _enabled)
        {
            // Turned off: what was shown goes from the notification centre, so no old toast opens anything later. The
            // registration stays (Remove the registration takes it away).
            _notifier.Clear();
        }

        _enabled = enabled;
        if (_connections.Primary is { } first && settings.Connection?.ProjectId != first.ProjectId)
        {
            // The settings have the next first project (or none) and the connection has not followed yet: they say nothing of
            // what this one refuses. OnConnectionChanged works it out for the project that comes.
            return;
        }

        var on = KindsOn(settings, _connections.Primary);
        foreach (var kind in _on.Where(k => !on.Contains(k)))
        {
            // Turned off, or refused by Azure DevOps: what it remembered goes, so when it is back it sets a new baseline
            // instead of telling about everything that happened meanwhile.
            ForgetOff(kind, settings);
        }

        _on = on;
        Reconcile();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        var key = _connections.Primary?.CacheKey;
        if (_shownFor is not null && !string.Equals(_shownFor, key, StringComparison.Ordinal))
        {
            // Another organisation, or none: a toast carries only an item's id, which means nothing there, so the ones
            // shown for the old one go.
            _notifier.Clear();
        }

        _shownFor = key;

        // Another first project may refuse something else. Nothing is forgotten: what is remembered is of the one before, or
        // went when this one refused it.
        _on = KindsOn(_settings.Current, _connections.Primary);
        if (_connections.Primary is { } first)
        {
            UseFirst(first.Key);
        }

        Reconcile();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // A project was added: its first check of each kind is silent. Or removed: its feeds stop.
    private void OnProjectsChanged(object? sender, ActiveConnection? removed)
    {
        Reconcile();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // The kinds to check in a project (without a connection: the saved one): on, and not found in a part of Azure DevOps
    // that is refused there.
    private HashSet<NotificationKind> KindsOn(AppSettings settings, ActiveConnection? project)
    {
        var access = project is null ? AccessSettings.Of(settings) : AccessSettings.Of(settings, project.Key);
        return [.. NotificationKinds.All.Where(settings.NotificationOptions.IsOn)
            .Where(k => _feeds.FirstOrDefault(f => f.Kind == k)?.Area is not { } area || !access.IsRefused(area))];
    }

    /// <summary>
    /// Whether the projects beside the first are checked too. Off in the app until a summary toast opens its own project's
    /// page and a toast names its project. What it costs is in docs/agents/projects.md, "The load of several projects".
    /// </summary>
    public bool ChecksOtherProjects { get; init; }

    private IEnumerable<ActiveConnection> Checked => ChecksOtherProjects ? _connections.Projects : _connections.Projects.Take(1);

    // Holds a feed for each kind that is on in each project checked; drops the others (a connection change drops them all: the new
    // connection gets new feeds).
    private void Reconcile()
    {
        if (_disposed)
        {
            return;
        }

        var projects = Checked.Select(p => (Connection: p, Kinds: p.IsFirst ? _on : KindsOn(_settings.Current, p))).ToList();
        foreach (var (key, subscription) in _subscriptions.ToList())
        {
            var (now, kinds) = projects.FirstOrDefault(p => ReferenceEquals(p.Connection, subscription.Connection));
            if (kinds?.Contains(key.Kind) == true)
            {
                continue;
            }

            subscription.Dispose();
            _subscriptions.Remove(key);
            if (now is { IsFirst: false })
            {
                // Refused there now: as for the first project, what it remembered goes.
                Forget(key.Kind, now.NotificationsKey);
            }
        }

        foreach (var (connection, kinds) in projects)
        {
            foreach (var feed in _feeds.Where(f => kinds.Contains(f.Kind) && !_subscriptions.ContainsKey((f.Kind, connection.Key))))
            {
                var subscription = new Subscription(feed, connection, feed.Subscribe(connection, _sync, _settings));
                subscription.Feed.Checked += (_, check) => Queue(subscription, check);
                _subscriptions[(feed.Kind, connection.Key)] = subscription;
            }
        }
    }

    // A kind not checked in the first project any more. Refused there only, the other projects keep what they remember.
    private void ForgetOff(NotificationKind kind, AppSettings settings) =>
        Forget(kind, settings.NotificationOptions.IsOn(kind) && _connections.Projects is [var first, _, ..] ? first.NotificationsKey : null);

    private void Forget(NotificationKind kind, string? project)
    {
        var before = _chain;
        _chain = ForgetAsync(before, kind, project);
    }

    private async Task ForgetAsync(Task before, NotificationKind kind, string? project)
    {
        await before;
        try
        {
            await _memory.ForgetNotificationKindAsync(NotificationKinds.Name(kind), project);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning("notifications", $"Could not forget {NotificationKinds.Name(kind)}: {ex.GetType().Name}");
        }
    }

    // Whose memory is under the organisation alone. Before a project's first check, which waits for this in the chain; the
    // check asks again itself, for a change this did not see.
    private void UseFirst(ProjectKey first)
    {
        if (_on.Count > 0 || _connections.Projects.Count > 1)
        {
            _chain = UseFirstAsync(_chain, first);
        }
    }

    private async Task UseFirstAsync(Task before, ProjectKey first)
    {
        await before;
        try
        {
            await _memory.UseFirstProjectAsync(first, _time.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning("notifications", $"Could not change the project of what was notified: {ex.GetType().Name}");
        }
    }

    private void Queue(Subscription subscription, NotificationCheck check)
    {
        var before = _chain;
        _chain = EvaluateAsync(before, subscription, check);
    }

    // One check at a time, in order, so two values of one list never race on the memory.
    private async Task EvaluateAsync(Task before, Subscription subscription, NotificationCheck check)
    {
        await before;
        var kind = subscription.Kind;
        var name = NotificationKinds.Name(kind);
        try
        {
            if (!IsCurrent(subscription))
            {
                return;
            }

            var of = subscription.Connection;
            var memory = of.NotificationsKey;
            var now = _time.GetUtcNow();
            if (of.IsFirst)
            {
                await _memory.UseFirstProjectAsync(of.Key, now);
            }

            var state = await _memory.GetNotificationsAsync(memory, name);
            var result = check.Evaluate(new NotificationContext(of.UserId, now, state.Seen.Contains));
            if (!IsCurrent(subscription))
            {
                // Turned off or disconnected meanwhile: record nothing, so no baseline is left behind.
                return;
            }

            await _memory.RecordNotificationsAsync(memory, name, result.Present, now);
            if (!state.HasBaseline)
            {
                _log.Info("notifications", $"Baseline set for {name}: {result.Present.Count} present, nothing notified.");
                return;
            }

            if (result.Events.Count == 0 || !IsCurrent(subscription))
            {
                return;
            }

            if (_registrar.Outcome == RegistrationOutcome.OtherInstance && _registrar.Register() == RegistrationOutcome.OtherInstance)
            {
                // Another instance receives the clicks: a toast shown here could open nothing here. Recorded as seen.
                if (!_toldNotShown)
                {
                    _toldNotShown = true;
                    _log.Info("notifications", "Not shown here: another DevOpsDeck instance shows the notifications.");
                }

                return;
            }

            if (PausedUntil is not null)
            {
                // Paused from the tray: recorded above as seen, so nothing of it is notified when the pause ends.
                if (!_toldPaused)
                {
                    _toldPaused = true;
                    _log.Info("notifications", "Paused: what was found is noted without a notification until the pause ends.");
                }

                return;
            }

            var idsOnly = _settings.Current.NotificationOptions.Text == NotificationTextMode.IdsOnly;
            foreach (var shown in Coalesce(result.Events, subscription.SummaryPage))
            {
                var text = idsOnly ? shown.IdsOnly : shown.WithTitles;
                _notifier.Show(new NotificationToast(kind, shown.Key, text.Title, text.Body, shown.Item is { } item ? item with { Project = of.ItemProject } : null, shown.PageKey, of.CacheKey, shown.Count, now + Expiry)
                {
                    Project = of.ProjectId,
                    OtherProject = of.ItemProject,
                });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed check notifies nothing and leaves the memory as it was; the next fresh value tries again.
            _log.Warning("notifications", $"Checking {name} failed: {ex.GetType().Name}");
        }
    }

    private bool IsCurrent(Subscription subscription) =>
        !_disposed
        && _subscriptions.TryGetValue((subscription.Kind, subscription.Connection.Key), out var current)
        && ReferenceEquals(current, subscription)
        && ReferenceEquals(_connections.Now(subscription.Connection), subscription.Connection);

    private sealed class Subscription(NotificationFeed definition, ActiveConnection connection, INotificationFeed feed) : IDisposable
    {
        public NotificationKind Kind => definition.Kind;

        public string SummaryPage => definition.SummaryPage;

        public ActiveConnection Connection { get; } = connection;

        public INotificationFeed Feed { get; } = feed;

        public void Dispose() => Feed.Dispose();
    }
}
