using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// Creates sync sources that share the app's snapshot store, clock and window visibility, and keeps track of the
/// running ones so a connection's sources can be stopped before its snapshots are deleted.
/// </summary>
public sealed class SyncEngine(ISnapshotStore store, TimeProvider time, AppVisibility visibility)
{
    private readonly Lock _gate = new();
    private readonly List<ISyncSourceControl> _sources = [];
    private List<ISyncSourceControl>? _asking;

    public ISnapshotStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    public TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    public AppVisibility Visibility { get; } = visibility ?? throw new ArgumentNullException(nameof(visibility));

    /// <summary>Where the sources created from now on log a failed refresh (by key and kind, never a payload).</summary>
    public IAppLog Log { get; set; } = NullAppLog.Instance;

    /// <summary>
    /// Whether an area is known to be refused in a project, for a list that reads a part of another area besides its own and
    /// can do without it. Set by what keeps that.
    /// </summary>
    public Func<ProjectKey, AccessArea, bool> IsRefused { get; set; } = (_, _) => false;

    /// <summary>
    /// Raised after every read of a source with an <see cref="SyncSourceOptions.Area"/>, the reads of a hidden window
    /// included, once all of its own work is done: the handler may stop the source. On the thread the source runs on.
    /// </summary>
    public event EventHandler<SyncReadEnd>? ReadEnded;

    /// <summary>
    /// A source for <paramref name="options"/>.Key under <paramref name="connection"/> that loads with
    /// <paramref name="fetch"/>. Pass <paramref name="rateLimit"/> (<c>() =&gt; http.LastRateLimit</c>) so it
    /// slows down when Azure DevOps asks. Call <see cref="SyncSource{T}.Start"/> on the UI thread.
    /// An optional <paramref name="fetchWhileHidden"/> supplies notification observations without changing the page snapshot.
    /// Without a <paramref name="type"/> the value stays in memory: it is never read from or written to the snapshot store.
    /// <paramref name="pace"/> is the project's, for a list that may be shown beside another project's.
    /// </summary>
    public SyncSource<T> Create<T>(
        SyncSourceOptions options,
        string connection,
        JsonTypeInfo<T>? type,
        Func<CancellationToken, Task<T>> fetch,
        Func<AdoRateLimitStatus?>? rateLimit = null,
        Func<CancellationToken, Task<T>>? fetchWhileHidden = null,
        ProjectPace? pace = null)
        where T : class
    {
        var source = new SyncSource<T>(options, connection, type, fetch, Store, Time, Visibility, rateLimit, Forget, Log, Asked, fetchWhileHidden, end => ReadEnded?.Invoke(this, end), pace);
        lock (_gate)
        {
            _sources.Add(source);
        }

        return source;
    }

    /// <summary>
    /// Stops every source of <paramref name="connection"/> and waits until none can still write a snapshot, so a
    /// delete that follows is final. A stopped source shows its last value and never refreshes again.
    /// </summary>
    public Task StopConnectionAsync(string connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return StopAsync(s => s.Connection == connection);
    }

    /// <summary><see cref="StopConnectionAsync"/> for one project: the organisation's other projects go on.</summary>
    public Task StopProjectAsync(ProjectKey project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return StopAsync(s => s.Connection == project.Organisation && project.Owns(s.Key));
    }

    private Task StopAsync(Func<ISyncSourceControl, bool> which)
    {
        ISyncSourceControl[] stopping;
        lock (_gate)
        {
            stopping = [.. _sources.Where(which)];
        }

        return Task.WhenAll(stopping.Select(s => s.StopAsync()));
    }

    /// <summary>
    /// For tests: completes once every running source waits with nothing asked of it (a refresh asked for has run, and its
    /// value is applied), going round again while any is still busy. No clock is involved, so a fake one needs no advance.
    /// </summary>
    internal async Task WhenSettledAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            ISyncSourceControl[] busy;
            lock (_gate)
            {
                busy = [.. _sources.Where(s => !s.IsSettled)];
            }

            if (busy.Length == 0)
            {
                return;
            }

            await Task.WhenAll(busy.Select(s => s.NextParkAsync())).WaitAsync(cancellationToken);
        }
    }

    /// <summary>For tests: the sources not yet stopped or disposed.</summary>
    internal int RunningCount
    {
        get
        {
            lock (_gate)
            {
                return _sources.Count;
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="ask"/> (a page's refresh, on the UI thread) and completes once every source it asked to refresh
    /// (<see cref="SyncSource{T}.RefreshNow"/>) has ended a refresh started after the ask, its value applied (or failed, or
    /// the source stopped): F5's pane refresh waits for it, so the pane comes after the lists that reload its row. Sources
    /// it did not ask are not waited for.
    /// </summary>
    public Task RefreshedAsync(Action ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var asked = new List<ISyncSourceControl>();
        lock (_gate)
        {
            _asking = asked;
        }

        try
        {
            ask();
        }
        finally
        {
            lock (_gate)
            {
                _asking = null;
            }
        }

        return Task.WhenAll(asked.Distinct().Select(s => s.RefreshNowAsync()));
    }

    private void Asked(ISyncSourceControl source)
    {
        lock (_gate)
        {
            _asking?.Add(source);
        }
    }

    private void Forget(ISyncSourceControl source)
    {
        lock (_gate)
        {
            _sources.Remove(source);
        }
    }
}

/// <summary>What <see cref="SyncEngine"/> needs of a source, whatever its value type.</summary>
internal interface ISyncSourceControl
{
    string Connection { get; }

    /// <summary>Its key in the snapshot store, which says whose project it is (<see cref="ProjectKey.Owns"/>).</summary>
    string Key { get; }

    /// <summary>For tests: whether the source waits with nothing asked of it.</summary>
    bool IsSettled { get; }

    /// <summary>For tests: completes once the source has gone round and waits again.</summary>
    Task NextParkAsync();

    /// <summary>Refreshes and completes once a refresh started after the call has ended (true when it fetched a value).</summary>
    Task<bool> RefreshNowAsync();

    Task StopAsync();
}
