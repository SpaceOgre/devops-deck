using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>A pipeline to choose, and how many runs it has among those shown; null when its runs were not read.</summary>
public sealed record PipelineChoice(int Id, string Name, int? Runs);

/// <summary>
/// What the phone stores of the list of runs, with what it was read for: one read while other pipelines were hidden is not
/// the whole list.
/// </summary>
/// <param name="Hidden">The hidden pipelines when it was read, ascending.</param>
/// <param name="Read">How many runs the list call answered.</param>
/// <param name="Hiding">How the hidden ones were left out.</param>
public sealed record StoredRuns(IReadOnlyList<int> Hidden, int Read, PipelineHiding Hiding, IReadOnlyList<RunRow> Rows);

/// <summary>
/// The Pipelines place: the project's runs of the last week, mine or everyone's, running first, as the desktop groups them.
/// One request for the list, then one for each running run and each of the last ones that did not succeed (at most 18). Which
/// of them are shown is chosen here, without a request. Pipelines can be hidden: Azure DevOps is then asked for the runs of
/// the others only, as on the desktop, after a short rest, so that several taps are one request.
/// </summary>
public sealed class PipelinesPage
{
    /// <summary>After a pipeline is hidden or shown, the list is read again this long after the last tap.</summary>
    internal static readonly TimeSpan HideRest = TimeSpan.FromSeconds(1);

    private readonly ActiveConnection _connection;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly PipelineDefinitions _definitions;

    // What was seen of the hidden pipelines' names, for those that the list of pipelines does not have.
    private readonly Dictionary<int, string> _names = [];
    private Action<IReadOnlyList<int>>? _keep;
    // Counts the changes of the hide-list: only the last one's rest ends in a read.
    private int _changes;
    private bool _isResting;
    private ProjectPipelineRunList? _read;
    private Task? _reading;
    private string? _readingFor;

    // What the rows shown were read for.
    private IReadOnlyList<int> _readHidden = [];
    private int _readCount;
    private PipelineHiding _readHiding;
    private bool _isStopped;

    internal PipelinesPage(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection;
        _store = store;
        _time = time;
        _definitions = new PipelineDefinitions(connection, store, time);
        Runs = new(ReadSubject.Runs, time);
        Runs.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>Every run of the last week, whatever is chosen.</summary>
    public Load<IReadOnlyList<RunRow>> Runs { get; }

    public PipelineRunScope Scope { get; private set; } = PipelineRunScope.Mine;

    /// <summary>The one pipeline shown, or null: all.</summary>
    public PipelineChoice? Pipeline { get; private set; }

    /// <summary>The project, as the settings name it.</summary>
    internal string Project => _connection.Key.ToString();

    /// <summary>The hidden pipelines' ids, ascending.</summary>
    public IReadOnlyList<int> Hidden { get; private set; } = [];

    /// <summary>The hidden pipelines, by name.</summary>
    public IReadOnlyList<PipelineChoice> HiddenPipelines =>
        [.. Hidden.Select(id => new PipelineChoice(id, NameOf(id), null)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Id)];

    /// <summary><c>2 pipelines are hidden</c>; null when none is.</summary>
    public string? HiddenText => Hidden.Count switch
    {
        0 => null,
        1 => "1 pipeline is hidden",
        var n => $"{n.ToString(CultureInfo.InvariantCulture)} pipelines are hidden",
    };

    /// <summary>
    /// What is said of the hidden pipelines when the list is not what it looks like: a pipeline shown again whose runs are not
    /// read, or ones that were left out in another way than by the request. Else null.
    /// </summary>
    public string? HidingNote => Runs.Value is null ? null
        : IsIncomplete ? (Runs.IsReading || _isResting ? "Reading the runs of the pipelines shown again" : "The runs of the pipelines shown again are not read yet.")
        : _readHidden.SequenceEqual(Hidden) ? ProjectPipelineRunRules.HidingText(_readHiding)
        : null;

    /// <summary>A pipeline whose runs the list was read without is shown again.</summary>
    private bool IsIncomplete => _readHidden.Except(Hidden).Any();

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

            // One shown again stays to be chosen (and hidden) while its runs are not read.
            choices.AddRange(_readHidden.Except(Hidden).Where(id => !choices.Exists(c => c.Id == id)).Select(id => new PipelineChoice(id, NameOf(id), null)));

            return [.. choices.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Id)];
        }
    }

    /// <summary>What is said when the list was cut at the most the app reads, or null.</summary>
    public string? Cut => ProjectPipelineRunRules.CutText(_readCount, PipelineRunQuery.Default.WindowDays, Hidden.Count > 0);

    /// <summary>In words, why nothing is shown; null when that is said by <see cref="HidingNote"/>.</summary>
    public string? None => Pipeline is { } one ? (IsIncomplete ? null : $"{one.Name} has no runs {(Scope == PipelineRunScope.Mine ? "of yours " : string.Empty)}in the last {PipelineRunQuery.Default.WindowDays} days.")
        : IsIncomplete || (_readHiding == PipelineHiding.AllHidden && _readHidden.SequenceEqual(Hidden)) ? null
        : Hidden.Count > 0 ? (Scope == PipelineRunScope.Mine ? "You started no runs of the pipelines shown" : "Nothing ran in the pipelines shown") + $" in the last {PipelineRunQuery.Default.WindowDays} days."
        : Scope == PipelineRunScope.Mine ? $"You started no runs in the last {PipelineRunQuery.Default.WindowDays} days."
        : $"Nothing ran in the last {PipelineRunQuery.Default.WindowDays} days.";

    public PlaceLine Line => new(null, Runs is { Value: null, IsReading: false, Trouble: not null } ? "Not read" : PlaceLine.ReadText(Runs.ReadAt, Runs.IsReading, _time));

    /// <summary>The token, or the person, may not read runs, as far as is known.</summary>
    internal bool IsRefused => Runs.Trouble is { Kind: TroubleKind.MissingScope };

    /// <summary>The runs as they were read in this run of the app, with the stages that were read.</summary>
    internal IReadOnlyList<PipelineRunSnapshot> Read => _read?.Runs ?? [];

    private IEnumerable<RunRow> InScope => (Runs.Value ?? []).Where(r => (Scope == PipelineRunScope.Everyone || r.IsMine) && !Hidden.Contains(r.PipelineId));

    private PipelineRunQuery Query => PipelineRunQuery.Default with { Hidden = Hidden };

    private bool IsDue => Runs.IsDue || (Runs.Trouble is null && Runs.Value is not null && !_readHidden.SequenceEqual(Hidden));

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

    /// <summary>Hides a pipeline: its runs go from the list at once, and the others are read again after a rest.</summary>
    public void Hide(PipelineChoice pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _names[pipeline.Id] = pipeline.Name;
        if (Pipeline?.Id == pipeline.Id)
        {
            Pipeline = null;
        }

        Change(Hidden.Append(pipeline.Id));
    }

    /// <summary>Shows a hidden pipeline again.</summary>
    public void Unhide(PipelineChoice pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _names[pipeline.Id] = pipeline.Name;
        Change(Hidden.Where(id => id != pipeline.Id));
    }

    /// <summary>
    /// Reads the project's pipelines when a hidden one has no name yet (after a restart): the same list as the request for
    /// the runs takes the others from.
    /// </summary>
    public async Task NameHiddenAsync()
    {
        var unnamed = Hidden.Where(id => !_names.ContainsKey(id) && _definitions.Known?.Any(d => d.Id == id) != true).ToList();
        if (_isStopped || unnamed.Count == 0)
        {
            return;
        }

        _ = await _definitions.GetAsync(unnamed, CancellationToken.None);
        if (!_isStopped)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>The hidden pipelines of the project as the phone keeps them, and how a change is kept.</summary>
    internal void Follow(IReadOnlyList<int> hidden, Action<IReadOnlyList<int>> keep)
    {
        Hidden = hidden;
        _keep = keep;
    }

    /// <summary>The wait after the last change, to the end of its read; completed when nothing waits.</summary>
    internal Task Rested { get; private set; } = Task.CompletedTask;

    public async Task ShowStoredAsync()
    {
        if (await _store.GetAsync(_connection.CacheKey, StoreKey, RunRowsJsonContext.Default.StoredRuns) is { } stored && Runs.Value is null)
        {
            (_readHidden, _readCount, _readHiding) = (stored.Value.Hidden, stored.Value.Read, stored.Value.Hiding);
            Runs.Show(stored.Value.Rows, stored.FetchedAt);
        }
    }

    /// <summary>Reads the runs when they are due.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads them again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    internal void Stop()
    {
        _isStopped = true;
        _isResting = false;
        Runs.Stop();
    }

    private string NameOf(int id) =>
        _definitions.Known?.FirstOrDefault(d => d.Id == id)?.Name ?? _names.GetValueOrDefault(id) ?? $"Pipeline {id.ToString(CultureInfo.InvariantCulture)}";

    private void Change(IEnumerable<int> hidden)
    {
        Hidden = [.. hidden.Distinct().Order()];
        _keep?.Invoke(Hidden);
        _isResting = true;
        var change = ++_changes;
        Changed?.Invoke();
        Rested = RestAsync(change);
    }

    private async Task RestAsync(int change)
    {
        await Task.Delay(HideRest, _time);
        if (change != _changes || _isStopped)
        {
            return;
        }

        _isResting = false;
        await ReadAsync(pulled: false);
        Changed?.Invoke();
    }

    private Task ReadAsync(bool pulled)
    {
        var query = Query;
        var running = _reading is { IsCompleted: false } under ? under : null;
        if (running is not null && _readingFor == query.Key)
        {
            return running;
        }

        // A read under way for another hide-list is replaced.
        if (_isStopped || (running is null && !pulled && !IsDue))
        {
            return Task.CompletedTask;
        }

        _readingFor = query.Key;
        return _reading = RunAsync();

        async Task RunAsync()
        {
            var isRead = await Runs.RunAsync(async ct =>
            {
                var read = await LoadProjectPipelineRuns.RunAsync(_connection, _read, _time, query, _definitions, ct);
                ct.ThrowIfCancellationRequested();
                _read = read;
                (_readHidden, _readCount, _readHiding) = (query.Hidden, read.Read, read.Hiding);
                return [.. ProjectPipelineRunRules.Running(read.Runs).Concat(ProjectPipelineRunRules.Completed(read.Runs)).Select(r => RunRow.Of(r, read.Me))];
            });
            if (isRead && !_isStopped && Runs is { Value: { } rows, ReadAt: { } at })
            {
                await _store.SetAsync(_connection.CacheKey, StoreKey, new StoredRuns(_readHidden, _readCount, _readHiding, rows), at, RunRowsJsonContext.Default.StoredRuns);
            }
        }
    }
}
