using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The project's pipelines with their latest runs (the Pipelines page's Pipelines view): one sync source (visible 60 s,
/// background 10 min, key <c>build/definitions/latest/{projectId}</c>), shared per connection. The view holds a lease
/// only while it is shown, so nothing is read for it otherwise.
/// </summary>
public sealed partial class PipelineSummaryLists : ConnectionList<PipelineSummaryList>
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(10);

    private static readonly ConnectionShared<PipelineSummaryLists> _shared = new();

    private PipelineSummaryLists(ActiveConnection connection, SyncEngine sync)
        : base(connection, sync, new SyncSourceOptions(LoadPipelineSummaries.SourceKey(connection), VisibleInterval, BackgroundInterval), PipelineSummaryJsonContext.Default.PipelineSummaryList)
    {
    }

    protected override Task<PipelineSummaryList> LoadAsync(CancellationToken cancellationToken) =>
        LoadPipelineSummaries.RunAsync(Connection, cancellationToken);

    protected override void Apply(PipelineSummaryList value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
        PipelineSightings.Report(Connection, [.. value.Pipelines.Select(p => p.Latest).OfType<PipelineRunSnapshot>()], Source.LastUpdated);
        ValueChanged?.Invoke(this, value);
    }

    /// <summary>Raised with each list read (or cached).</summary>
    public event EventHandler<PipelineSummaryList>? ValueChanged;

    /// <summary>The last list read (or cached), or null before the first.</summary>
    public PipelineSummaryList? Value { get; private set; }

    /// <summary>A lease on the pipelines of <paramref name="connection"/>: the first starts the source, the last one stops it.</summary>
    public static ConnectionShared<PipelineSummaryLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        return _shared.Acquire(connection, () => new PipelineSummaryLists(connection, sync));
    }
}
