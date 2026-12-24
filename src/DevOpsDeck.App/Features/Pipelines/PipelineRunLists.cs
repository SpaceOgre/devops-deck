using System.Collections.ObjectModel;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// My pipeline runs of one connection: part of the slice's public contract. One sync source (visible 30 s, background
/// 5 min) diffed in place into <see cref="Running"/>, <see cref="Failed"/> and <see cref="Rejected"/>, so selection and scroll survive a refresh.
/// Pages share one instance per connection through <see cref="Acquire"/> (a <see cref="ConnectionShared{T}"/> lease).
/// </summary>
public sealed partial class PipelineRunLists : ConnectionList<PipelineRunList>, IPipelineDetailHost
{
    public static readonly TimeSpan VisibleInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(5);

    private static readonly ConnectionShared<PipelineRunLists> _shared = new();

    private PipelineRunList? _notificationRuns;
    private readonly SettingsStore _settings;
    private int _readDays;

    private PipelineRunLists(ActiveConnection connection, SyncEngine sync, SettingsStore settings)
        : base(connection, sync, new SyncSourceOptions(LoadPipelineRuns.SourceKey(connection), VisibleInterval, BackgroundInterval) { Area = AccessArea.Runs }, PipelinesJsonContext.Default.PipelineRunList, readsWhileHidden: true)
    {
        _settings = settings;
        _readDays = Days;
    }

    protected override Task<PipelineRunList> LoadAsync(CancellationToken cancellationToken) =>
        LoadPipelineRuns.RunAsync(Connection, Value, _notificationRuns, Time, cancellationToken, _readDays = Days, IsHidden, Held);

    protected override async Task<PipelineRunList> LoadWhileHiddenAsync(CancellationToken cancellationToken) =>
        _notificationRuns = await LoadPipelineRuns.ForNotificationsAsync(Connection, _notificationRuns, Value, Time, cancellationToken, IsHidden, Held);

    private (PullRequestSnapshot Pull, DateTimeOffset ReadAt)? Held(int id) => PullRequestLists.Held(Connection, id);

    /// <summary>Raised once a refresh is applied to both groups: the moment to keep a selection.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>The last list read (or cached), or null before the first.</summary>
    public PipelineRunList? Value { get; private set; }

    /// <summary>Runs not completed: queued, running, cancelling.</summary>
    public ObservableCollection<PipelineRunRowViewModel> Running { get; } = [];

    /// <summary>Recent runs that failed, were cancelled or partially succeeded (and were not only rejected).</summary>
    public ObservableCollection<PipelineRunRowViewModel> Failed { get; } = [];

    /// <summary>
    /// Recent runs that ended because approvers rejected a stage: a decision, not a failure to fix, so they stay out of
    /// <see cref="Failed"/>. A run whose stages are not known stays in Failed.
    /// </summary>
    public ObservableCollection<PipelineRunRowViewModel> Rejected { get; } = [];

    /// <summary>The lists of <paramref name="connection"/> while a page shows them, else null; takes no lease (an item tab reads a row from them).</summary>
    public static PipelineRunLists? Peek(ActiveConnection connection) => _shared.Peek(connection);

    /// <summary>
    /// A lease on the runs of <paramref name="connection"/>: the first lease starts the source (call on the UI thread),
    /// the last one disposed stops it.
    /// </summary>
    public static ConnectionShared<PipelineRunLists>.Lease Acquire(ActiveConnection connection, SyncEngine sync, SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(settings);
        return _shared.Acquire(connection, () => new PipelineRunLists(connection, sync, settings));
    }

    /// <inheritdoc />
    public (DateTimeOffset? At, bool Failed) LastRead => (Source.LastUpdated, Source.LastError is not null);

    /// <summary>How many days of failures a read asks for: the chosen ones.</summary>
    public int Days => _settings.Current.PipelineRunOptions.FailedDays;

    /// <summary>The run with build id <paramref name="id"/> when one of the lists shows it, else null: no request.</summary>
    public PipelineRunSnapshot? Find(int id) => Running.Concat(Failed).Concat(Rejected).FirstOrDefault(r => r.Id == id)?.Snapshot;

    /// <summary>After a settings change: reads again when the last read asked for fewer days than are chosen now.</summary>
    public void SettingsChanged()
    {
        if (Days > _readDays)
        {
            _readDays = Days;
            RefreshNow();
        }
    }

    /// <summary>Whether the user hid <paramref name="run"/> from My work.</summary>
    public bool IsHidden(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return !run.IsActive && _settings.Current.PipelineRunOptions.IsRunHidden(Connection, run.Id, run.FinishedAt);
    }

    protected override void Apply(PipelineRunList value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // A list cached by an older version of the app shows without its stages until the refresh reads them again.
        var list = value.WithCurrentStagesOnly();
        Value = value;
        var now = Time.GetUtcNow();
        Apply(Running, [.. list.Runs.Where(r => r.IsActive)], now);
        Apply(Failed, [.. list.Runs.Where(r => !r.IsActive && !r.IsRejected)], now);
        Apply(Rejected, [.. list.Runs.Where(r => r.IsRejected)], now);
        PipelineSightings.Report(Connection, list.Runs, Source.LastUpdated);
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Apply(ObservableCollection<PipelineRunRowViewModel> rows, IReadOnlyList<PipelineRunSnapshot> runs, DateTimeOffset now) =>
        KeyedListDiffer.ApplyRows(
            rows,
            runs,
            row => row.Id,
            run => run.Id,
            id => new PipelineRunRowViewModel(id, Connection.ItemProject),
            (row, run) =>
            {
                row.Update(run, now, Source.LastUpdated);
                row.RecordFetch(Source.LastUpdated);
            });
}
