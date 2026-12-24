using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// My work items of one connection: part of the slice's public contract. One sync source (visible 60 s, background
/// 5 min) whose value is grouped by sprint and story into <see cref="Sections"/>; each <see cref="WorkItemPanel"/>
/// diffs them into its own rows, so selection and scroll survive a refresh. Pages share one instance per connection
/// through <see cref="Acquire"/> (a <see cref="ConnectionShared{T}"/> lease).
/// </summary>
public sealed partial class WorkItemLists : ConnectionList<WorkItemList>, IWorkItemDetailHost
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<WorkItemLists> _shared = new();

    private readonly WorkItemStatesCache _states;
    private readonly TeamReads _team;
    private readonly Task _order;

    private WorkItemLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadWorkItems.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.WorkItems }, WorkItemsJsonContext.Default.WorkItemList)
    {
        _states = WorkItemStatesCache.For(connection, sync.Store, sync.Time);
        _team = TeamReads.For(connection, sync.Time);
        _order = ReadOrderAsync();
    }

    protected override Task<WorkItemList> LoadAsync(CancellationToken cancellationToken) =>
        LoadWorkItems.RunAsync(Connection, _states, Time, cancellationToken, Value?.OrderField, _team);

    protected override void OutdateKept() => _team.Outdate();

    /// <summary>Raised after <see cref="Sections"/> changed (a refresh applied).</summary>
    public event EventHandler? Changed;

    /// <summary>The last list read, or null before the first.</summary>
    public WorkItemList? Value { get; private set; }

    public (DateTimeOffset? At, bool Failed) LastRead => (Source.LastUpdated, Source.LastError is not null);

    /// <summary>The team's iterations of <see cref="Value"/> (Move to sprint's targets).</summary>
    public IReadOnlyList<Sprint> TeamSprints => Value?.Sprints ?? [];

    /// <summary>The relevant sprints in order releasing, test, development, each with its rows.</summary>
    public IReadOnlyList<WorkItemSection> Sections { get; private set; } = [];

    /// <summary>When <see cref="Sections"/> were worked out (for the rows' ages).</summary>
    public DateTimeOffset AppliedAt { get; private set; }

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease (an item tab reads a row from them).</summary>
    public static WorkItemLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the work items of <paramref name="connection"/>: the first lease starts the source (call on the UI
    /// thread), the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<WorkItemLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new WorkItemLists(connection, sync));
    }

    /// <summary>The first read, and the order field's name read after it (screenshots and tests wait for both).</summary>
    public override async Task WhenLoadedAsync()
    {
        await Source.FirstLoad;
        await _order;
    }

    // The order field's name, for the stories' order: read once a connection, only after the first read of the list (so
    // never before the first frame, and never delaying or failing the list). Until the next read the list is by id, or
    // by the values the cached list kept.
    private async Task ReadOrderAsync()
    {
        await Source.FirstLoad;
        if (await TeamBacklog.TryEnsureAsync(Connection, Time, CancellationToken.None) is null)
        {
            return;
        }

        // The list already read is grouped again: a Sprint line of the backlog iteration was worked out without it. Move
        // to sprint can be offered now too (the panes ask again on Changed). The order shows from the next read.
        if (Value is { } list)
        {
            Apply(list);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void Apply(WorkItemList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var phases = SprintPhaseRules.Relevant(value.Sprints, SprintPhaseRules.Today(Time), LoadSprints.ReleasingDays(Connection));
        Value = value;
        AppliedAt = Time.GetUtcNow();
        Sections = WorkItemRules.Group(value, phases, null, TeamBacklog.Known(Connection)?.BacklogIterationPath, type => TeamBacklog.IsStory(Connection, type));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
