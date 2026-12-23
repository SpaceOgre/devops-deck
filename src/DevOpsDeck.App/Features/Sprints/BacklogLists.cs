using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Backlog view's data per connection: one sync source (visible 60 s, background 5 min, key
/// <c>work/backlog/{projectId}/{teamId}</c>), apart from the Sprints view's team list, leased only while the Backlog view
/// is shown, so it is read and polled only then. A cached value gives Move to sprint the team's backlog settings until they
/// are read (<see cref="TeamBacklog.Remember"/>).
/// </summary>
public sealed partial class BacklogLists : ConnectionList<BacklogList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<BacklogLists> _shared = new();

    private readonly Func<CancellationToken, Task<BacklogList>> _load;
    private readonly TeamReads _team;

    private BacklogLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadBacklog.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.WorkItems }, BacklogJsonContext.Default.BacklogList)
    {
        var states = WorkItemStatesCache.For(connection, sync.Store, sync.Time);
        _team = TeamReads.For(connection, sync.Time);
        _load = Marks.Wrap(ct => LoadBacklog.RunAsync(connection, states, Time, ct, team: _team));
    }

    protected override Task<BacklogList> LoadAsync(CancellationToken cancellationToken) =>
        _load(cancellationToken);

    protected override void OutdateKept() => _team.Outdate();

    /// <summary>Raised after <see cref="Value"/> changed (a refresh applied): the moment to keep a selection.</summary>
    public event EventHandler? Changed;

    /// <summary>Which read the applied value came from (a moved item's overlay waits for a read started after the move).</summary>
    public Shared.Sync.ReadMarks Marks { get; } = new();

    /// <summary>The last list read, or null before the first.</summary>
    public BacklogList? Value { get; private set; }

    /// <summary>When <see cref="Value"/> was applied (for the rows' ages).</summary>
    public DateTimeOffset AppliedAt { get; private set; }

    /// <summary>The backlog's lists of <paramref name="connection"/> while the Backlog view shows them, else null; takes no lease.</summary>
    public static BacklogLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>A lease: the first starts the source (on the UI thread), the last one disposed stops it.</summary>
    public static ConnectionShared<BacklogLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new BacklogLists(connection, sync));
    }

    protected override void Apply(BacklogList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (TeamBacklog.Known(Connection) is null)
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
