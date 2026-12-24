using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>
/// Keeps what the signed-in person may not see (<see cref="AccessSettings"/>, in the settings, whose change the shell, home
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
    private readonly AccessRefusals _refusals = new();
    private readonly HashSet<AccessArea> _waiting = [];
    private readonly HashSet<AccessArea> _asking = [];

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
    }

    /// <summary>
    /// Whether something is being answered, sent or planned that leaving a page out could take away: a refusal found
    /// meanwhile waits for the first read that ends after it. Set by the window.
    /// </summary>
    public Func<bool> IsHeld { get; set; } = () => false;

    /// <summary>What is known for the current connection.</summary>
    public AccessSettings Current => AccessSettings.Of(_settings.Current);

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

        return Checked = _connection.Primary is { } connection && Current.Areas is { Count: > 0 } areas
            ? CheckAsync(connection, areas)
            : Task.CompletedTask;
    }

    private async Task CheckAsync(ActiveConnection connection, IReadOnlyList<AccessArea> areas)
    {
        IsChecking = true;
        Problem = null;
        try
        {
            var answers = await Task.WhenAll(areas.Select(async area => (Area: area, Failure: await AskAsync(connection, area))));
            if (!ReferenceEquals(connection, _connection.Primary))
            {
                return;
            }

            AccessArea[] open = [.. answers.Where(a => a.Failure is null).Select(a => a.Area)];
            AccessArea[] refused = [.. answers.Where(a => a.Area.IsRefusedBy(a.Failure)).Select(a => a.Area)];
            Problem = answers.FirstOrDefault(a => a.Failure is not null && !a.Area.IsRefusedBy(a.Failure)).Failure?.Message;
            if (open.Length + refused.Length > 0)
            {
                Keep(known => known.WithOpen(open).WithRefused(refused, _time.GetUtcNow()));
            }

            foreach (var area in open)
            {
                _refusals.Forget(area);
                _log.Info("access", $"Shown again: {area}.");
            }
        }
        finally
        {
            IsChecking = false;
            if (_connection.Primary is { } now && !ReferenceEquals(connection, now))
            {
                // The connection changed while asking: the answers were another's.
                _ = CheckAsync();
            }
        }
    }

    /// <summary>Shows a page or block (<see cref="AccessSettings.PageKey"/>, <see cref="AccessSettings.BlockKey"/>) although it is refused, or no longer.</summary>
    public void ShowAnyway(string place, bool shown) => Keep(known => known.WithShownAnyway(place, shown));

    /// <summary>Hides home's line until <paramref name="areas"/>, which it names, change.</summary>
    public void CloseLine(IEnumerable<AccessArea> areas) => Keep(known => known.WithLineClosedFor(areas));

    /// <summary>The time a check answered, as the pages show it: <c>12:41</c>, with the day when it was not today.</summary>
    public string TimeOf(DateTimeOffset at)
    {
        var (then, now) = (TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone), TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone));
        return then.ToString(then.Date == now.Date ? "HH:mm" : "d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void OnReadEnded(object? sender, SyncReadEnd end)
    {
        // Only the project whose pages these are: a refusal in another one must not take them away.
        if (_connection.Primary is not { } connection || connection.CacheKey != end.Connection || !connection.Key.Owns(end.Source))
        {
            return;
        }

        if (end.Succeeded && !end.ReadsPartOfArea)
        {
            _waiting.Remove(end.Area);
            if (Current.IsRefused(end.Area))
            {
                // Shown anyway, and it can be read now.
                Keep(known => known.WithOpen([end.Area]));
                _refusals.Forget(end.Area);
                _log.Info("access", $"Shown again: {end.Area}.");
            }
        }

        if (_refusals.Ended(end.Source, end.Area, end.Failure) && !Current.IsRefused(end.Area))
        {
            if (_connection.State == ConnectionState.Failed)
            {
                // A check that failed as a whole (a token that expired) has its own message for the whole connection.
                _refusals.Forget(end.Area);
            }
            else if (end.ReadsPartOfArea)
            {
                _ = AskWholeAsync(connection, end.Area);
            }
            else
            {
                _waiting.Add(end.Area);
            }
        }

        LeaveOutWaiting();
    }

    // One of the chosen pipelines may be closed, or all of them: the area is refused only when it is without a choice too.
    private async Task AskWholeAsync(ActiveConnection connection, AccessArea area)
    {
        if (!_asking.Add(area))
        {
            return;
        }

        try
        {
            var failure = await AskAsync(connection, area);
            if (!ReferenceEquals(connection, _connection.Primary))
            {
                return;
            }

            if (area.IsRefusedBy(failure))
            {
                _waiting.Add(area);
                LeaveOutWaiting();
            }
            else if (failure is not null)
            {
                // No answer: two new refusals ask again, not every one.
                _refusals.Forget(area);
            }
        }
        finally
        {
            _asking.Remove(area);
        }
    }

    private void LeaveOutWaiting()
    {
        if (_waiting.Count == 0 || IsHeld())
        {
            return;
        }

        AccessArea[] areas = [.. _waiting];
        try
        {
            Keep(known => known.WithRefused(areas, _time.GetUtcNow()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The settings could not be saved: they wait for the next read that ends.
            _log.Error("access", $"What is refused could not be saved: {ex.GetType().Name}");
            return;
        }

        _waiting.ExceptWith(areas);
        foreach (var area in areas)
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
        if (_settings.Current is { Connection: null, Access: not null })
        {
            // Disconnected: nothing of the connection stays.
            _ = _settings.Update(s => s with { Access = null });
        }

        _ = CheckAsync();
    }

    private void Keep(Func<AccessSettings, AccessSettings> change) => _ = _settings.Update(s => s.Connection is null ? s : s with { Access = change(AccessSettings.Of(s)) });
}
