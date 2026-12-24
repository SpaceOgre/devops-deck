using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>
/// Keeps what the signed-in person may not see in each project worked with (<see cref="AccessSettings"/>, in the settings, whose change the shell, home
/// and Settings follow). It learns a refusal from the lists' own reads (<see cref="SyncEngine.ReadEnded"/>, judged by
/// <see cref="AccessRefusals"/>), and asks again only for what is refused (<see cref="AccessProbe"/>): once after the first
/// frame, when the token or connection changes, and on "Check again". With nothing refused it sends nothing.
/// Use it on the UI thread.
/// </summary>
public sealed partial class AccessKeeper : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly ConnectionService _connection;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Dictionary<ProjectKey, AccessRefusals> _refusals = [];
    private readonly HashSet<(ProjectKey Project, AccessArea Area)> _waiting = [];
    private readonly HashSet<(ProjectKey Project, AccessArea Area)> _asking = [];

    public AccessKeeper(SettingsStore settings, ConnectionService connection, SyncEngine sync, TimeProvider time, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(sync);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        sync.ReadEnded += OnReadEnded;
        sync.IsRefused = (project, area) => AccessSettings.Of(_settings.Current, project).IsRefused(area);
        connection.Changed += OnConnectionChanged;
        connection.ProjectsChanged += OnProjectsChanged;
    }

    /// <summary>
    /// Whether something is being answered, sent or planned that leaving a page out could take away: a refusal found
    /// meanwhile waits for the first read that ends after it. Set by the window.
    /// </summary>
    public Func<bool> IsHeld { get; set; } = () => false;

    /// <summary>What is known for the first project.</summary>
    public AccessSettings Current => AccessSettings.Of(_settings.Current);

    /// <summary>What is known for <paramref name="project"/>.</summary>
    public AccessSettings Of(ActiveConnection project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return AccessSettings.Of(_settings.Current, project.Key);
    }

    /// <summary>"Check again" is under way.</summary>
    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    /// <summary>Why the last check could not tell (no answer from Azure DevOps), or null.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The check under way, or the last one (tests and screenshots wait for it).</summary>
    public Task Checked { get; private set; } = Task.CompletedTask;

    /// <summary>Asks Azure DevOps again for everything refused, one request each; nothing refused: no request.</summary>
    public Task CheckAsync()
    {
        if (IsChecking)
        {
            return Checked;
        }

        (ActiveConnection Project, AccessArea Area)[] refused = [.. _connection.Projects.SelectMany(p => Of(p).Areas.Select(area => (p, area)))];
        return Checked = refused.Length > 0 ? CheckAsync(refused) : Task.CompletedTask;
    }

    private async Task CheckAsync(IReadOnlyList<(ActiveConnection Project, AccessArea Area)> asked)
    {
        IsChecking = true;
        Problem = null;
        var first = _connection.Primary;
        try
        {
            var answers = await Task.WhenAll(asked.Select(async a => (a.Project, a.Area, Failure: await AskAsync(a.Project, a.Area))));
            if (!ReferenceEquals(first, _connection.Primary))
            {
                return;
            }

            Problem = answers.FirstOrDefault(a => a.Failure is not null && !IsStillRefused(a.Area, a.Failure)).Failure?.Message;
            foreach (var of in answers.GroupBy(a => a.Project).Where(g => _connection.Projects.Contains(g.Key)))
            {
                AccessArea[] open = [.. of.Where(a => a.Failure is null).Select(a => a.Area)];
                AccessArea[] refused = [.. of.Where(a => IsStillRefused(a.Area, a.Failure)).Select(a => a.Area)];
                if (open.Length + refused.Length > 0)
                {
                    Keep(of.Key.Key, known => known.WithOpen(open).WithRefused(refused, _time.GetUtcNow()));
                }

                foreach (var area in open)
                {
                    RefusalsOf(of.Key.Key).Forget(area);
                    _log.Info("access", $"Shown again: {area}.");
                }
            }
        }
        finally
        {
            IsChecking = false;
            if (_connection.Primary is { } now && !ReferenceEquals(first, now))
            {
                // The connection changed while asking: the answers were another's.
                _ = CheckAsync();
            }
        }
    }

    /// <summary>Shows a page or block (<see cref="AccessSettings.PageKey"/>, <see cref="AccessSettings.BlockKey"/>) although it is refused, or no longer.</summary>
    public void ShowAnyway(string place, bool shown) => KeepFirst(known => known.WithShownAnyway(place, shown));

    /// <summary>Hides home's line for <paramref name="project"/> until <paramref name="areas"/>, which it names, change.</summary>
    public void CloseLine(ProjectKey project, IEnumerable<AccessArea> areas) => Keep(project, known => known.WithLineClosedFor(areas));

    /// <summary>The time a check answered, as the pages show it: <c>12:41</c>, with the day when it was not today.</summary>
    public string TimeOf(DateTimeOffset at)
    {
        var (then, now) = (TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone), TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone));
        return then.ToString(then.Date == now.Date ? "HH:mm" : "d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void OnReadEnded(object? sender, SyncReadEnd end)
    {
        // Only the project it is of: a refusal in one must not take another's pages and blocks away.
        if (_connection.Projects.FirstOrDefault(p => p.CacheKey == end.Connection && p.Key.Owns(end.Source)) is not { } connection)
        {
            return;
        }

        var (project, refusals) = (connection.Key, RefusalsOf(connection.Key));
        if (end.Succeeded && !end.ReadsPartOfArea)
        {
            _waiting.Remove((project, end.Area));
            if (Of(connection).IsRefused(end.Area))
            {
                // Shown anyway, and it can be read now.
                Keep(project, known => known.WithOpen([end.Area]));
                refusals.Forget(end.Area);
                _log.Info("access", $"Shown again: {end.Area}.");
            }
        }

        if (end.Area.IsScopeMissing(end.Failure) && !Of(connection).IsRefused(end.Area))
        {
            _ = AskTokenAsync(connection, end.Area);
        }

        if (refusals.Ended(end.Source, end.Area, end.Failure) && !Of(connection).IsRefused(end.Area))
        {
            if (_connection.State == ConnectionState.Failed)
            {
                // A check that failed as a whole (a token that expired) has its own message for the whole connection.
                refusals.Forget(end.Area);
            }
            else if (end.ReadsPartOfArea)
            {
                _ = AskWholeAsync(connection, end.Area);
            }
            else
            {
                _waiting.Add((project, end.Area));
            }
        }

        LeaveOutWaiting();
    }

    // An area left out for its scope is answered 401 again while the token has none, which is no news.
    private static bool IsStillRefused(AccessArea area, AdoApiException? failure) => area.IsRefusedBy(failure) || area.IsScopeMissing(failure);

    // A 401 is a token without the area's scope, or one that is not accepted at all. Who the token belongs to needs no
    // scope: answered, only the scope is missing.
    private async Task AskTokenAsync(ActiveConnection connection, AccessArea area)
    {
        if (!_asking.Add((connection.Key, area)))
        {
            return;
        }

        try
        {
            _ = await connection.Core.GetConnectionDataAsync();
            if (_connection.Projects.Contains(connection))
            {
                _waiting.Add((connection.Key, area));
                LeaveOutWaiting();
            }
        }
        catch (AdoApiException)
        {
            // The token is not accepted, or there was no answer: the list keeps its own error.
        }
        finally
        {
            _asking.Remove((connection.Key, area));
        }
    }

    // One of the chosen pipelines may be closed, or all of them: the area is refused only when it is without a choice too.
    private async Task AskWholeAsync(ActiveConnection connection, AccessArea area)
    {
        if (!_asking.Add((connection.Key, area)))
        {
            return;
        }

        try
        {
            var failure = await AskAsync(connection, area);
            if (!_connection.Projects.Contains(connection))
            {
                return;
            }

            if (area.IsRefusedBy(failure))
            {
                _waiting.Add((connection.Key, area));
                LeaveOutWaiting();
            }
            else if (failure is not null)
            {
                // No answer: two new refusals ask again, not every one.
                RefusalsOf(connection.Key).Forget(area);
            }
        }
        finally
        {
            _asking.Remove((connection.Key, area));
        }
    }

    private void LeaveOutWaiting()
    {
        if (_waiting.Count == 0 || IsHeld())
        {
            return;
        }

        (ProjectKey Project, AccessArea Area)[] waiting = [.. _waiting];
        try
        {
            foreach (var of in waiting.GroupBy(w => w.Project))
            {
                AccessArea[] areas = [.. of.Select(w => w.Area)];
                Keep(of.Key, known => known.WithRefused(areas, _time.GetUtcNow()));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The settings could not be saved: they wait for the next read that ends.
            _log.Error("access", $"What is refused could not be saved: {ex.GetType().Name}");
            return;
        }

        _waiting.ExceptWith(waiting);
        foreach (var (_, area) in waiting)
        {
            _log.Info("access", $"Left out, Azure DevOps refused it: {area}.");
        }
    }

    private async Task<AdoApiException?> AskAsync(ActiveConnection connection, AccessArea area)
    {
        try
        {
            await AccessProbe.ReadAsync(connection, area, _time);
            return null;
        }
        catch (AdoApiException ex)
        {
            return ex;
        }
    }

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        _refusals.Clear();
        _waiting.Clear();
        Problem = null;
        if (_settings.Current is { Connection: null } and ({ Access: not null } or { MoreAccess: not null }))
        {
            // Disconnected: nothing of the connection stays.
            _ = _settings.Update(s => s with { Access = null, MoreAccess = null });
        }

        _ = CheckAsync();
    }

    // What a removed project's lists said must not leave a block of it out when it is added again.
    private void OnProjectsChanged(object? sender, ActiveConnection? removed)
    {
        if (removed is not null)
        {
            _refusals.Remove(removed.Key);
            _waiting.RemoveWhere(w => w.Project == removed.Key);
        }
    }

    private AccessRefusals RefusalsOf(ProjectKey project) =>
        _refusals.TryGetValue(project, out var refusals) ? refusals : _refusals[project] = new AccessRefusals();

    private void KeepFirst(Func<AccessSettings, AccessSettings> change) => _ = _settings.Update(s => AccessSettings.Keep(s, change(AccessSettings.Of(s))));

    private void Keep(ProjectKey project, Func<AccessSettings, AccessSettings> change) =>
        _ = _settings.Update(s => AccessSettings.Keep(s, change(AccessSettings.Of(s, project))));
}
