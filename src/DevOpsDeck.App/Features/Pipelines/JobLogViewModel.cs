using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The open job of the selected run, in the run pane: its steps, and the selected step's log read on demand (one
/// <see cref="SelectionLoad"/>: a new step, job or run stops the read before it). The log is read and parsed off the UI
/// thread, kept in memory only while the job is open (closing it, or selecting another run, drops it), and never written
/// to the app log or the snapshot cache. A step still running is read again whenever the run's timeline is read again
/// while its log is shown (one request each time; nothing is read while no log is shown). Refresh reads the run's timeline
/// and then the shown step's log, whatever its state.
/// </summary>
public sealed partial class JobLogViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// What one read keeps: the last 100,000 lines of a log, at most 16 MB of them, each cut at 4,000 characters; it
    /// reads at most 32 MB of a log before asking for its line count and reading only its tail.
    /// </summary>
    public static readonly TextTailLimits Limits = new(MaxLines: 100_000, MaxKeptBytes: 16L * 1024 * 1024, MaxLineChars: 4_000, MaxDownloadBytes: 32L * 1024 * 1024);

    private readonly IPipelineDetailHost _host;
    private object? _refreshAsk;
    private DateTimeOffset? _readAt;

    /// <summary>How soon a still-running step's log is read again by a timeline read (two arriving together read it once).</summary>
    public static readonly TimeSpan StillRunningReread = TimeSpan.FromSeconds(5);
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly ITextClipboard _clipboard;
    private readonly SettingsStore? _settings;
    private IReadOnlyList<StageRow> _stages = [];
    private int _runId;
    private Guid? _readStep;
    private bool _readAfterTimeline;

    public JobLogViewModel(IPipelineDetailHost host, ActionPipeline actions, IUrlLauncher launcher, ITextClipboard clipboard, SettingsStore? settings = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _settings = settings;
        Steps = new LinkCursor(OpenRowAsync);
        Steps.PropertyChanged += OnCursorChanged;
        Log.PropertyChanged += (_, _) => Changed();
    }

    /// <summary>The open job; null while the pane shows the run's stages.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand), nameof(RefreshCommand), nameof(OpenInBrowserCommand))]
    public partial JobRow? Job { get; private set; }

    /// <summary>
    /// The steps column's rows walked by j/k (the link cursor): the run's other jobs, and the open job's steps under it.
    /// Enter shows a step's log, or opens another job at the step it opens at.
    /// </summary>
    public LinkCursor Steps { get; }

    /// <summary>The open job's steps.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepCount), nameof(StepsHeader))]
    public partial IReadOnlyList<StepRow> StepRows { get; private set; } = [];

    /// <summary>
    /// What the steps column lists, in order: with more than one stage each stage's name (<see cref="LogStageRow"/>) above
    /// its jobs; every job of the run (<see cref="LogJobRow"/>), the open one with its steps (<see cref="StepRow"/>) under it.
    /// Updated in place by key (<see cref="KeyedListDiffer"/>): a refresh, or another job opened, keeps each row that stays,
    /// so its focus and the column's scroll stay too (a review finding: the column was rebuilt on every refresh).
    /// </summary>
    public ObservableCollection<object> Outline { get; } = [];

    /// <summary>How many steps the open job has.</summary>
    public int StepCount => StepRows.Count;

    /// <summary>
    /// The steps list's heading: <c>6 steps · step 4 shown</c> (which step's log shows, so a list cut short says there is
    /// more), <c>6 steps</c> while none shows, <c>No steps recorded</c> for a job without any.
    /// </summary>
    public string StepsHeader => StepCount == 0 ? "No steps recorded"
        : Step is { } step && StepRows.ToList().IndexOf(step) is var at and >= 0 ? $"{WordText.Count(StepCount, "step")} · step {at + 1} shown"
        : WordText.Count(StepCount, "step");

    /// <summary>
    /// Above the log (narrow), the list shows its first rows and a cut-off one (<c>Size.LogSteps.Max</c>) until grown:
    /// then it takes up to <c>Size.LogSteps.Grown</c>. Kept while the pane lives.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleStepsText), nameof(ShowsStepsToggle))]
    public partial bool IsStepsGrown { get; set; }

    /// <summary>The grow button: <c>Show more</c> or <c>Show fewer</c>.</summary>
    public string ToggleStepsText => IsStepsGrown ? "Show fewer" : "Show more";

    /// <summary>
    /// Whether the list above the log cuts rows off (the view sets it from its scroll extent): the one measure Show more
    /// goes by, whatever the rows are (a review finding: it went by the column's row count while the heading counted steps).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsStepsToggle))]
    public partial bool StepsOverflow { get; set; }

    /// <summary>Show more shows: the steps are above the log and cut rows off, or were grown (Show fewer).</summary>
    public bool ShowsStepsToggle => !IsStepsBeside && (IsStepsGrown || StepsOverflow);

    /// <summary>The sizes the steps column works with (the view sets them from the tokens).</summary>
    [ObservableProperty]
    public partial LogStepsLimits StepsLimits { get; set; } = LogStepsLimits.Standard;

    /// <summary>
    /// The run pane's width (the view sets it while measuring, so the first frame is laid out for it), for
    /// <see cref="Column"/>; NaN until then: the steps start above the log.
    /// </summary>
    [ObservableProperty]
    public partial double PaneWidth { get; set; } = double.NaN;

    /// <summary>Where the steps go: a column beside the log (wide) or above it (narrow).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStepsBeside), nameof(ShowsStepsToggle))]
    public partial LogStepsColumn Column { get; private set; } = JobLogLayout.Compute(double.NaN, null, LogStepsLimits.Standard);

    /// <summary>The steps are a column beside the log.</summary>
    public bool IsStepsBeside => Column.Beside;

    /// <summary>Raised when F moves the keyboard between the steps column and the log's lines (true: into the column).</summary>
    public event EventHandler? FocusSwitchRequested;

    /// <summary>Asks the view to move the keyboard between the steps and the log (F).</summary>
    public void RequestFocusSwitch() => FocusSwitchRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>A drag of the divider between the steps and the log: saved for every run pane.</summary>
    public void SaveStepsWidth(double width)
    {
        _settings?.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { LogStepsWidth = Math.Round(width) } });
        UpdateColumn();
    }

    /// <summary>Opens another job of the run from the steps column (a click on its row), at the step it opens at.</summary>
    [RelayCommand]
    public Task OpenOutlineJob(LogJobRow job) =>
        Steps.Items.FirstOrDefault(i => ReferenceEquals(i.Value, job)) is { } item ? Steps.OpenAsync(item) : Task.CompletedTask;

    /// <summary>Grows or shrinks the steps list above the log.</summary>
    [RelayCommand]
    public void ToggleSteps() => IsStepsGrown = !IsStepsGrown;

    partial void OnPaneWidthChanged(double value) => UpdateColumn();

    partial void OnStepsLimitsChanged(LogStepsLimits value) => UpdateColumn();

    private void UpdateColumn() =>
        Column = JobLogLayout.Compute(PaneWidth, _settings?.Current.PipelineRunOptions.LogStepsWidth, StepsLimits);

    /// <summary>The step whose log shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepsHeader))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(OpenInBrowserCommand))]
    public partial StepRow? Step { get; private set; }

    /// <summary>The step's log, parsed; null before it is read or for a step without one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyAllCommand))]
    public partial LogDocument? Document { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatedText))]
    [NotifyPropertyChangedFor(nameof(UpdatedToolTip))]
    public partial DateTimeOffset? FetchedAt { get; private set; }

    public string UpdatedText => FetchedAt is { } at ? $"Read {at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}" : string.Empty;

    public string? UpdatedToolTip => FetchedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);


    /// <summary>Where a newly read log starts: at its first error for a failed step, at its end for a running one.</summary>
    [ObservableProperty]
    public partial LogStart Start { get; private set; }

    /// <summary>What was left out of the log (the cap keeps its tail) and how to get the rest; null when nothing was.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>Whether the times show before the lines (the log view's toggle; kept while the pane lives).</summary>
    [ObservableProperty]
    public partial bool ShowTimes { get; set; } = true;

    /// <summary>The log view's find box.</summary>
    [ObservableProperty]
    public partial string? SearchText { get; set; }

    /// <summary>The selected step's log being read, and why it could not be.</summary>
    public SelectionLoad Log { get; } = new();

    /// <summary>The read started last, for tests and screenshots.</summary>
    public Task Loaded => Log.Loaded;

    public bool IsOpen => Job is not null;

    public bool IsLoading => Log.IsLoading;

    /// <summary>
    /// Whether the open job can still change: it (or its shown step) is running, or it has not finished while its run is
    /// still in progress (queued or waiting for an agent). What a run pane beside follows by reading the run's timeline
    /// again (<see cref="PipelineRunItemTab"/>); the pages' lists read it on their own refresh.
    /// </summary>
    public bool IsRunning => Job is { } job
        && (job.Job.State == StageState.Running
            || Step?.Step.State == StageState.Running
            || (job.Job.State != StageState.Completed && RunIsActive?.Invoke() == true));

    /// <summary>Whether the open job's run has not finished (set by the run pane); null: only a running job counts.</summary>
    public Func<bool>? RunIsActive { get; set; }

    /// <summary>
    /// Reads the run's timeline again (set by the run pane) and tells the given callback once how it ended: Refresh asks
    /// it first, and the shown step's log follows. Null: Refresh reads the log alone.
    /// </summary>
    public Action<Action<SelectionLoadEnd>>? ReadTimeline { get; set; }

    /// <summary>Whether a Refresh is in flight (its timeline read not ended yet): another press waits for it.</summary>
    public bool IsRefreshing => _refreshAsk is not null;

    /// <summary>The run's state changed (a refresh of its row): whether the job can still change may have too.</summary>
    public void RunStateChanged() => OnPropertyChanged(nameof(IsRunning));

    public string? Error => Log.Error;

    /// <summary>The line in place of the log: the step has none (it did not run, or was skipped), or nothing is selected.</summary>
    public string? NoLogText => Job is null || Log.IsLoading || Log.Error is not null || Document is not null ? null
        : Step is null && Job.Job.Steps.Count == 0 ? NoStepsText(Job.Job)
        : Step is null ? "Select a step to see its log."
        : Step.Step.State == StageState.Pending ? $"{Step.Name} has not started, so it has no log yet."
        : Step.Step.State == StageState.Running ? RunningText(Step.Step, _host.Now)
        : $"{Step.Name} has no log: {PipelineRunRules.JobStateText(Step.Step.State, Step.Step.Result)}, nothing was written.";

    /// <summary>
    /// The line for a running step without a log. Azure DevOps documents that the agent sends a step's output as a live
    /// feed while it runs and uploads it as the step's log when the step ends (Pipeline runs, "Result reporting and
    /// collection"): the documented log call has nothing for it until then, so the line says so rather than "nothing was
    /// written" (a step running for minutes said that).
    /// </summary>
    public static string RunningText(StepSnapshot step, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(step);
        var started = step.StartTime is { } start
            ? TimeText.Age(start, now) is "now" ? $"; {step.Name} started just now" : $"; {step.Name} started {TimeText.Age(start, now)} ago"
            : string.Empty;
        return $"Azure DevOps gives a step's log when the step has finished{started}.";
    }

    /// <summary>
    /// The line for a job without steps: one that has not started or did not run says so (a review finding: it read as
    /// if the steps were only missing from the timeline); else Open in browser shows its log.
    /// </summary>
    public static string NoStepsText(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.State == StageState.Pending ? $"{job.Name} has not started, so it has no steps or log yet."
            : job.Result is StageResult.Skipped or StageResult.Canceled && job.StartTime is null
                ? $"{job.Name} did not run ({PipelineRunRules.JobStateText(job.State, job.Result)}), so it has no steps or log."
            : "The run's timeline records no step of this job; Open in browser shows its log.";
    }

    /// <summary>
    /// The header above the steps: <c>Integration tests › Search API tests</c>; the job's name alone under the implicit
    /// stage (a run whose YAML has no stages).
    /// </summary>
    public string Title => Job is not { } job ? string.Empty
        : job.StageName.Length == 0 ? job.Name
        : $"{job.StageName} › {job.Name}";

    /// <summary>The loading line: <c>Loading the log of Run tests…</c>.</summary>
    public string LoadingText => Step is { } step ? $"Loading the log of {step.Name}…" : "Loading the log…";

    /// <summary>
    /// Opens <paramref name="job"/> of run <paramref name="runId"/> at <paramref name="step"/>, else at the step it opens at
    /// (<see cref="PipelineRunRules.OpeningStep"/>: its first failed step), and reads that step's log. The run's
    /// <paramref name="stages"/> give the steps column its other jobs (none given: the open job alone).
    /// </summary>
    public void Open(int runId, JobRow job, StepSnapshot? step = null, IReadOnlyList<StageRow>? stages = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        Stop();
        _runId = runId;
        _stages = stages ?? _stages;
        Job = job;
        ShowSteps(job.Job, keep: false);
        var opening = step ?? PipelineRunRules.OpeningStep(job.Job);
        if (opening is not null && Steps.Items.FirstOrDefault(i => i.Value is StepRow s && s.Step.Id == opening.Id) is { } item)
        {
            _ = Steps.OpenAsync(item);
        }

        Changed();
    }

    /// <summary>Raised when the palette asks to find in the log: the view puts the keyboard in the find box.</summary>
    public event EventHandler? FindRequested;

    /// <summary>Asks the view to focus the log's find box.</summary>
    public void RequestFind() => FindRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Shows <paramref name="step"/>'s log (a click on its row).</summary>
    [RelayCommand]
    public Task ShowStepRow(StepRow step) =>
        Steps.Items.FirstOrDefault(i => ReferenceEquals(i.Value, step)) is { } item ? Steps.OpenAsync(item) : Task.CompletedTask;

    /// <summary>Shows the step named <paramref name="nameOrNumber"/> (its name, ignoring case, or its place from 1); false when the job has none.</summary>
    public bool OpenStep(string nameOrNumber)
    {
        ArgumentNullException.ThrowIfNull(nameOrNumber);
        var items = Steps.Items.Where(i => i.Value is StepRow).ToList();
        var item = int.TryParse(nameOrNumber, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= items.Count
            ? items[number - 1]
            : items.FirstOrDefault(i => string.Equals(((StepRow)i.Value).Name, nameOrNumber.Trim(), StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return false;
        }

        _ = Steps.OpenAsync(item);
        return true;
    }

    /// <summary>
    /// The run's list refreshed: the open job's steps take their new states, and a log still being written (or that just
    /// finished, or just got its log) is read again, keeping the view's place. A job the run no longer has closes.
    /// </summary>
    public void Update(IReadOnlyList<StageRow> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        if (Job is not { } open)
        {
            return;
        }

        var job = AllJobs(stages).FirstOrDefault(j => j.Job.Id == open.Job.Id);
        if (job is null)
        {
            Close();
            return;
        }

        _stages = stages;
        var before = Step?.Step;
        Job = job;
        ShowSteps(job.Job, keep: true);
        var now = Step?.Step;
        // A step still running is read again on each timeline read, but not twice within StillRunningReread: F5 refreshes
        // the page's lists and the open job together, and both timelines arriving read the log once.
        var changed = before is not null && now is not null && (before.State != now.State || before.LogId != now.LogId);
        var stillRunning = before is { State: StageState.Running } && !changed
            && (_readAt is not { } last || _host.Now - last >= StillRunningReread);
        if (before is not null && now is not null
            && ((_readAfterTimeline && now.LogId is not null) || (!Log.IsLoading && (changed || stillRunning))))
        {
            _readAfterTimeline = false;
            Read(Step!, fresh: false);
        }

        Changed();
    }

    // The run's timeline asked by Refresh ended. Read (or failed): the shown step's log is read again if the timeline did
    // not already lead to it (its stages unchanged, or the read failed: as Refresh did before it read the timeline).
    // Stopped (another selection, the job closed): nothing more; what stopped it decides.
    private void RefreshEnded(object ask, SelectionLoadEnd end)
    {
        if (!ReferenceEquals(ask, _refreshAsk))
        {
            return;
        }

        _refreshAsk = null;
        var read = _readAfterTimeline;
        _readAfterTimeline = false;
        if (read && end != SelectionLoadEnd.Stopped && IsOpen && Step is { HasLog: true } step)
        {
            Read(step, fresh: false);
        }

        Changed();
    }

    /// <summary>Closes the job: back to the run's stages; the log is dropped.</summary>
    [RelayCommand(CanExecute = nameof(IsOpen))]
    public void Close()
    {
        Stop();
        _readAfterTimeline = false;
        _refreshAsk = null;
        Job = null;
        Steps.Reset([]);
        StepRows = [];
        Outline.Clear();
        Changed();
    }

    /// <summary>
    /// Reads the open job again: the run's timeline (the steps' states and times, a log that appeared), then the shown
    /// step's log, keeping the selected step, the view's place and the find box. Also for a step without a log yet: it may
    /// have finished since.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsOpen))]
    public void Refresh()
    {
        if (!IsOpen)
        {
            return;
        }

        if (ReadTimeline is { } read)
        {
            // A press while the last one is still reading (F5 held down) waits for it, instead of starting it again.
            if (_refreshAsk is not null)
            {
                return;
            }

            var ask = new object();
            _refreshAsk = ask;
            _readAfterTimeline = true;
            read(end => RefreshEnded(ask, end));
            return;
        }

        if (Step is { HasLog: true } step)
        {
            Read(step, fresh: false);
        }
    }

    /// <summary>Copies every line of the log (through the action pipeline: a toast says how many lines).</summary>
    [RelayCommand(CanExecute = nameof(HasDocument))]
    public void CopyAll()
    {
        if (Document is not { } document || Step is not { } step)
        {
            return;
        }

        var count = document.Lines.Count(l => l.Kind != LogLineKind.EndGroup);
        var lines = count.ToString("N0", CultureInfo.InvariantCulture);
        _ = _actions.RunAsync(ActionRequest.Copy($"the log of {step.Name}", document.AllText(ShowTimes), $"Copied {lines} lines of {step.Name}", _clipboard.SetTextAsync));
    }

    /// <summary>Opens the shown step's log (else the job's) on the run's results page.</summary>
    [RelayCommand(CanExecute = nameof(IsOpen))]
    public void OpenInBrowser()
    {
        if (Job is not { } job)
        {
            return;
        }

        var url = PipelineRunRules.StepLogUrl(_host.Connection, _runId, job.Job.Id, Step?.Step.Id);
        _ = _actions.RunAsync(ActionRequest.OpenInBrowser(Step is { } step ? $"the log of {step.Name}" : $"the log of {job.Name}", "the run's results", url, _launcher.OpenAsync));
    }

    public void Dispose()
    {
        Stop();
        Steps.PropertyChanged -= OnCursorChanged;
    }

    private bool HasDocument => Document is not null;

    // The run's jobs in the pane's order: each stage's listed jobs, then its folded ones.
    private static IEnumerable<JobRow> AllJobs(IReadOnlyList<StageRow> stages) =>
        stages.SelectMany(s => s.Jobs.Concat(s.MoreJobs?.Jobs ?? []));

    private void ShowSteps(JobSnapshot job, bool keep)
    {
        var selected = Step?.Step.Id;
        var now = _host.Now;
        // Stage names only with more than one stage; never for the implicit one (a run whose YAML has no stages, #83).
        var grouped = _stages.Count(s => !s.IsImplicit && (s.Jobs.Count > 0 || s.MoreJobs is not null)) > 1;
        var rows = job.Steps.Select(s => new StepRow(s, now, grouped)).ToList();

        // The column: every stage's jobs (named by stage when there are several), the open job with its steps under it.
        var outline = new List<object>();
        var openFound = false;
        for (var index = 0; index < _stages.Count; index++)
        {
            var stage = _stages[index];
            var jobs = stage.Jobs.Concat(stage.MoreJobs?.Jobs ?? []).ToList();
            if (jobs.Count == 0)
            {
                continue;
            }

            if (grouped && !stage.IsImplicit)
            {
                outline.Add(new LogStageRow(string.Create(CultureInfo.InvariantCulture, $"stage:{index}:{stage.Name}"), stage.Name));
            }

            foreach (var other in jobs)
            {
                var isOpen = other.Job.Id == job.Id;
                outline.Add(new LogJobRow(isOpen ? Job! : other, isOpen, grouped));
                if (isOpen)
                {
                    openFound = true;
                    outline.AddRange(rows);
                }
            }
        }

        if (!openFound)
        {
            outline.Insert(0, new LogJobRow(Job!, true, nested: false));
            outline.InsertRange(1, rows);
        }

        // In place by key: a row that stays keeps its object (and so its container, focus and the scroll).
        KeyedListDiffer.Apply(Outline, outline, KeyOf, KeyOf, o => o, (existing, fresh) =>
        {
            switch (existing, fresh)
            {
                case (StepRow step, StepRow next):
                    step.Update(next.Step, now, next.IsNested);
                    break;
                case (LogJobRow other, LogJobRow next):
                    other.Update(next.Job, next.IsOpen, next.IsNested);
                    break;
            }
        });

        var shown = Outline.OfType<StepRow>().ToList();
        Steps.Reset(
            Outline.Where(o => o is StepRow or LogJobRow { IsOpen: false }),
            keep,
            (a, b) => ((ICursorRow)a).Key == ((ICursorRow)b).Key);
        StepRows = shown;
        var step = keep && selected is { } id ? shown.FirstOrDefault(r => r.Step.Id == id) : null;
        foreach (var row in shown.Where(r => r.IsSelected && !ReferenceEquals(r, step)))
        {
            row.IsSelected = false;
        }

        Step = step;
        Step?.IsSelected = true;
        MarkOpenJob();
        MarkCursor();
    }

    // The column keeps one highlighted row: the shown step, else the open job.
    private void MarkOpenJob()
    {
        foreach (var row in Outline.OfType<LogJobRow>())
        {
            row.IsMarked = row.IsOpen && Step is null;
        }
    }

    // A column row's key: a stage's place and name, a job's id, a step's id.
    private static string KeyOf(object row) => row switch
    {
        LogStageRow stage => stage.Key,
        ICursorRow cursorRow => cursorRow.Key,
        _ => throw new ArgumentException("Not a row of the steps column.", nameof(row)),
    };

    private Task OpenRowAsync(object row)
    {
        switch (row)
        {
            case StepRow step:
                ShowStep(step);
                break;
            case LogJobRow { IsOpen: false } other:
                Open(_runId, other.Job);
                break;
        }

        return Task.CompletedTask;
    }

    private void ShowStep(StepRow step)
    {
        if (Step is { } before)
        {
            before.IsSelected = false;
        }

        Step = step;
        step.IsSelected = true;
        MarkOpenJob();
        if (_readStep != step.Step.Id || Document is null)
        {
            Read(step, fresh: true);
        }

        Changed();
    }

    private void Read(StepRow step, bool fresh)
    {
        if (fresh)
        {
            Log.Stop();
            Document = null;
            FetchedAt = null;
            Note = null;
            Start = step.Step.Result == StageResult.Failed ? LogStart.FirstError
                : step.Step.State == StageState.Running ? LogStart.End
                : LogStart.Top;
        }

        _readStep = step.Step.Id;
        _readAt = _host.Now;
        if (step.Step.LogId is not { } logId)
        {
            Log.Stop();
            Document = null;
            FetchedAt = null;
            Changed();
            return;
        }

        var connection = _host.Connection;
        var runId = _runId;
        var key = step.Key;
        Log.Start(
            ct => ReadAsync(connection.Builds, connection.Project, runId, logId, key, ct),
            read =>
            {
                Note = NoteFor(read.Tail);
                Document = read.Document;
                FetchedAt = _host.Now;
                Changed();
            },
            $"Could not load the log of {step.Name}");
        Changed();
    }

    /// <summary>Reads a log's tail and parses it on the thread pool.</summary>
    internal static async Task<LogRead> ReadAsync(BuildClient builds, string project, int runId, int logId, string key, CancellationToken cancellationToken)
    {
        var tail = await builds.GetLogTailAsync(project, runId, logId, Limits, cancellationToken);
        var document = await Task.Run(() => LogParser.Parse(key, tail.Lines, tail.FirstLine), cancellationToken);
        return new LogRead(tail, document);
    }

    /// <summary>
    /// What a read left out, in words: <c>The first 12,345 lines are not shown: …</c>; null when it kept the whole log.
    /// </summary>
    public static string? NoteFor(TextTail tail)
    {
        ArgumentNullException.ThrowIfNull(tail);
        var parts = new List<string>();
        if (tail.ReachedDownloadCap)
        {
            parts.Add($"The log is longer than the {Limits.MaxDownloadBytes / (1024 * 1024)} MB the app reads, so only part of it is shown.");
        }
        else if (tail.LeftOut > 0)
        {
            parts.Add($"The first {tail.LeftOut.ToString("N0", CultureInfo.InvariantCulture)} lines are not shown: the app keeps the last "
                + $"{Limits.MaxLines.ToString("N0", CultureInfo.InvariantCulture)} lines ({Limits.MaxKeptBytes / (1024 * 1024)} MB) of a log.");
        }

        if (tail.CutLines > 0)
        {
            parts.Add($"{tail.CutLines.ToString("N0", CultureInfo.InvariantCulture)} lines longer than "
                + $"{Limits.MaxLineChars.ToString("N0", CultureInfo.InvariantCulture)} characters are cut.");
        }

        return parts.Count == 0 ? null : string.Join(" ", parts) + " Open in browser shows the whole log.";
    }

    private void Stop()
    {
        Log.Stop();
        Document = null;
        FetchedAt = null;
        Note = null;
        Step = null;
        _readStep = null;
    }

    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LinkCursor.Current) or nameof(LinkCursor.Items))
        {
            MarkCursor();
        }
    }

    private void MarkCursor()
    {
        foreach (var item in Steps.Items)
        {
            ((ICursorRow)item.Value).IsCursor = ReferenceEquals(item, Steps.Current);
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(NoLogText));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(LoadingText));
        OnPropertyChanged(nameof(StepsHeader));
        OnPropertyChanged(nameof(ShowsStepsToggle));
        OnPropertyChanged(nameof(IsRunning));
        RefreshCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>One read of a log: what the transport kept, and the parsed lines.</summary>
public sealed record LogRead(TextTail Tail, LogDocument Document);
