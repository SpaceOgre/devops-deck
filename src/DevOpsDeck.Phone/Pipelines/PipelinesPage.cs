using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>A pipeline to choose, and how many runs it has among those shown.</summary>
public sealed record PipelineChoice(int Id, string Name, int Runs);

/// <summary>
/// The Pipelines place: the project's runs of the last week, mine or everyone's, running first, as the desktop groups them.
/// One request for the list, then one for each running run and each of the last ones that did not succeed (at most 18). Which
/// of them are shown is chosen here, without a request.
/// </summary>
public sealed class PipelinesPage
{
    private readonly ActiveConnection _connection;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private ProjectPipelineRunList? _read;
    private Task? _reading;
    private bool _isStopped;

    internal PipelinesPage(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _store = store;
        _time = time;
        Runs = new(ReadSubject.Runs, time);
        Runs.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>Every run of the last week, whatever is chosen.</summary>
    public Load<IReadOnlyList<RunRow>> Runs { get; }

    public PipelineRunScope Scope { get; private set; } = PipelineRunScope.Mine;

    /// <summary>The one pipeline shown, or null: all.</summary>
    public PipelineChoice? Pipeline { get; private set; }

    /// <summary>The runs that have not finished, the last queued first.</summary>
    public IReadOnlyList<RunRow> Running => [.. Shown.Where(r => r.IsActive)];

    /// <summary>The finished ones, the last finished first.</summary>
    public IReadOnlyList<RunRow> Finished => [.. Shown.Where(r => !r.IsActive)];

    /// <summary>The pipelines that have a run in the scope, by name, and the one chosen.</summary>
    public IReadOnlyList<PipelineChoice> Pipelines
    {
        get
        {
            var choices = InScope.GroupBy(r => r.PipelineId).Select(g => new PipelineChoice(g.Key, g.First().Pipeline, g.Count())).ToList();
            if (Pipeline is { } chosen && !choices.Exists(c => c.Id == chosen.Id))
            {
                choices.Add(chosen with { Runs = 0 });
            }

            return [.. choices.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Id)];
        }
    }

    /// <summary>What is said when the list was cut at the most the app reads, or null.</summary>
    public string? Cut => ProjectPipelineRunRules.CutText(Runs.Value?.Count ?? 0, PipelineRunQuery.Default.WindowDays);

    /// <summary>In words, why nothing is shown.</summary>
    public string None => Pipeline is { } one ? $"{one.Name} has no runs {(Scope == PipelineRunScope.Mine ? "of yours " : string.Empty)}in the last {PipelineRunQuery.Default.WindowDays} days."
        : Scope == PipelineRunScope.Mine ? $"You started no runs in the last {PipelineRunQuery.Default.WindowDays} days."
        : $"Nothing ran in the last {PipelineRunQuery.Default.WindowDays} days.";

    public PlaceLine Line => new(null, Runs is { Value: null, IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(Runs.ReadAt, Runs.IsReading, _time));

    /// <summary>The token, or the person, may not read runs, as far as is known.</summary>
    internal bool IsRefused => Runs.Trouble is { Kind: TroubleKind.MissingScope };

    /// <summary>The runs as they were read in this run of the app, with the stages that were read.</summary>
    internal IReadOnlyList<PipelineRunSnapshot> Read => _read?.Runs ?? [];

    private IEnumerable<RunRow> InScope => (Runs.Value ?? []).Where(r => Scope == PipelineRunScope.Everyone || r.IsMine);

    private IEnumerable<RunRow> Shown => InScope.Where(r => Pipeline is null || r.PipelineId == Pipeline.Id);

    private string StoreKey => $"phone/runs/{_connection.ProjectId:N}";

    public void Show(PipelineRunScope scope)
    {
        Scope = scope;
        Changed?.Invoke();
    }

    public void Show(PipelineChoice? pipeline)
    {
        Pipeline = pipeline;
        Changed?.Invoke();
    }

    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, RunRowsJsonContext.Default.IReadOnlyListRunRow) is { } stored)
        {
            Runs.Show(stored.Value, stored.FetchedAt);
        }
    }

    /// <summary>Reads the runs when they are due.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads them again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    internal void Stop()
    {
        _isStopped = true;
        Runs.Stop();
    }

    private Task ReadAsync(bool pulled)
    {
        if (_reading is { IsCompleted: false } running)
        {
            return running;
        }

        return _isStopped || !pulled && !Runs.IsDue ? Task.CompletedTask : _reading = RunAsync();

        async Task RunAsync()
        {
            var isRead = await Runs.RunAsync(async ct =>
            {
                var read = await LoadProjectPipelineRuns.RunAsync(_connection, _read, _time, ct);
                ct.ThrowIfCancellationRequested();
                _read = read;
                return [.. ProjectPipelineRunRules.Running(read.Runs).Concat(ProjectPipelineRunRules.Completed(read.Runs)).Select(r => RunRow.Of(r, read.Me))];
            });
            if (isRead && !_isStopped && Runs is { Value: { } rows, ReadAt: { } at })
            {
                await _store.SetAsync(_connection.CacheKey, StoreKey, rows, at, RunRowsJsonContext.Default.IReadOnlyListRunRow);
            }
        }
    }
}
