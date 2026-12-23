using System.Collections.Concurrent;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Backlog view's data per connection: one sync source (visible 60 s, background 5 min, key
/// <c>work/backlog/{projectId}/{teamId}</c>), apart from the Sprints view's team list, leased only while the Backlog view
/// is shown, so it is read and polled only then. A cached value gives Move to sprint the team's backlog settings until they
/// are read (<see cref="TeamBacklog.Remember"/>). A portfolio level is a list of its own (its id in the key), read only
/// while that level is shown.
/// </summary>
public sealed partial class BacklogLists : ConnectionList<BacklogList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<BacklogLists> _shared = new();
    private static readonly ConcurrentDictionary<string, ConnectionShared<BacklogLists>> _levels = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<CancellationToken, Task<BacklogList>> _load;
    private readonly TeamReads _team;

    private BacklogLists(ActiveConnection connection, SyncEngine sync, string? levelId)
        : base(connection, sync, new SyncSourceOptions(LoadBacklog.SourceKey(connection, levelId), VisibleInterval, BackgroundInterval) { Area = AccessArea.WorkItems }, BacklogJsonContext.Default.BacklogList)
    {
        var states = WorkItemStatesCache.For(connection, sync.Store, sync.Time);
        _team = TeamReads.For(connection, sync.Time);
        _load = Marks.Wrap(async ct =>
        {
            var began = Time.GetUtcNow();
            var list = levelId is null
                ? await LoadBacklog.RunAsync(connection, states, Time, ct, team: _team)
                : await LoadBacklog.RunLevelAsync(connection, states, levelId, WithFinished, _team, ct);
            _began = began;
            return list;
        });
    }

    protected override Task<BacklogList> LoadAsync(CancellationToken cancellationToken) =>
        _load(cancellationToken);

    protected override void OutdateKept() => _team.Outdate();

    /// <summary>Raised after <see cref="Value"/> changed (a refresh applied): the moment to keep a selection.</summary>
    public event EventHandler? Changed;

    /// <summary>Which read the applied value came from (a moved item's overlay waits for a read started after the move).</summary>
    public Shared.Sync.ReadMarks Marks { get; } = new();

    // When the read that completed last began.
    private DateTimeOffset _began;

    /// <summary>
    /// Whether <see cref="Value"/> is what Azure DevOps said within the last poll (<see cref="VisibleInterval"/>), by when its
    /// read began; never so for a cached one. What a move is checked against must be.
    /// </summary>
    public bool IsFresh => Marks.Applied > 0 && Time.GetUtcNow() - _began <= VisibleInterval;

    /// <summary>Whether a portfolio level's completed and removed items are read too, from the next read on.</summary>
    public bool WithFinished { get; set; }

    /// <summary>The last list read, or null before the first.</summary>
    public BacklogList? Value { get; private set; }

    /// <summary>When <see cref="Value"/> was applied (for the rows' ages).</summary>
    public DateTimeOffset AppliedAt { get; private set; }

    /// <summary>The requirement level's lists of <paramref name="connection"/> while the Backlog view shows them, else null; takes no lease.</summary>
    public static BacklogLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>Refreshes the list of every level of <paramref name="connection"/> that is shown now, after a write elsewhere.</summary>
    public static void RefreshShown(ActiveConnection connection)
    {
        foreach (var shared in _levels.Values.Prepend(_shared))
        {
            shared.Peek(connection)?.RefreshNow();
        }
    }

    /// <summary>A lease: the first starts the source (on the UI thread), the last one disposed stops it; of the requirement level, or of portfolio level <paramref name="levelId"/>.</summary>
    public static ConnectionShared<BacklogLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync, string? levelId = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        var shared = levelId is null ? _shared : _levels.GetOrAdd(levelId, _ => new ConnectionShared<BacklogLists>());
        return shared.Acquire(connection, () => new BacklogLists(connection, sync, levelId));
    }

    protected override void Apply(BacklogList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Level is null && TeamBacklog.Known(Connection) is null)
        {
            // The cached list's, until the settings are read (which remembers them itself).
            TeamBacklog.Remember(Connection, value.Backlog);
        }

        Marks.OnApplied();
        Value = value;
        AppliedAt = Time.GetUtcNow();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
