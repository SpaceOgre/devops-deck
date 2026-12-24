using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>Where a log is in its run: its job, and its step unless it is the job's own.</summary>
public sealed record LogPlace(JobSnapshot Job, StepSnapshot? Step)
{
    public string Name => Step?.Name ?? Job.Name;

    public bool HasFailed => (Step?.Result ?? Job.Result) == StageResult.Failed;

    public bool IsFinished => (Step?.State ?? Job.State) == StageState.Completed;
}

/// <summary>
/// One pipeline run: itself and its stages (2 requests, and 1 for each stage an approval stopped), and when a job failed its
/// tests (1, and 1 for each test run with failures, at most 5). A finished run keeps its stages and tests while it is the
/// same: coming back to it reads only the run. Kept in memory only.
/// </summary>
public sealed class RunPage
{
    private readonly ActiveConnection _connection;
    private readonly PipelinesPage _pipelines;
    private readonly MyRuns _mine;
    private readonly TimeProvider _time;
    private readonly HashSet<string> _toggled = [];
    private DateTimeOffset? _stagesOf;
    private DateTimeOffset? _testsOf;
    private Task? _reading;
    private bool _isClosed;

    internal RunPage(int id, ActiveConnection connection, PipelinesPage pipelines, MyRuns mine, TimeProvider time)
    {
        Id = id;
        _connection = connection;
        _pipelines = pipelines;
        _mine = mine;
        _time = time;
        Run = new(ReadSubject.Run, time);
        Stages = new(ReadSubject.Stages, time);
        Tests = new(ReadSubject.Tests, time);
        Run.Changed += OnChanged;
        Stages.Changed += OnChanged;
        Tests.Changed += OnChanged;
    }

    public event Action? Changed;

    public int Id { get; }

    public Load<PipelineRunSnapshot> Run { get; }

    public Load<IReadOnlyList<StageSnapshot>> Stages { get; }

    /// <summary>The failed tests; read only when a job failed (<see cref="WantsTests"/>).</summary>
    public Load<RunTests> Tests { get; }

    /// <summary>The run as far as it is known: read here, else from a list, with the stages read last.</summary>
    public PipelineRunSnapshot? Shown => (Run.Value ?? _mine.Find(Id) ?? _pipelines.Read.FirstOrDefault(r => r.Id == Id)) is { } run
        ? Stages.Value is { } stages ? run with { Stages = stages } : run
        : null;

    /// <summary>Its row in a list the phone kept from before, for its title until it is read.</summary>
    public RunRow? Row => (_mine.Failed.Value ?? []).Concat(_pipelines.Runs.Value ?? []).FirstOrDefault(r => r.Id == Id);

    /// <summary>Its page in the browser, known from its id alone.</summary>
    public Uri Address => PipelineRunAddress.Url(_connection, Id);

    public RunProblem? Problem => Shown is { } run ? RunWords.Problem(run, Tests.Value) : null;

    /// <summary>The stage that waits for an approval, or null.</summary>
    public StageSnapshot? Waiting => Shown is { IsActive: true } run ? (run.Stages ?? []).FirstOrDefault(s => s.AwaitingApproval) : null;

    /// <summary>The approval it waits for, when it is mine; null for another's, or when My work did not read it.</summary>
    public ApprovalRow? MyApproval => Waiting is null ? null : _mine.ApprovalOf(Id);

    /// <summary>Its tests can say why it failed: a job of it failed.</summary>
    public bool WantsTests => Run.Value is { IsActive: false } && (Stages.Value ?? []).Any(s => s.FailedJobs.Count > 0);

    /// <summary>
    /// Whether what is under a stage or a job is shown. A pipeline without stages, a stage that runs and a job that failed
    /// are open until they are tapped.
    /// </summary>
    public bool IsOpen(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.IsImplicit || stage.State == StageState.Running && !stage.AwaitingApproval != _toggled.Contains(stage.RefName);
    }

    /// <inheritdoc cref="IsOpen(StageSnapshot)"/>
    public bool IsOpen(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return (job.Result == StageResult.Failed || job.State == StageState.Running) != _toggled.Contains(job.Id.ToString("N"));
    }

    public void Toggle(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        Toggle(stage.RefName);
    }

    public void Toggle(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        Toggle(job.Id.ToString("N"));
    }

    /// <summary>Where the log <paramref name="logId"/> is in the run; null while its stages are not known.</summary>
    public LogPlace? PlaceOf(int logId)
    {
        var jobs = (Shown?.Stages ?? []).SelectMany(s => s.Jobs ?? []).ToList();
        return jobs.SelectMany(j => j.Steps.Where(s => s.LogId == logId).Select(s => new LogPlace(j, s)))
            .Concat(jobs.Where(j => j.LogId == logId).Select(j => new LogPlace(j, null)))
            .FirstOrDefault();
    }

    public Task OpenAsync() => ReadAsync(pulled: false);

    public Task RefreshAsync() => ReadAsync(pulled: true);

    internal void Close()
    {
        _isClosed = true;
        Run.Stop();
        Stages.Stop();
        Tests.Stop();
    }

    private void OnChanged() => Changed?.Invoke();

    private void Toggle(string key)
    {
        if (!_toggled.Remove(key))
        {
            _toggled.Add(key);
        }

        OnChanged();
    }

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        return _reading is { IsCompleted: false } running ? running : _reading = RunAsync();

        async Task RunAsync()
        {
            if (!pulled && new[] { Run.Trouble, Stages.Trouble, Tests.Trouble }.Any(t => t?.StopsReading(_time) == true))
            {
                return;
            }

            var isNew = pulled || Run.IsDue;

            // Of a run whose stages are here, the run itself says first whether they can be others.
            var stages = isNew && (pulled || Stages.Value is null || _stagesOf is null) ? StagesAsync() : null;
            if (isNew && !await Run.RunAsync(FindAsync))
            {
                await (stages ?? Task.CompletedTask);
                return;
            }

            if (stages is null && Run.Trouble is null && (Stages.Trouble is null ? isNew && _stagesOf != Run.Value?.FinishedAt : Stages.IsDue))
            {
                stages = StagesAsync();
            }

            await (stages ?? Task.CompletedTask);
            if (_isClosed || Run.Trouble is not null || Stages.Trouble is not null)
            {
                return;
            }

            _stagesOf = Run.Value?.FinishedAt;
            if (WantsTests && (pulled || Tests.Trouble is null ? Tests.Value is null || pulled || _testsOf != _stagesOf : Tests.IsDue)
                && await Tests.RunAsync(ct => RunTestRules.ReadTestsAsync(_connection, Id, RunTestRules.MaxFailedShown, ct)))
            {
                _testsOf = _stagesOf;
            }
        }

        Task StagesAsync() => Stages.RunAsync(ct => LoadPipelineRuns.StagesAsync(_connection, Id, ct));
    }

    private async Task<PipelineRunSnapshot> FindAsync(CancellationToken cancellationToken) =>
        (await _connection.Builds.ListRunsByIdAsync(_connection.Project, [Id], cancellationToken)).FirstOrDefault(b => b.Id == Id) is { } build
            ? LoadPipelineRuns.Map(build)
            : throw new AdoApiException(AdoErrorKind.NotFound, "No run has this id.");
}
