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
/// One pipeline run: itself and its stages (2 requests, and 1 for each stage an approval stopped), and the numbers of its
/// tests (1; the tests themselves are read by <see cref="Results"/>). While a stage waits, each time it is opened asks who for (1).
/// A finished run keeps its stages and tests while it is the
/// same: coming back to it reads only the run. Kept in memory only.
/// </summary>
public sealed class RunPage
{
    private readonly ActiveConnection _connection;
    private readonly PipelinesPage _pipelines;
    private readonly MyRuns _mine;
    private readonly AnsweredApprovals _answered;
    private readonly TimeProvider _time;
    private readonly HashSet<string> _toggled = [];
    private DeclaredStages? _declared;
    private DeclaredStages? _held;
    private bool _touched;
    private IReadOnlyList<StageSnapshot>? _askedFor;
    private DateTimeOffset? _stagesOf;
    private Task? _reading;
    private bool _isClosed;

    internal RunPage(int id, ActiveConnection connection, PipelinesPage pipelines, MyRuns mine, AnsweredApprovals answered, TimeProvider time)
    {
        Id = id;
        _connection = connection;
        _pipelines = pipelines;
        _mine = mine;
        _answered = answered;
        _time = time;
        Run = new(ReadSubject.Run, time);
        Stages = new(ReadSubject.Stages, time);
        Tests = new(ReadSubject.Tests, time);
        Approvals = new(ReadSubject.Approvals, time);
        Run.Changed += OnChanged;
        Stages.Changed += OnChanged;
        Tests.Changed += OnChanged;
        Approvals.Changed += OnChanged;
        Results = new(this, connection, time);
    }

    public event Action? Changed;

    public int Id { get; }

    public Load<PipelineRunSnapshot> Run { get; }

    public Load<IReadOnlyList<StageSnapshot>> Stages { get; }

    /// <summary>
    /// Which stage waits for which, of the stages as they are now; null while that is not known, and for good when the
    /// run's YAML does not say it of these stages.
    /// </summary>
    public StageGraph? Graph => _declared is { } declared && Shown?.Stages is { } stages ? StageGraph.Match(declared, stages) : null;

    /// <summary>Its test runs with their numbers, and none of their tests (<see cref="WantsTests"/>).</summary>
    public Load<OfRun<RunTests>> Tests { get; }

    /// <summary>What its page of tests shows. Kept with the run, so opening it again reads nothing new of a finished one.</summary>
    public TestsPage Results { get; }

    /// <summary>The numbers of its tests, when they are of the run as it is now: not of the attempt before a rerun.</summary>
    public RunTests? TestNumbers => Tests.Value is { } read && IsNow(read) ? read.Value : null;

    /// <summary>The same with the failed tests, once those of just these numbers were read.</summary>
    public RunTests? KnownTests => TestNumbers is { } tests ? Results.FailedOf(tests) ?? tests : null;

    /// <summary>The line for its tests; null when it has none to speak of, or nothing of the run was read.</summary>
    public TestsLine? TestsLine =>
        KnownTests is { } tests ? tests.IsEmpty ? null : TestWords.Line(tests, Run.Value!.IsActive) with { Before = TestsBefore }
        : !WantsTests ? null
        : Tests is { Trouble: { } trouble, IsReading: false } ? new(null, trouble.Text)
        : Run.Trouble is null && Stages.Trouble is null ? new(null, "Reading") : null;

    /// <summary>
    /// The approvals that wait, read only while a stage of this run does. Asked at every return: the answer may be given in the
    /// browser, and a second approver may still be waited for.
    /// </summary>
    public Load<PendingApprovals> Approvals { get; }

    /// <summary>The run as far as it is known: read here, else from a list, with the stages read last.</summary>
    public PipelineRunSnapshot? Shown => (Run.Value ?? _mine.Find(Id) ?? _pipelines.Read.FirstOrDefault(r => r.Id == Id)) is { } run
        ? Stages.Value is { } stages ? run with { Stages = stages } : run
        : null;

    /// <summary>Its row in a list the phone kept from before, for its title until it is read.</summary>
    public RunRow? Row => (_mine.Failed.Value ?? []).Concat(_pipelines.Runs.Value ?? []).FirstOrDefault(r => r.Id == Id);

    /// <summary>Its page in the browser, known from its id alone.</summary>
    public Uri Address => PipelineRunAddress.Url(_connection, Id);

    /// <summary>What stopped it. Of its tests only how many failed, once it ended.</summary>
    public RunProblem? Problem => Shown is { } run ? RunWords.Problem(run, run.IsActive ? null : KnownTests) : null;

    /// <summary>
    /// The stages that wait for an approval, those that wait for me first. Whose it is comes only from <see cref="Approvals"/>,
    /// never from a list of before: until that is read, they only wait.
    /// </summary>
    public IReadOnlyList<StageWait> Waits
    {
        get
        {
            var pending = Approvals is { IsReading: false, Trouble: null } ? Approvals.Value : null;
            return [.. WaitingStages.Select(s =>
            {
                DateTimeOffset? since = null;
                return s.WaitingApprovalId is { } id && !_answered.IsAnswered(id) && pending?.Mine.TryGetValue(id, out since) == true
                    ? new StageWait(s, true, since, _mine.ShownApprovals.FirstOrDefault(a => a.Id == id)?.Title, id)
                    : new StageWait(s, false, null, null);
            }).OrderBy(w => w.IsMine ? 0 : 1)];
        }
    }

    /// <summary>It can have test results: it ended, or something of it has started.</summary>
    public bool WantsTests => Run.Value is { } run && (!run.IsActive || (Stages.Value ?? []).Any(s => s.State != StageState.Pending));

    // The numbers stay when they could not be read again, and that is said.
    private string? TestsBefore => Tests is { Trouble: not null, IsReading: false, ReadAt: { } read } ? $"From {Trouble.Clock(read, _time)}: could not be read again" : null;

    // They were not read yet, or of another attempt; or they can be others in a while: the run goes on, or publishes some of them late.
    private bool AreTestsDue => TestNumbers is not { } tests || Tests.IsDue && (Run.Value!.IsActive || tests.AnyInProgress || MayStillPublish);

    private IEnumerable<StageSnapshot> WaitingStages => Shown is { IsActive: true } run ? (run.Stages ?? []).Where(s => s.AwaitingApproval) : [];

    /// <summary>
    /// Whether what is under a stage or a job is shown. A stage and a job that run, and a job that failed, are open until
    /// they are tapped, and the others closed; a stage that failed is closed too, because its failed steps stand under it all the
    /// same. The jobs of a pipeline without stages always show.
    /// </summary>
    public bool IsOpen(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.IsImplicit || (stage.State == StageState.Running && !stage.AwaitingApproval) != _toggled.Contains(stage.RefName);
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

    /// <summary>
    /// The read of which stage waits for which, which no other read waits for; completed when none is under way (tests and
    /// pictures wait for it).
    /// </summary>
    public Task YamlRead { get; private set; } = Task.CompletedTask;

    public Task OpenAsync()
    {
        Release();
        return ReadAsync(pulled: false);
    }

    public Task RefreshAsync()
    {
        Release();
        return ReadAsync(pulled: true);
    }

    /// <summary>
    /// The user touched the page with its stages shown: what stage waits for which, arriving now, would move the rows
    /// under the finger, so it waits until the page is shown again or pulled down.
    /// </summary>
    public void Touched() => _touched |= Shown?.Stages is { Count: > 0 };

    /// <summary>An approval of it was answered here, or may have been: its stages are not those of now.</summary>
    internal void Outdate()
    {
        Run.Outdate(null);
        Stages.Outdate(null);
        Approvals.Outdate(null);
    }

    internal void Close()
    {
        _isClosed = true;
        Run.Stop();
        Stages.Stop();
        Tests.Stop();
        Approvals.Stop();
        Results.Close();
    }

    /// <summary>Azure DevOps shows tests and coverage a little after a run ended.</summary>
    internal bool MayStillPublish => Run.Value is { FinishedAt: { } end } && _time.GetUtcNow() - end < RunTestRules.PublishWindow;

    /// <summary>Whether what was read is of the run as it is now.</summary>
    internal bool IsNow<T>(OfRun<T> read) => Run.Value is { } run && read.End == run.FinishedAt;

    /// <summary>The page of tests changed; it is drawn from this one's news.</summary>
    internal void OnChanged() => Changed?.Invoke();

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
            if (!pulled && new[] { Run.Trouble, Stages.Trouble, Tests.Trouble, Approvals.Trouble }.Any(t => t?.StopsReading(_time) == true)
                || !pulled && Results.IsAskedToWait)
            {
                return;
            }

            var stagesBefore = Stages.ReadAt;
            if (!await RunAndStagesAsync(pulled || Run.IsDue))
            {
                return;
            }

            // Which stage waits for which comes after the stages and holds nothing up, not even the next pull.
            YamlRead = DeclaredAsync();

            if (WaitingStages.Any() && (pulled || Approvals.Trouble is null || Approvals.IsDue)
                && await Approvals.RunAsync(ct => LoadApprovals.PendingAsync(_connection, ct)) && Approvals.Value is { } pending)
            {
                _mine.Settle(pending);

                // Answered meanwhile: the stages kept from before are not those of now.
                if (Stages.ReadAt == stagesBefore && !pending.ListCapped && WaitingStages.Any(s => s.WaitingApprovalId is { } id && !pending.All.Contains(id))
                    && !await RunAndStagesAsync(isNew: true))
                {
                    return;
                }
            }

            if (_isClosed)
            {
                return;
            }

            if (WantsTests && (pulled || (Tests.Trouble is null ? AreTestsDue : Tests.IsDue)))
            {
                var end = Run.Value!.FinishedAt;
                await Tests.RunAsync(async ct => new OfRun<RunTests>(Same(await RunTestRules.ReadTestRunsAsync(_connection, Id, ct), end), end));
            }
        }

        // False when one of the two could not be read.
        async Task<bool> RunAndStagesAsync(bool isNew)
        {
            // Of a run whose stages are here, the run itself says first whether they can be others.
            var stages = isNew && (pulled || Stages.Value is null || _stagesOf is null) ? StagesAsync() : null;
            var isTogether = stages is not null;
            if (isNew && !await Run.RunAsync(FindAsync))
            {
                await (stages ?? Task.CompletedTask);
                return false;
            }

            if (stages is null && Run.Trouble is null && (Stages.Trouble is null ? isNew && _stagesOf != Run.Value?.FinishedAt : Stages.IsDue))
            {
                stages = StagesAsync();
            }

            await (stages ?? Task.CompletedTask);

            // It finished between the two answers: the stages are from before that. Once, whatever they say then.
            if (isTogether && !_isClosed && Run is { Trouble: null, Value.IsActive: false } && Stages.Trouble is null
                && (Stages.Value ?? []).Any(s => s.State is StageState.Running or StageState.Pending))
            {
                await StagesAsync();
            }

            if (_isClosed || Run.Trouble is not null || Stages.Trouble is not null)
            {
                return false;
            }

            _stagesOf = Run.Value?.FinishedAt;
            return true;
        }

        Task StagesAsync() => Stages.RunAsync(ct => LoadPipelineRuns.StagesAsync(_connection, Id, ct));
    }

    // Read once, of a run with two stages or more (StageLists keeps it); a failure says nothing. Not stopped when the page
    // closes: the one small answer is kept for the next time.
    private async Task DeclaredAsync()
    {
        // Once for the stages as read: after a failure it is asked again when they are read again.
        if (_declared is not null || _held is not null || Shown is not { Stages: { } stages } run || !StageGraph.CanHave(stages) || ReferenceEquals(_askedFor, stages))
        {
            return;
        }

        _askedFor = stages;

        var lists = StageLists.For(_connection);
        if (!lists.IsKnown(Id, out var declared))
        {
            declared = await lists.ReadAsync(Id, !run.IsActive, CancellationToken.None);
        }

        if (declared is null || _isClosed)
        {
            return;
        }

        if (_touched)
        {
            _held = declared;
            return;
        }

        _declared = declared;
        OnChanged();
    }

    private void Release()
    {
        _touched = false;
        if (_held is { } held)
        {
            _held = null;
            _declared = held;
            OnChanged();
        }
    }

    // The same numbers again are the ones from before, so that what was read for them is not read again.
    private RunTests Same(RunTests read, DateTimeOffset? end) =>
        Tests.Value is { } before && before.End == end && before.Value.RunsCut == read.RunsCut && before.Value.Runs.SequenceEqual(read.Runs) ? before.Value : read;

    private async Task<PipelineRunSnapshot> FindAsync(CancellationToken cancellationToken) =>
        (await _connection.Builds.ListRunsByIdAsync(_connection.Project, [Id], cancellationToken)).FirstOrDefault(b => b.Id == Id) is { } build
            ? LoadPipelineRuns.Map(build)
            : throw new AdoApiException(AdoErrorKind.NotFound, "No run has this id.");
}
