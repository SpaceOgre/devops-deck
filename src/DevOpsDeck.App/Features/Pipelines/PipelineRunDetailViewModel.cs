using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The selected pipeline run and what can be done with it: part of the slice's public contract (the home page shows
/// <see cref="PipelineRunDetailView"/>). A run whose timeline the list did not read loads it when selected. Every write
/// goes through the app's <see cref="ActionPipeline"/>; an action that does not apply is disabled with its reason.
/// </summary>
public sealed partial class PipelineRunDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    private readonly IPipelineDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly ITextClipboard _clipboard;
    private readonly BoundActions<PipelineRunSnapshot> _bound;
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Func<ActiveConnection?> _current;
    private readonly RunNewStarter _runNew;
    private readonly RerunStarter _rerun;
    private Task _preparing = Task.CompletedTask;

    public PipelineRunDetailViewModel(
        IPipelineDetailHost lists,
        ActionPipeline actions,
        IUrlLauncher launcher,
        ITextClipboard clipboard,
        Func<IReadOnlyList<PipelineRunRowViewModel>> rows,
        SettingsStore? settings = null,
        Func<ActiveConnection?>? currentConnection = null)
    {
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _current = currentConnection ?? (() => _lists.Connection);
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _runNew = new RunNewStarter(() => new RunNewContext(_lists.Connection, _actions, _launcher, () => _lists.Opener, _current, null));
        _runNew.PropertyChanged += (_, _) => OnPropertyChanged(nameof(RunNewPreparing));
        _rerun = new RerunStarter(() => _lists.Connection, _actions, () => DeployTargets);
        _rerun.PropertyChanged += (_, _) => OnPropertyChanged(nameof(RerunPreparing));
        Selection = new RowSelection<PipelineRunRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;
        Timeline.PropertyChanged += (_, _) => Refresh();
        JobLog = new JobLogViewModel(lists, actions, launcher, clipboard, settings) { ReadTimeline = ended => ReadTimelineAgain(ended), RunIsActive = () => IsActive };
        JobLog.PropertyChanged += OnJobLogChanged;
        Jobs = new LinkCursor(OpenCursorRowAsync, OpenCursorRowInBrowserAsync) { FoldLink = FoldCoverage };
        Tests = new RunTestsViewModel(() => _lists.Connection);
        Tests.FailedTestsChanged += (_, _) => ShowJobs(keep: true);
        Tests.CoverageRowsChanged += (_, _) => KeepCoverageCursor();
        Jobs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LinkCursor.Current) or nameof(LinkCursor.Items))
            {
                MarkCursor();
            }
        };

        // StartAction (palette, keys, --action) reads them.
        _bound = new BoundActions<PipelineRunSnapshot>(actions, () => Selected?.Snapshot, Selection.Claim);
        RerunFailedJobsAction = _bound.Add(PipelineActions.RerunFailedJobs, RerunFailedJobs.Check, PrepareRerun);
        CancelAction = _bound.Add(PipelineActions.Cancel, CancelPipelineRun.Check, run => CancelPipelineRun.Create(_lists.Connection, run, RefreshAfterSend));
        RunNewAction = _bound.Add(
            PipelineActions.RunNew,
            run => RunPipeline.Check(run, _lists.Connection.Profile),
            run => PrepareRunNew(run.PipelineId, run.Pipeline, run.SourceBranch, RefreshAfterRunNew));
        OpenAction = _bound.Add(PipelineActions.Open, null, run => OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher));
        CopyIdAction = _bound.Add(PipelineActions.CopyId, null, run => CopyPipelineRun.Id(run, _clipboard));
        CopyLinkAction = _bound.Add(PipelineActions.CopyLink, null, run => CopyPipelineRun.Link(_lists.Connection, run, _clipboard));
    }

    /// <summary>The selection, moved by j/k and kept when the lists change.</summary>
    public RowSelection<PipelineRunRowViewModel> Selection { get; }

    /// <summary>The selected row.</summary>
    public PipelineRunRowViewModel? Selected
    {
        get => Selection.Selected;
        set => Selection.Selected = value;
    }

    public bool HasSelection => Selection.HasSelection;

    /// <summary>The selected run's timeline, read when the list could not (its loading and error lines).</summary>
    public SelectionLoad Timeline { get; } = new();

    /// <summary>
    /// The timeline load started by selecting a run without one and the job log being read: what a run tab's idle waits
    /// for (a check opened from a pull request goes to its failed job then, never waiting for the tests or coverage).
    /// </summary>
    internal Task TimelineLoaded => Task.WhenAll(Timeline.Loaded, JobLog.Loaded);

    /// <summary>
    /// Everything the pane reads for the selected run, its tests and coverage too: what a page's <c>WhenLoadedAsync</c>
    /// waits for, for tests and screenshots.
    /// </summary>
    internal Task AllLoaded => Task.WhenAll(TimelineLoaded, Tests.Loaded, PullRequestRead.Loaded);

    /// <summary>The read of the validated pull request's title and state.</summary>
    internal Shared.Lists.SelectionLoad PullRequestRead { get; } = new();

    /// <summary>The open job and its step's log; while one is open the pane shows it instead of the stages.</summary>
    public JobLogViewModel JobLog { get; }

    /// <summary>The run's Tests and Coverage sections, read on demand for the selected run.</summary>
    public RunTestsViewModel Tests { get; }

    /// <summary>
    /// Whether the keyboard is in this pane (the page's detail pane, or the side pane for a run beside): Ctrl+C then copies
    /// the name of the failed test under the cursor instead of the run's id. Null: never (a pane built alone).
    /// </summary>
    public Func<bool>? IsPaneFocused { get; set; }

    /// <summary>
    /// The tab shown: Stages, Tests or Coverage. Each run shows the tab it was left on (<see cref="PaneMemory"/>), Stages
    /// the first time; a refresh or a poll never changes it. While a job's log is open it takes the whole pane, and Esc
    /// comes back to this tab.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStagesTab), nameof(IsTestsTab), nameof(IsCoverageTab))]
    public partial RunPaneTab Tab { get; private set; }

    public bool IsStagesTab => Tab == RunPaneTab.Stages;

    public bool IsTestsTab => Tab == RunPaneTab.Tests;

    public bool IsCoverageTab => Tab == RunPaneTab.Coverage;

    /// <summary>Where the pane was left on each run looked at: its tab and each tab's scroll offset.</summary>
    public RunPaneMemory PaneMemory { get; } = new();

    partial void OnTabChanged(RunPaneTab value) => ShowJobs(keep: true);

    /// <summary>
    /// Shows <paramref name="tab"/> for the selected run and remembers it (a click, the keys 1–3, <c>tab:tests</c>); closes
    /// an open job's log first.
    /// </summary>
    public void ShowTab(RunPaneTab tab) => ShowTab(tab, remember: true);

    // A tab shown; remembered for the run unless it is show-tests' (kept only once the run's tests are seen to fail).
    private void ShowTab(RunPaneTab tab, bool remember)
    {
        JobLog.Close();
        Tab = tab;
        if (remember && Selected is { } row)
        {
            PaneMemory.SetTab(row.Id, tab);
        }
    }

    /// <summary>A tab clicked: <c>stages</c>, <c>tests</c> or <c>coverage</c>.</summary>
    [RelayCommand]
    public void SelectTab(string? name)
    {
        if (name is not null && RunPaneTabs.TryParseAction(RunPaneTabs.ActionPrefix + name, out var tab))
        {
            ShowTab(tab);
        }
    }

    /// <summary>
    /// The view scrolls the Tests tab to the failed tests (a failed check opened from a pull request, <c>show-tests</c>),
    /// once the test results are read (never waiting for the coverage).
    /// </summary>
    public event EventHandler? TestsRequested;

    // Raised once the test results being read are in (or at once), if the same run is still selected.
    private async Task ShowTestsWhenReadAsync(PipelineRunRowViewModel? run)
    {
        await Tests.TestsLoad.Loaded;
        if (ReferenceEquals(run, Selected) && Tab == RunPaneTab.Tests)
        {
            // The rule is a failed check with failed tests: the run keeps the Tests tab only when they did fail.
            if (run is not null && Tests.HasFailedTests)
            {
                PaneMemory.SetTab(run.Id, RunPaneTab.Tests);
            }

            TestsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The stages' jobs and their collapsed lines, in order: the pane's link cursor while no job is open.</summary>
    public LinkCursor Jobs { get; }

    /// <summary>
    /// The pane's links for the key router: the open job's steps while a job is open, else the stages' jobs (j/k move,
    /// Enter opens a job or a collapsed line).
    /// </summary>
    public IPaneLinks Links => JobLog.IsOpen ? JobLog.Steps : Jobs;

    /// <summary>The pane shows a job's log (not the stages).</summary>
    public bool IsLogOpen => JobLog.IsOpen;

    /// <summary>Opens a job (a click on its row).</summary>
    [RelayCommand]
    private Task OpenJob(JobRow job) => OpenRowAsync(job);

    /// <summary>Opens or closes a stage's collapsed jobs (a click on its line).</summary>
    [RelayCommand]
    private Task ToggleMoreJobs(MoreJobsRow more) => OpenRowAsync(more);

    /// <summary>The selected run's timeline is being read.</summary>
    public bool IsLoadingTimeline => Timeline.IsLoading;

    /// <summary>Why the selected run's timeline could not be read.</summary>
    public string? TimelineError => Timeline.Error;

    /// <summary>The stages section's text when it has no rows (and nothing is loading): none, or not loaded.</summary>
    public string? NoStagesText => Selected is { } row && row.Stages.Count == 0 && !IsLoadingTimeline && TimelineError is null
        ? row.HasTimeline ? "The timeline has no stages yet." : "The stages are not loaded."
        : null;

    /// <summary>Reruns the failed jobs (or retries a stage a check stopped); its button takes its wording from <see cref="RerunAction"/>.</summary>
    public BoundAction RerunFailedJobsAction { get; }

    /// <summary>Cancels the run while it is queued, running or postponed.</summary>
    public BoundAction CancelAction { get; }

    /// <summary>Run new…: the run's pipeline again, at a branch (a dialog; the profile's deploy pipelines are refused).</summary>
    public BoundAction RunNewAction { get; }

    public BoundAction OpenAction { get; }

    /// <summary>Copies the selected row's id (Ctrl+C with no text selected).</summary>
    public BoundAction CopyIdAction { get; }

    /// <summary>Copies the link to the selected row (Ctrl+Shift+C).</summary>
    public BoundAction CopyLinkAction { get; }

    /// <summary>
    /// The rerun button's wording: "Retry stage" on a run a check stopped (it asks for the approval again), else
    /// "Rerun failed jobs". The same request either way.
    /// </summary>
    public ActionDescriptor RerunAction => RerunFailedJobs.Describe(Selected?.Snapshot);

    /// <summary>The R key's hint in a page's footer: "retry stage" or "rerun failed".</summary>
    public string RerunHint =>
        ReferenceEquals(RerunAction, PipelineActions.RetryStage) ? "retry stage"
        : ReferenceEquals(RerunAction, PipelineActions.RetryJobs) ? "retry jobs"
        : "rerun failed";

    /// <summary>Why the action the pane offers is disabled (Cancel while the run is active, else Rerun), or null.</summary>
    public string? UnavailableReason => IsActive ? CancelAction.UnavailableReason : RerunFailedJobsAction.UnavailableReason;

    /// <summary>Whether the run has not finished (the pane offers Cancel then, else Rerun failed jobs).</summary>
    public bool IsActive => Selected?.Snapshot?.IsActive == true;

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>
    /// Starts the action named <paramref name="name"/> on the selected run (a <see cref="PipelineActions"/> name). False
    /// when the name is unknown or the action does not apply.
    /// </summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.Equals(name, CopyActions.IdName, StringComparison.Ordinal) && IsPaneFocused?.Invoke() == true
            && RunTestsViewModel.NameOf(Jobs.Current?.Value) is { } testName)
        {
            CopyName(testName);
            return true;
        }

        if (string.Equals(name, CopyActions.IdName, StringComparison.Ordinal) && IsPaneFocused?.Invoke() == true
            && RunTestsViewModel.PathOf(Jobs.Current?.Value) is { } path)
        {
            CopyPath(path);
            return true;
        }

        if (string.Equals(name, SendToClaudeAction, StringComparison.OrdinalIgnoreCase))
        {
            SendToClaude();
            return Claude?.IsOpen == true;
        }

        return StartLogAction(name) ?? _bound.Start(name);
    }

    /// <summary>The <c>--action</c> and palette name that opens a job: <c>open-job</c> (the first failed job) or <c>open-job:Indexer tests</c>.</summary>
    public const string OpenJobAction = "open-job";

    /// <summary>
    /// <c>open-failed-job</c>: the run's first failed job, and nothing (false) when no job failed, so a cancelled run or a
    /// failure outside any job shows the run itself rather than a green job's log (a failed check opened from a pull request).
    /// </summary>
    public const string OpenFailedJobAction = "open-failed-job";

    /// <summary><c>open-step:Run tests</c> or <c>open-step:3</c>: shows a step of the open job.</summary>
    public const string OpenStepAction = "open-step";

    /// <summary>
    /// <c>show-tests</c>: closes an open job and shows the Tests tab, at the failed tests once they are read (a pull
    /// request's check whose tests failed opens its run here).
    /// </summary>
    public const string ShowTestsAction = "show-tests";

    /// <summary>
    /// <c>coverage-open:Sample.Shared</c>: opens the coverage tree's folder row shown with that name (and shows the
    /// Coverage tab); false when no closed folder of that name is shown.
    /// </summary>
    public const string CoverageOpenAction = "coverage-open";

    /// <summary><c>coverage-filter:text</c>: the coverage tree's filter box (and shows the Coverage tab).</summary>
    public const string CoverageFilterAction = "coverage-filter";

    /// <summary>Closes the open job (as Esc).</summary>
    public const string CloseLogAction = "close-log";

    /// <summary>Reads the shown log again.</summary>
    public const string RefreshLogAction = "refresh-log";

    /// <summary><c>find:text</c>: the log's find box.</summary>
    public const string FindAction = "find";

    /// <summary><c>log-times:off</c> or <c>log-times:on</c>.</summary>
    public const string LogTimesAction = "log-times";

    /// <summary>F while a job's log is open: the keyboard moves between the steps and the log's lines.</summary>
    public const string FocusLogStepsAction = "focus-log-steps";

    /// <summary>The footer's F hint: a job's log is open, so F moves between its steps and its lines.</summary>
    public bool ShowsStepsKey => JobLog.IsOpen;

    // Whether a log was open at the last change, so a job opened in place of another raises nothing.
    private bool _wasLogOpen;
    private TimelineRead? _timelineRead;

    /// <summary>
    /// What Esc does in the detail pane, for the footer: <c>stages</c> while a job's log is open (from the steps column or
    /// the log, it goes back to the run's stages first), else null (the footer's own: back to the list).
    /// </summary>
    public string? EscHint => JobLog.IsOpen ? "stages" : null;

    /// <summary>
    /// The run's keys as a side pane tab's footer names them (the page footers name the same): 1–3 for the tabs and R,
    /// and, while a job's log is open, R and F between its steps and its log.
    /// </summary>
    public IReadOnlyList<FooterKey> FooterKeys => !HasSelection ? []
        : ShowsStepsKey ? [new("R", RerunHint), new("F", "steps / log")]
        : JobLog.IsOpen ? [new("R", RerunHint)]
        : [new(TabsKeys, "tabs"), new("R", RerunHint)];

    /// <summary>The tab keys as the footers name them.</summary>
    public const string TabsKeys = "1–3";

    // The log's names; null for a name that is not one of them.
    private bool? StartLogAction(string name)
    {
        var (verb, argument) = name.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0
            ? (name[..colon], name[(colon + 1)..])
            : (name, null);
        if (RunPaneTabs.TryParseAction(name, out var tab))
        {
            if (Selected is null)
            {
                return false;
            }

            ShowTab(tab);
            return true;
        }

        switch (verb.ToLowerInvariant())
        {
            case OpenJobAction:
                var job = argument is { Length: > 0 }
                    ? AllJobRows().FirstOrDefault(j => string.Equals(j.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase))
                    : PipelineRunRules.FirstJobToOpen(Selected?.Snapshot?.Stages) is { } first ? AllJobRows().FirstOrDefault(j => j.Job.Id == first.Id) : null;
                if (job is null)
                {
                    return false;
                }

                OpenJobRow(job);
                return true;
            case OpenFailedJobAction:
                if (PipelineRunRules.FirstFailedJob(Selected?.Snapshot?.Stages) is not { } failed
                    || AllJobRows().FirstOrDefault(j => j.Job.Id == failed.Id) is not { } failedRow)
                {
                    return false;
                }

                OpenJobRow(failedRow);
                return true;
            case OpenStepAction:
                return JobLog.IsOpen && argument is not null && JobLog.OpenStep(argument);
            case ShowTestsAction:
                if (Selected is null)
                {
                    return false;
                }

                ShowTab(RunPaneTab.Tests, remember: false);
                _ = ShowTestsWhenReadAsync(Selected);
                return true;
            case CoverageOpenAction when argument is { Length: > 0 } && Selected is not null:
                if (Tests.CoverageTree.Rows.FirstOrDefault(r => r.IsClosedFolder && string.Equals(r.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } folder)
                {
                    return false;
                }

                ShowTab(RunPaneTab.Coverage);
                Tests.CoverageTree.Toggle(folder);
                return true;
            case CoverageFilterAction when argument is not null && Selected is not null && Tests.CoverageTree.HasEntries:
                ShowTab(RunPaneTab.Coverage);
                Tests.CoverageTree.Filter = argument;
                return true;
            case CloseLogAction:
                if (!JobLog.IsOpen)
                {
                    return false;
                }

                JobLog.Close();
                return true;
            case RefreshLogAction:
                if (!JobLog.RefreshCommand.CanExecute(null))
                {
                    return false;
                }

                JobLog.Refresh();
                return true;
            case FindAction when argument is null && JobLog.IsOpen:
                JobLog.RequestFind();
                return true;
            case FindAction when argument is not null && JobLog.IsOpen:
                JobLog.SearchText = argument;
                return true;
            case FocusLogStepsAction:
                if (!JobLog.IsOpen)
                {
                    return false;
                }

                JobLog.RequestFocusSwitch();
                return true;
            case LogTimesAction when argument is "on" or "off":
                JobLog.ShowTimes = argument == "on";
                return true;
            default:
                return null;
        }
    }

    /// <summary>What the profile's deploy targets run now, for a rerun of a deploy run; null: not read, and its dialog says so.</summary>
    public IDeployTargetSource? DeployTargets { get; init; }

    /// <summary>While a rerun's deploy targets are read (before its dialog opens): what the pane says, else null.</summary>
    public string? RerunPreparing => _rerun.Preparing;

    private Task<ActionRequest?> PrepareRerun(PipelineRunSnapshot run)
    {
        var preparing = _rerun.Prepare(run, RefreshAfterSend);
        _preparing = preparing;
        return preparing;
    }

    /// <summary>Completes once the dialog of Run new or a rerun has read what it needs (screenshots and tests wait for it).</summary>
    public Task WhenPreparedAsync() => _preparing;

    /// <summary>While Run new reads its pipeline (before its dialog opens): what the pane says, else null.</summary>
    public string? RunNewPreparing => _runNew.Preparing;

    /// <summary>
    /// Run new's dialog for <paramref name="pipelineId"/> at <paramref name="branch"/> (else its default branch): reads the
    /// pipeline, saying so in the pane, then gives the request (null when refused, busy or stopped). A second start stops
    /// the first's read, as does <see cref="StopPreparing"/> (the page left).
    /// </summary>
    public Task<ActionRequest?> PrepareRunNew(int pipelineId, string pipelineName, string? branch, Action? refresh)
    {
        var preparing = _runNew.Prepare(pipelineId, pipelineName, branch, refresh);
        _preparing = preparing;
        return preparing;
    }

    /// <summary>Stops the read before Run new's or a rerun's dialog, if one is under way: no dialog opens from it.</summary>
    public void StopPreparing()
    {
        _runNew.Stop();
        _rerun.Stop();
    }

    // After a cancel, a rerun or Run new: what the approvals and the deploy targets read of the run before says nothing more.
    private void RefreshAfterSend()
    {
        ApprovalRounds.Peek(_lists.Connection)?.Outdate();
        _lists.RefreshNow();
    }

    // After Run new: the new run shows in my runs and the project's runs (it is opened beside meanwhile).
    private void RefreshAfterRunNew()
    {
        RefreshAfterSend();
        ProjectPipelineRunLists.Peek(_lists.Connection)?.RefreshNow();
    }

    public void Dispose()
    {
        _runNew.Dispose();
        _rerun.Dispose();
        JobLog.PropertyChanged -= OnJobLogChanged;
        JobLog.Dispose();
        Tests.Dispose();
        Timeline.Dispose();
        PullRequestRead.Dispose();
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        Timeline.Stop();
        JobLog.Close();
        _expanded.Clear();
        // Each run shows the tab it was left on, Stages the first time (set before the cursor's rows, which follow it).
        Tab = Selected is { } selected ? PaneMemory.TabOf(selected.Id) : RunPaneTab.Stages;
        Tests.Show(Selected?.Id, IsActive);
        ShowJobs(keep: false);
        StartLoad(Selected);
        ShowPullRequest();
        Refresh();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
    }

    // The pull request's title and state: from a list that holds it, else read once for this run in this state. A read
    // that fails (no access) leaves "the pull request this run validates".
    private void ShowPullRequest()
    {
        if (Selected is not { Snapshot: { PullRequestId: { } id } run } row)
        {
            PullRequestRead.Stop();
            return;
        }

        var connection = _lists.Connection;
        if (PullRequests.PullRequestHeadline.Listed(connection, id) is { } listed)
        {
            PullRequestRead.Stop();
            row.NamePullRequest(listed.Text);
            return;
        }

        var state = $"{run.State}/{run.Result}";
        if (row.PullRequestReadFor == state)
        {
            return;
        }

        row.PullRequestReadFor = state;
        PullRequestRead.Start(
            ct => PullRequests.PullRequestHeadline.ReadAsync(connection, id, ct),
            headline => row.NamePullRequest(headline.Text),
            "Could not read the pull request",
            end =>
            {
                if (end == Shared.Lists.SelectionLoadEnd.Stopped && row.PullRequestReadFor == state)
                {
                    row.PullRequestReadFor = null;
                }
            });
    }

    // A refresh replaced the selected run: re-check what applies, and read its timeline again when the list could not.
    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PipelineRunRowViewModel.Stages))
        {
            // New job rows (a refresh, or the timeline read on selection): the cursor and the open job follow them.
            ShowJobs(keep: true);
            // A run read again without its stages (a run beside read by id) has them read next (NeedsTimeline): the open
            // job waits for them instead of closing, as it would for a run that no longer has it.
            if (Selected is not { NeedsTimeline: true })
            {
                JobLog.Update(Selected?.Stages ?? []);
            }

            // The row sets its snapshot before its stage rows: the line was worked out with none yet, so again now.
            OnPropertyChanged(nameof(NoStagesText));
            return;
        }

        if (e.PropertyName == nameof(PipelineRunRowViewModel.PullRequestLink))
        {
            ShowJobs(keep: true);
            return;
        }

        // Started on NeedsTimeline, which the row raises once it shows the whole read, and only for a new snapshot: started
        // while the row was still being shown (on Snapshot), a timeline that was already there was applied in the middle of
        // it, and the rest of the row then put its empty stages over the ones read, closing the open job.
        if (e.PropertyName == nameof(PipelineRunRowViewModel.NeedsTimeline))
        {
            if (_newSnapshot && !IsLoadingTimeline && Selected is { NeedsTimeline: true } row)
            {
                StartLoad(row);
            }

            _newSnapshot = false;
            return;
        }

        if (e.PropertyName != nameof(PipelineRunRowViewModel.Snapshot))
        {
            return;
        }

        _newSnapshot = true;

        ShowPullRequest();

        // A run read while running reads its tests and coverage once more when it has finished.
        Tests.Show(Selected?.Id, IsActive);
        Refresh();
    }

    /// <summary>
    /// F5, once the lists and the tab's read are in: an open job is read again (its Refresh: the timeline and the shown
    /// step's log); else nothing of its own (the run's timeline comes with the lists or the tab's read). A timeline read of
    /// this run started since <paramref name="since"/> (a run beside read by id brings its stages) is this F5's: the job
    /// takes it, reading only its log, and joins one still running.
    /// </summary>
    public bool RefreshInPane(long since)
    {
        // The Tests and Coverage sections: each read again once per press, what is shown kept until the answer.
        var tests = Selected is not null && Tests.Refresh(since, IsActive);
        if (!JobLog.RefreshCommand.CanExecute(null))
        {
            return tests;
        }

        _refreshSince = since;
        try
        {
            JobLog.Refresh();
        }
        finally
        {
            _refreshSince = null;
        }

        return true;
    }

    public bool RefreshFocused(long since)
    {
        var refreshed = RefreshInPane(since);
        if (Selected is null || JobLog.IsOpen)
        {
            return refreshed;
        }

        ReadTimelineAgain();
        return true;
    }

    // F5's mark while RefreshInPane runs the job's refresh, and the run the last timeline read was for.
    private long? _refreshSince;
    private int? _timelineReadFor;

    // The selected row got a new snapshot and has not finished showing it (OnSelectedRowChanged).
    private bool _newSnapshot;

    /// <summary>
    /// Reads the selected run's timeline again (1 request, plus one per approval that stopped a stage): the open job's
    /// Refresh, and a run beside following its running job (<see cref="PipelineRunItemTab"/>). Its stages are applied to
    /// the row as a list refresh would, so the open job's steps take their states and a running step's log is read again.
    /// </summary>
    /// <param name="ended">Told once how the read ended (read, failed or stopped by another read).</param>
    public void ReadTimelineAgain(Action<SelectionLoadEnd>? ended = null)
    {
        if (Selected is not { } row)
        {
            ended?.Invoke(SelectionLoadEnd.Stopped);
            return;
        }

        // F5's own read of this run's timeline, already in: the job's refresh takes it.
        if (_refreshSince is { } mark && Timeline.StartedSince(mark) && !Timeline.IsLoading && !Timeline.Failed && _timelineReadFor == row.Id)
        {
            ended?.Invoke(SelectionLoadEnd.Applied);
            return;
        }

        // A read of this run's timeline already on its way (the stages of a run beside read again by id) answers this
        // one too: joined, not read twice.
        if (Timeline.IsLoading && _timelineRead is { } reading && reading.RunId == row.Id)
        {
            reading.Ended += ended;
            return;
        }

        StartTimeline(row, ended);
    }

    // One timeline read and who waits for how it ends; a read stopped by the next one tells only its own waiters.
    private void StartTimeline(PipelineRunRowViewModel row, Action<SelectionLoadEnd>? ended)
    {
        var read = new TimelineRead(row.Id) { Ended = ended };
        _timelineRead = read;
        _timelineReadFor = row.Id;
        Timeline.Start(
            ct => LoadPipelineRuns.StagesAsync(_lists.Connection, row.Id, ct),
            stages =>
            {
                row.ApplyStages(stages, _lists.Now);
                row.RecordFetch(_lists.Now);
            },
            "Could not load the run's stages",
            end =>
            {
                if (ReferenceEquals(_timelineRead, read))
                {
                    _timelineRead = null;
                }

                read.Ended?.Invoke(end);
            });
    }

    private sealed class TimelineRead(int runId)
    {
        public int RunId { get; } = runId;

        public Action<SelectionLoadEnd>? Ended { get; set; }
    }

    private void StartLoad(PipelineRunRowViewModel? row)
    {
        if (row is { NeedsTimeline: true })
        {
            StartTimeline(row, null);
        }
    }

    // The shown tab's links in pane order, after the header's pull request link: on Stages every job row and collapsed
    // line (a collapsed line's jobs only while it is open), on Tests the failed tests, on Coverage the rows shown (folders
    // and files).
    private IEnumerable<ICursorRow> CursorRows()
    {
        if (Selected?.PullRequestLink is { } pullRequest)
        {
            yield return pullRequest;
        }

        if (Tab == RunPaneTab.Tests)
        {
            foreach (var test in Tests.FailedTests)
            {
                yield return test;
            }

            yield break;
        }

        if (Tab == RunPaneTab.Coverage)
        {
            foreach (var row in Tests.CoverageTree.Rows)
            {
                yield return row;
            }

            yield break;
        }

        foreach (var stage in Selected?.Stages ?? [])
        {
            if (stage.Approval is { } approval)
            {
                yield return approval;
            }

            foreach (var job in stage.Jobs)
            {
                yield return job;
            }

            if (stage.MoreJobs is { } more)
            {
                yield return more;
                if (more.IsExpanded)
                {
                    foreach (var job in more.Jobs)
                    {
                        yield return job;
                    }
                }
            }
        }
    }

    public bool HasFoldableJobs => Selected?.Stages.Any(stage => stage.MoreJobs is not null) == true;

    [RelayCommand]
    public void ExpandAllJobs() => SetAllJobs(expanded: true);

    [RelayCommand]
    public void CollapseAllJobs() => SetAllJobs(expanded: false);

    private void SetAllJobs(bool expanded)
    {
        var current = Jobs.Current?.Value;
        MoreJobsRow? parent = null;
        foreach (var more in (Selected?.Stages ?? []).Select(stage => stage.MoreJobs).OfType<MoreJobsRow>())
        {
            if (expanded)
            {
                _expanded.Add(more.Key);
            }
            else
            {
                _expanded.Remove(more.Key);
                if (current is JobRow job && more.Jobs.Contains(job))
                {
                    parent = more;
                }
            }
        }

        ShowJobs(keep: true);
        if (parent is not null && Jobs.MoveTo(parent))
        {
            MarkCursor();
        }
    }

    private void KeepCoverageCursor()
    {
        var previous = Jobs.Current?.Value as CoverageRow;
        ShowJobs(keep: true);
        if (!IsCoverageTab || Jobs.Current is not null)
        {
            return;
        }

        for (var parent = previous?.Parent; parent is not null; parent = parent.Parent)
        {
            if (Jobs.MoveTo(parent))
            {
                MarkCursor();
                return;
            }
        }
    }

    private IEnumerable<JobRow> AllJobRows() =>
        (Selected?.Stages ?? []).SelectMany(s => s.Jobs.Concat(s.MoreJobs?.Jobs ?? []));

    private void ShowJobs(bool keep)
    {
        OnPropertyChanged(nameof(HasFoldableJobs));
        foreach (var more in (Selected?.Stages ?? []).Select(s => s.MoreJobs).OfType<MoreJobsRow>())
        {
            more.IsExpanded = _expanded.Contains(more.Key);
        }

        Jobs.Reset(CursorRows(), keep, (a, b) => ((ICursorRow)a).Key == ((ICursorRow)b).Key);
        MarkCursor();
    }

    private void MarkCursor()
    {
        foreach (var item in Jobs.Items)
        {
            ((ICursorRow)item.Value).IsCursor = ReferenceEquals(item, Jobs.Current);
        }
    }

    // Right / Left on a coverage row: opens or closes its folder, or moves the cursor to its first row or its folder.
    private bool FoldCoverage(object value, int direction)
    {
        if (value is not CoverageRow row || Tests.CoverageTree.Fold(row, direction) is not { } target)
        {
            return false;
        }

        Jobs.MoveTo(target);
        MarkCursor();
        return true;
    }

    private Task OpenRowAsync(ICursorRow row) =>
        Jobs.Items.FirstOrDefault(i => ReferenceEquals(i.Value, row)) is { } item ? Jobs.OpenAsync(item) : OpenCursorRowAsync(row);

    /// <summary>Opens a link row (a click on it): beside, or with <paramref name="inBrowser"/> (Ctrl+click) the run in the browser.</summary>
    public Task OpenLinkAsync(ItemLinkRow link, bool inBrowser)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Jobs.Items.FirstOrDefault(i => ReferenceEquals(i.Value, link)) is not { } item)
        {
            return inBrowser ? OpenCursorRowInBrowserAsync(link) : OpenCursorRowAsync(link);
        }

        return inBrowser ? Jobs.OpenInBrowserAsync(item) : Jobs.OpenAsync(item);
    }

    // Shift+Enter: a link row opens the run's results page (which shows the pull request and the approval); a job or a
    // collapsed line opens as Enter does.
    private Task OpenCursorRowInBrowserAsync(object value) => value switch
    {
        ItemLinkRow when Selected?.Snapshot is { } run => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher)),
        FailedTestRow { Test.WebUrl: { } page } => _actions.RunAsync(ActionRequest.OpenInBrowser("a failed test's test run", "the test run's", page, _launcher.OpenAsync)),
        FailedTestRow when Selected?.Snapshot is { } run => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher)),
        _ => OpenCursorRowAsync(value),
    };

    /// <summary>Copies a failed test's name (Ctrl+C on its focused row, or on the cursor while the pane has the keyboard).</summary>
    public void CopyTestName(FailedTestRow test)
    {
        ArgumentNullException.ThrowIfNull(test);
        CopyName(test.Name);
    }

    /// <summary>Copies a coverage row's path (Ctrl+C on its focused row, or on the cursor while the pane has the keyboard).</summary>
    public void CopyCoveragePath(CoverageRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        CopyPath(row.Path);
    }

    // The log keeps only the fixed title, never the path.
    private void CopyPath(string path) =>
        _ = _actions.RunAsync(ActionRequest.Copy("a coverage entry's path", path, "Copied the path", _clipboard.SetTextAsync));

    // The log keeps only the fixed title, never the name.
    private void CopyName(string name) =>
        _ = _actions.RunAsync(ActionRequest.Copy("a failed test's name", name, "Copied the failed test's name", _clipboard.SetTextAsync));

    /// <summary>Opens a failed test's test run in the browser (Ctrl+click), else its run's page.</summary>
    public Task OpenTestInBrowserAsync(FailedTestRow test) => OpenCursorRowInBrowserAsync(test);

    private Task OpenCursorRowAsync(object value)
    {
        switch (value)
        {
            case ItemLinkRow link:
                return ItemLinks.OpenAsync(_lists.Opener, link.Ref, () => OpenCursorRowInBrowserAsync(link));
            case JobRow job:
                OpenJobRow(job);
                break;
            case FailedTestRow test:
                test.IsStackOpen = !test.IsStackOpen;
                break;
            case CoverageRow row:
                Tests.CoverageTree.Toggle(row);
                break;
            case MoreJobsRow more:
                more.IsExpanded = !more.IsExpanded;
                if (!_expanded.Add(more.Key))
                {
                    _expanded.Remove(more.Key);
                }

                ShowJobs(keep: true);
                break;
        }

        return Task.CompletedTask;
    }

    private void OpenJobRow(JobRow job)
    {
        if (Selected is { } run)
        {
            JobLog.Open(run.Id, job, null, run.Stages);
        }
    }

    // Only when a log opens or closes: opening another job from the steps column keeps it open, and the view must not
    // move the keyboard into the log then (a review finding: the focus left the column for the log's lines).
    private void OnJobLogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(JobLogViewModel.IsOpen) && JobLog.IsOpen != _wasLogOpen)
        {
            _wasLogOpen = JobLog.IsOpen;
            OnPropertyChanged(nameof(IsLogOpen));
            OnPropertyChanged(nameof(ShowsStepsKey));
            OnPropertyChanged(nameof(EscHint));
            OnPropertyChanged(nameof(FooterKeys));
            OnPropertyChanged(nameof(Links));
        }

        OnPropertyChanged(nameof(CanSendToClaude));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(RerunAction));
        OnPropertyChanged(nameof(RerunHint));
        OnPropertyChanged(nameof(FooterKeys));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CanSendToClaude));
        OnPropertyChanged(nameof(UnavailableReason));
        OnPropertyChanged(nameof(NoStagesText));
        OnPropertyChanged(nameof(IsLoadingTimeline));
        OnPropertyChanged(nameof(TimelineError));
        JobLog.RunStateChanged();
        _bound.Refresh();
    }
}
