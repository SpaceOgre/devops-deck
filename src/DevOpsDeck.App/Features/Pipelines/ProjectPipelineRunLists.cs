using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The project's recent runs, whoever requested them (the Pipelines page): one sync source (visible 30 s, background
/// 5 min, key <c>build/runs/project/{projectId}</c>), apart from <see cref="PipelineRunLists"/> (my runs on home). The
/// page holds a lease only while it is shown (<see cref="ConnectionShared{T}"/>), so nobody polls the project's runs
/// while the page is not on screen. The rows are the panel's (<see cref="ProjectPipelineRunPanel"/>): a lease taken again
/// later finds the same rows, by id.
/// </summary>
public sealed partial class ProjectPipelineRunLists : ConnectionList<ProjectPipelineRunList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<ProjectPipelineRunLists> _shared = new();

    private ProjectPipelineRunLists(ActiveConnection connection, SyncEngine sync, PipelineRunQuery query)
        : base(connection, sync, new SyncSourceOptions(LoadProjectPipelineRuns.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Runs, ReadsPartOfArea = true }, PipelinesJsonContext.Default.ProjectPipelineRunList)
    {
        Query = query;
        Definitions = PipelineDefinitions.For(connection, sync);
    }

    protected override Task<ProjectPipelineRunList> LoadAsync(CancellationToken cancellationToken) =>
        LoadProjectPipelineRuns.RunAsync(Connection, Value, Time, Query, Definitions, cancellationToken);

    protected override void Apply(ProjectPipelineRunList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
        PipelineSightings.Report(Connection, value.Runs, Source.LastUpdated);
        ValueChanged?.Invoke(this, value);
    }

    /// <summary>Raised with each list read (or cached).</summary>
    public event EventHandler<ProjectPipelineRunList>? ValueChanged;

    /// <summary>
    /// What the next refresh reads: the window and the hidden pipelines. A list read (or cached) for another query carries
    /// its own (<see cref="ProjectPipelineRunList.Query"/>), and the page does not show it.
    /// </summary>
    public PipelineRunQuery Query { get; private set; }

    /// <summary>The project's pipelines (read while some are hidden, and when the hide picker opens).</summary>
    public PipelineDefinitions Definitions { get; }

    /// <summary>The last list read (or cached), or null before the first.</summary>
    public ProjectPipelineRunList? Value { get; private set; }

    /// <summary>The lists of <paramref name="connection"/> while some page holds them, without starting them; else null.</summary>
    public static ProjectPipelineRunLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the project's runs of <paramref name="connection"/>: the first lease starts the source (call on the UI
    /// thread), the last one disposed stops it. <paramref name="query"/> is what it reads (set before the first refresh;
    /// on a running list, as <see cref="SetQuery"/>).
    /// </summary>
    public static ConnectionShared<ProjectPipelineRunLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync, PipelineRunQuery? query = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        query ??= PipelineRunQuery.Default;
        var lease = _shared.Acquire(connection, () => new ProjectPipelineRunLists(connection, sync, query));
        lease.Value.SetQuery(query);
        return lease;
    }

    /// <summary>Reads <paramref name="query"/> from now on; a change refreshes at once.</summary>
    public void SetQuery(PipelineRunQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.Equals(query.Key, Query.Key, StringComparison.Ordinal))
        {
            return;
        }

        Query = query;
        Source.RefreshNow();
    }
}
