using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The team's work items in the relevant sprints, anyone's (the Sprints page): part of the slice's public contract. One
/// sync source (visible 60 s, background 5 min, key <c>wit/team-work-items/{projectId}/{teamId}</c>) apart from
/// <see cref="WorkItemLists"/>, so it runs only while a page that shows it holds a lease (the Sprints page while it is
/// shown, as All active is on the Pull requests page). <see cref="Value"/> is the list as read; a page groups and filters
/// it itself (<see cref="WorkItemRules.Group(WorkItemList, IReadOnlyList{SprintInPhase}, Func{WorkItemSnapshot, bool}?)"/>).
/// </summary>
public sealed partial class TeamWorkItemLists : ConnectionList<WorkItemList>, IWorkItemDetailHost
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<TeamWorkItemLists> _shared = new();

    private readonly Func<CancellationToken, Task<WorkItemList>> _load;
    private readonly TeamReads _team;

    private TeamWorkItemLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadWorkItems.TeamSourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.WorkItems }, WorkItemsJsonContext.Default.WorkItemList)
    {
        var states = WorkItemStatesCache.For(connection, sync.Store, sync.Time);
        _team = TeamReads.For(connection, sync.Time);
        _load = Marks.Wrap(ct => LoadWorkItems.RunTeamAsync(connection, states, Time, ct, Value?.OrderField, _team));
    }

    protected override Task<WorkItemList> LoadAsync(CancellationToken cancellationToken) =>
        _load(cancellationToken);

    protected override void OutdateKept() => _team.Outdate();

    /// <summary>Raised after <see cref="Value"/> changed (a refresh applied): the moment to keep a selection.</summary>
    public event EventHandler? Changed;

    /// <summary>Which read the applied value came from (a moved item's overlay waits for a read started after the move).</summary>
    public Shared.Sync.ReadMarks Marks { get; } = new();

    /// <summary>The last list read, or null before the first.</summary>
    public WorkItemList? Value { get; private set; }

    public (DateTimeOffset? At, bool Failed) LastRead => (Source.LastUpdated, Source.LastError is not null);

    /// <summary>The team's iterations of <see cref="Value"/> (Move to sprint's targets).</summary>
    public IReadOnlyList<Sprint> TeamSprints => Value?.Sprints ?? [];

    /// <summary>The relevant sprints of <see cref="Value"/>, in order releasing, test, development.</summary>
    public IReadOnlyList<SprintInPhase> Sprints { get; private set; } = [];

    /// <summary>When <see cref="Value"/> was applied (for the rows' ages).</summary>
    public DateTimeOffset AppliedAt { get; private set; }

    /// <summary>The team's lists of <paramref name="connection"/> while the Sprints page shows them, else null; takes no lease (an item tab reads from them).</summary>
    public static TeamWorkItemLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the team's work items of <paramref name="connection"/>: the first lease starts the source (call on the UI
    /// thread), the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<TeamWorkItemLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new TeamWorkItemLists(connection, sync));
    }

    protected override void Apply(WorkItemList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Sprints = SprintPhaseRules.Relevant(value.Sprints, SprintPhaseRules.Today(Time), LoadSprints.ReleasingDays(Connection));
        Marks.OnApplied();
        Value = value;
        AppliedAt = Time.GetUtcNow();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
