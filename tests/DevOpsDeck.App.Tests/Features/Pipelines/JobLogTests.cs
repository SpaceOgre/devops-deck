using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// A run's jobs and their logs in the run pane, with the default fixture: which jobs show and which fold into one line,
/// the step a job opens at, what a log read costs, the cap's note, a running step followed on refresh, and a new
/// selection stopping a read.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class JobLogTests
{
    private static readonly DateTimeOffset _t = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    private static StepSnapshot Step(string name, int order, StageState state, StageResult result, int? log) =>
        new(Guid.NewGuid(), name, order, state, result, _t, state == StageState.Completed ? _t.AddSeconds(10) : null, log);

    private static JobSnapshot Job(string name, int order, StageState state, StageResult result, params StepSnapshot[] steps) =>
        new(Guid.NewGuid(), name, order, state, result, _t, null, 1, null, steps);

    private static StageSnapshot Stage(params JobSnapshot[] jobs) =>
        new("Test", "test", 1, StageState.Completed, StageResult.Failed, [], Jobs: jobs);

    [Test]
    public async Task Failed_jobs_show_first_and_the_others_fold_into_one_line()
    {
        var ok1 = Job("Lint", 1, StageState.Completed, StageResult.Succeeded);
        var failed = Job("Unit tests", 2, StageState.Completed, StageResult.Failed);
        var running = Job("Smoke tests", 3, StageState.Running, StageResult.None);
        var ok2 = Job("Docs", 4, StageState.Completed, StageResult.Succeeded);

        var (shown, others) = PipelineRunRules.SplitJobs(Stage(ok1, running, failed, ok2));

        await Assert.That(shown.Select(j => j.Name)).IsEquivalentTo(["Unit tests", "Smoke tests"], CollectionOrdering.Matching);
        await Assert.That(others.Select(j => j.Name)).IsEquivalentTo(["Lint", "Docs"], CollectionOrdering.Matching);
        await Assert.That(PipelineRunRules.OtherJobsLine(others)).IsEqualTo("2 jobs succeeded");
        await Assert.That(PipelineRunRules.OtherJobsLine([ok1, Job("Deploy", 5, StageState.Pending, StageResult.None)]))
            .IsEqualTo("2 more jobs: 1 succeeded, 1 not started");
    }

    [Test]
    public async Task A_job_opens_at_its_first_failed_step_else_the_running_one_else_the_first_with_a_log()
    {
        var failedJob = Job("A", 1, StageState.Completed, StageResult.Failed,
            Step("Initialize job", 1, StageState.Completed, StageResult.Succeeded, 2),
            Step("Run tests", 2, StageState.Completed, StageResult.Failed, 3),
            Step("Publish", 3, StageState.Completed, StageResult.Skipped, null));
        var runningJob = Job("B", 2, StageState.Running, StageResult.None,
            Step("Initialize job", 1, StageState.Completed, StageResult.Succeeded, 2),
            Step("Run tests", 2, StageState.Running, StageResult.None, 3));
        var quietJob = Job("C", 3, StageState.Completed, StageResult.Succeeded,
            Step("Checkout", 1, StageState.Completed, StageResult.Skipped, null),
            Step("Build", 2, StageState.Completed, StageResult.Succeeded, 5));

        await Assert.That(PipelineRunRules.OpeningStep(failedJob)!.Name).IsEqualTo("Run tests");
        await Assert.That(PipelineRunRules.OpeningStep(runningJob)!.Name).IsEqualTo("Run tests");
        await Assert.That(PipelineRunRules.OpeningStep(quietJob)!.Name).IsEqualTo("Build");
        await Assert.That(PipelineRunRules.OpeningStep(Job("D", 4, StageState.Pending, StageResult.None))).IsNull();
        await Assert.That(PipelineRunRules.FirstJobToOpen([Stage(quietJob, runningJob, failedJob)])!.Name).IsEqualTo("A");
        await Assert.That(PipelineRunRules.FirstJobToOpen([Stage(quietJob, runningJob)])!.Name).IsEqualTo("B");
        await Assert.That(PipelineRunRules.FirstJobToOpen([])).IsNull();
    }

    [Test]
    public async Task The_note_says_what_the_cap_left_out()
    {
        await Assert.That(LoadJobLog.NoteFor(new TextTail(["a"], 1, 1, false))).IsNull();
        await Assert.That(LoadJobLog.NoteFor(new TextTail(["a"], 12_346, 12_346, false)))
            .IsEqualTo("The first 12,345 lines are not shown: the app keeps the last 100,000 lines (16 MB) of a log. Open in browser shows the whole log.");
        await Assert.That(LoadJobLog.NoteFor(new TextTail(["a"], 1, 1, false, CutLines: 2))!)
            .Contains("2 lines longer than 4,000 characters are cut.");
    }

    [Test]
    public async Task The_run_pane_lists_9117s_jobs_and_folds_the_one_that_succeeded()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var stages = page.Panel.Detail.Selected!.Stages;

        var integration = stages.Single(s => s.Name == "Integration tests");
        await Assert.That(integration.Jobs.Select(j => j.Name)).IsEquivalentTo(["Search API tests", "Indexer tests"], CollectionOrdering.Matching);
        await Assert.That(integration.MoreJobs!.Text).IsEqualTo("1 job succeeded");
        await Assert.That(stages.Single(s => s.Name == "Build").MoreJobs!.Text).IsEqualTo("1 job succeeded");
        await Assert.That(integration.ShowsFailedJobsOnly).IsFalse();

        // The link cursor walks the Stages tab's jobs and the folded line; Enter on the line opens it, so its job joins the
        // cursor. The failed tests are on the Tests tab's cursor, not this one.
        var links = page.Links!;
        await Assert.That(links.Count).IsEqualTo(4); // Build's line, two failed jobs, Integration tests' line
        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(stages.Single(s => s.Name == "Build").MoreJobs!.IsExpanded).IsTrue();
        await Assert.That(page.Links!.Count).IsEqualTo(5);
    }

    [Test]
    public async Task The_stages_palette_commands_target_the_run_beside_and_collapse_to_the_jobs_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start("pipelines");
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-run:9142")).IsTrue();
        await shell.WhenIdleAsync();
        var selection = ((PipelinesViewModel)shell.CurrentPage!).Panel.Detail;
        var tab = shell.OpenBeside(new ItemRef("pipelinerun", "9117"))!;
        await tab.Loaded;
        await shell.WhenIdleAsync();
        var detail = (PipelineRunDetailViewModel)tab.Content!;
        var group = detail.Selected!.Stages.First(stage => stage.MoreJobs is not null).MoreJobs!;
        var requestsBefore = fixtures.Requests.Count;
        var commands = shell.BuildCommands();
        commands.Single(command => command.Detail == "side pane" && command.Title.EndsWith(": expand all jobs", StringComparison.Ordinal)).Run();
        await Assert.That(group.IsExpanded).IsTrue();
        await Assert.That(selection.Selected!.Stages.All(stage => stage.MoreJobs?.IsExpanded != true)).IsTrue();
        await Assert.That(detail.Jobs.MoveTo(group.Jobs[0])).IsTrue();

        commands.Single(command => command.Detail == "side pane" && command.Title.EndsWith(": collapse all jobs", StringComparison.Ordinal)).Run();
        await Assert.That(group.IsExpanded).IsFalse();
        await Assert.That(detail.Jobs.Current?.Value).IsSameReferenceAs(group);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(requestsBefore);
    }

    [Test]
    public async Task Opening_the_first_failed_job_reads_one_log_and_starts_at_its_first_error()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var detail = page.Panel.Detail;
        var before = fixtures.Requests.Count;

        await Assert.That(page.StartAction("open-job")).IsTrue();
        await detail.JobLog.Loaded;

        var log = detail.JobLog;
        await Assert.That(detail.IsLogOpen).IsTrue();
        await Assert.That(log.Title).IsEqualTo("Integration tests › Search API tests");
        await Assert.That(log.Step!.Name).IsEqualTo("Run tests");
        await Assert.That(log.Start).IsEqualTo(LogStart.FirstError);
        await Assert.That(log.Document!.ErrorCount).IsEqualTo(2);
        await Assert.That(log.Document.Lines[log.Document.FirstError].Text).IsEqualTo("SynonymSearchTests.Finds_couch_for_sofa: expected 3 results, got 0.");
        await Assert.That(log.Note).IsNull();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
        await Assert.That(fixtures.Requests[^1]).Contains("_apis/build/builds/9117/logs/14");

        // The steps are the link cursor now; a step without a log reads nothing and says so.
        await Assert.That(page.Links).IsSameReferenceAs(log.Steps);
        await Assert.That(page.StartAction("open-step:Publish test results")).IsTrue();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
        await Assert.That(log.Document).IsNull();
        await Assert.That(log.NoLogText).IsEqualTo("Publish test results has no log: skipped, nothing was written.");

        // Another step: one more read. Back to the stages: the jobs are the cursor again.
        await Assert.That(page.StartAction("open-step:1")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Step!.Name).IsEqualTo("Initialize job");
        await Assert.That(log.Start).IsEqualTo(LogStart.Top);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(2);
        await Assert.That(page.StartAction("close-log")).IsTrue();
        await Assert.That(detail.IsLogOpen).IsFalse();
        await Assert.That(page.Links).IsSameReferenceAs(detail.Jobs);
    }

    [Test]
    public async Task The_long_log_is_read_whole_and_its_cut_lines_are_noted()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);

        await Assert.That(page.StartAction("open-job:Indexer tests")).IsTrue();
        await page.Panel.Detail.JobLog.Loaded;

        var log = page.Panel.Detail.JobLog;
        await Assert.That(log.Document!.Lines.Count).IsEqualTo(50_033);
        await Assert.That(log.Document.LeftOut).IsEqualTo(0);
        await Assert.That(log.Document.Lines[log.Document.FirstError].Text).StartsWith("The job running on agent");
        await Assert.That(log.Note!).Contains("longer than 4,000 characters are cut");
    }

    [Test]
    public async Task A_running_step_starts_at_the_end_and_is_read_again_on_each_refresh_while_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var log = page.Panel.Detail.JobLog;

        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Title).IsEqualTo("Test › Unit tests");
        await Assert.That(log.Start).IsEqualTo(LogStart.End);
        await Assert.That(log.Document!.Lines[^1].Text).IsEqualTo("  Running RefundTests.Refunds_partly_shipped_order ...");
        var reads = Reads(fixtures, "9120/logs/13");

        // At once: not read twice (two timeline reads arriving together, as F5's lists and job, read it once).
        await RefreshAsync(page);
        await log.Loaded;
        await Assert.That(Reads(fixtures, "9120/logs/13")).IsEqualTo(reads);

        // A refresh later (a poll is 30 s on): read again.
        test.Time.Advance(JobLogViewModel.StillRunningReread);
        await RefreshAsync(page);
        await log.Loaded;
        await Assert.That(Reads(fixtures, "9120/logs/13")).IsEqualTo(reads + 1);

        // Closed: a refresh reads no log.
        log.Close();
        await RefreshAsync(page);
        await Assert.That(Reads(fixtures, "9120/logs/13")).IsEqualTo(reads + 1);
    }

    // Before: a step running for minutes said "has no log: running, nothing was written". Azure DevOps documents
    // that a step's output is uploaded as its log at the end of the step, so a running step's record has no log yet.
    [Test]
    public async Task A_running_step_without_a_log_says_azure_devops_gives_it_when_the_step_has_finished()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Time.SetUtcNow(new DateTimeOffset(2026, 12, 14, 9, 23, 15, TimeSpan.Zero));
        using var page = await OpenAsync(test, 9141);
        var log = page.Panel.Detail.JobLog;

        await Assert.That(page.StartAction("open-job:Build and test")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Step!.Name).IsEqualTo("Build and test");
        await Assert.That(log.Document).IsNull();
        await Assert.That(log.NoLogText).IsEqualTo("Azure DevOps gives a step's log when the step has finished; Build and test started 2m ago.");

        // Refresh is offered also without a log: it reads the timeline (the step may have finished since).
        await Assert.That(log.RefreshCommand.CanExecute(null)).IsTrue();
        await Assert.That(log.IsRunning).IsTrue();
    }

    [Test]
    public async Task Refresh_reads_the_timeline_then_the_shown_steps_log_and_keeps_the_step_and_the_find_box()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        await Assert.That(page.StartAction("open-step:Initialize job")).IsTrue();
        await log.Loaded;
        log.SearchText = "Agent";
        var timelines = Reads(fixtures, "9120/timeline");
        var logs = Reads(fixtures, "9120/logs/11");

        // A finished step's log too: Refresh is the user's "read it again".
        await Assert.That(page.StartAction("refresh-log")).IsTrue();
        await page.Panel.Detail.TimelineLoaded;
        await log.Loaded;

        await Assert.That(Reads(fixtures, "9120/timeline")).IsEqualTo(timelines + 1);
        await Assert.That(Reads(fixtures, "9120/logs/11")).IsEqualTo(logs + 1);
        await Assert.That(Reads(fixtures, "9120/logs/13")).IsEqualTo(1);
        await Assert.That(log.Step!.Name).IsEqualTo("Initialize job");
        await Assert.That(log.SearchText).IsEqualTo("Agent");
        await Assert.That(log.Document).IsNotNull();
    }

    [Test]
    public async Task Refresh_of_a_running_step_without_a_log_reads_only_the_timeline()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9141);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job:Build and test")).IsTrue();
        await log.Loaded;
        var timelines = Reads(fixtures, "9141/timeline");
        var logs = Reads(fixtures, "9141/logs") - Reads(fixtures, "9141/logs/1?");

        log.Refresh();
        await page.Panel.Detail.TimelineLoaded;

        await Assert.That(Reads(fixtures, "9141/timeline")).IsEqualTo(timelines + 1);
        await Assert.That(Reads(fixtures, "9141/logs") - Reads(fixtures, "9141/logs/1?")).IsEqualTo(logs);
        await Assert.That(log.Step!.Name).IsEqualTo("Build and test");
    }

    // The log was read only once the timeline was, so a failed timeline read lost it, and the
    // refresh's mark stayed for a later poll to use.
    [Test]
    public async Task Refresh_whose_timeline_read_fails_still_reads_the_shown_steps_log_and_leaves_nothing_pending()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var detail = page.Panel.Detail;
        var log = detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        await Assert.That(page.StartAction("open-step:Initialize job")).IsTrue();
        await log.Loaded;
        var logs = Reads(fixtures, "9120/logs/11");
        fixtures.Capture.MapUri = uri => uri.Replace("/builds/9120/timeline", "/builds/99120/timeline", StringComparison.Ordinal);

        await Assert.That(page.StartAction("refresh-log")).IsTrue();
        await detail.TimelineLoaded;
        await log.Loaded;

        await Assert.That(detail.TimelineError).IsNotNull();
        await Assert.That(Reads(fixtures, "9120/logs/11")).IsEqualTo(logs + 1);
        await Assert.That(log.IsRefreshing).IsFalse();

        // The next read (a poll) succeeds: its error goes, and a finished step's log is not read again by it.
        fixtures.Capture.MapUri = null;
        detail.ReadTimelineAgain();
        await detail.TimelineLoaded;
        await log.Loaded;
        await Assert.That(detail.TimelineError).IsNull();
        await Assert.That(Reads(fixtures, "9120/logs/11")).IsEqualTo(logs + 1);
    }

    // A refresh whose timeline read another read stopped leaves no refresh pending: the next press reads.
    [Test]
    public async Task Refresh_stopped_by_another_read_leaves_no_refresh_pending()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var detail = page.Panel.Detail;
        var log = detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("9120/timeline", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        log.Refresh();
        var stopped = detail.TimelineLoaded;
        detail.Timeline.Stop();
        fixtures.Capture.Hold = null;
        release.SetResult();
        await stopped;
        await detail.TimelineLoaded;
        await log.Loaded;
        await Assert.That(log.IsRefreshing).IsFalse();

        var timelines = Reads(fixtures, "9120/timeline");
        log.Refresh();
        await detail.TimelineLoaded;
        await Assert.That(Reads(fixtures, "9120/timeline")).IsEqualTo(timelines + 1);
    }

    // A run beside read again by id comes without its stages, whose timeline read starts at once; the open job's refresh
    // right after it (F5 on the tab) joins that read instead of reading the timeline a second time.
    [Test]
    public async Task Refresh_joins_a_timeline_read_of_the_run_already_on_its_way()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var detail = page.Panel.Detail;
        var log = detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        var timelines = Reads(fixtures, "9120/timeline");
        var logs = Reads(fixtures, "9120/logs/13");
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("9120/timeline", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        detail.ReadTimelineAgain();
        log.Refresh();
        fixtures.Capture.Hold = null;
        release.SetResult();
        await detail.TimelineLoaded;
        await log.Loaded;

        await Assert.That(Reads(fixtures, "9120/timeline")).IsEqualTo(timelines + 1);
        await Assert.That(Reads(fixtures, "9120/logs/13")).IsEqualTo(logs + 1);
        await Assert.That(log.IsRefreshing).IsFalse();
    }

    // F5 held down pressed Refresh again and again, each press stopping the read before it and starting another.
    [Test]
    public async Task Refresh_pressed_again_while_it_reads_waits_for_the_read_in_flight()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9120);
        var detail = page.Panel.Detail;
        var log = detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        var timelines = Reads(fixtures, "9120/timeline");
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("9120/timeline", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        log.Refresh();
        await Assert.That(log.IsRefreshing).IsTrue();
        log.Refresh();
        log.Refresh();
        release.SetResult();
        await detail.TimelineLoaded;
        await log.Loaded;

        await Assert.That(Reads(fixtures, "9120/timeline")).IsEqualTo(timelines + 1);
        await Assert.That(log.IsRefreshing).IsFalse();
    }

    // A job waiting for an agent in a run still in progress can still change, so a run beside follows it.
    [Test]
    public async Task A_job_not_started_in_a_run_in_progress_can_still_change()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9141);
        var log = page.Panel.Detail.JobLog;

        await Assert.That(page.StartAction("open-job:Publish coverage")).IsTrue();
        await log.Loaded;

        await Assert.That(log.Job!.Job.State).IsEqualTo(StageState.Pending);
        await Assert.That(log.IsRunning).IsTrue();
    }

    // The open job with no step shown had no highlighted row; the column keeps exactly one.
    [Test]
    public async Task The_steps_column_has_one_highlighted_row_with_or_without_a_step_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9141);
        var log = page.Panel.Detail.JobLog;

        await Assert.That(page.StartAction("open-job:Publish coverage")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Step).IsNull();
        await Assert.That(Highlighted(log)).IsEquivalentTo(["job:Publish coverage"]);

        await Assert.That(page.StartAction("open-job:Build and test")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Step).IsNotNull();
        await Assert.That(Highlighted(log)).IsEquivalentTo(["step:Build and test"]);
    }

    private static List<string> Highlighted(JobLogViewModel log) =>
    [
        .. log.Outline.OfType<LogJobRow>().Where(r => r.IsMarked).Select(r => "job:" + r.Name),
        .. log.Outline.OfType<StepRow>().Where(r => r.IsSelected).Select(r => "step:" + r.Name),
    ];

    [Test]
    public async Task A_new_selection_closes_the_log_and_drops_a_read_in_flight()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var log = page.Panel.Detail.JobLog;

        await Assert.That(page.StartAction("open-job:Indexer tests")).IsTrue();
        var reading = log.Loaded;
        await Assert.That(page.StartAction("select-run:9142")).IsTrue();
        await reading;

        await Assert.That(page.Panel.Detail.IsLogOpen).IsFalse();
        await Assert.That(log.Document).IsNull();
        await Assert.That(log.IsLoading).IsFalse();
    }

    [Test]
    public async Task Copy_all_copies_the_log_and_open_in_browser_opens_the_step()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;

        log.CopyAllCommand.Execute(null);
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied[^1]).Contains("SynonymSearchTests.Finds_couch_for_sofa: expected 3 results, got 0.");
        await Assert.That(test.Clipboard.Copied[^1]).DoesNotContain("\u001b");

        log.OpenInBrowserCommand.Execute(null);
        await test.Services.Actions.LastRun;
        var opened = test.Launcher.Opened[^1].AbsoluteUri;
        await Assert.That(opened).Contains("/_build/results?buildId=9117&view=logs&j=");
        await Assert.That(opened).Contains("&t=");
    }

    [Test]
    public async Task The_steps_column_lists_the_runs_jobs_by_stage_with_the_open_jobs_steps_under_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var detail = page.Panel.Detail;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await detail.JobLog.Loaded;
        var log = detail.JobLog;

        // 9117 has two stages with jobs (Package was skipped): each stage's name above its jobs, the open job with its
        // six steps under it, the others one click away.
        await Assert.That(log.Outline.Select(Describe)).IsEquivalentTo(
            ["stage Build", "job Build", "stage Integration tests", "open Search API tests",
             "step Initialize job", "step Checkout search-indexer@main to s", "step Start the test services", "step Run tests",
             "step Publish test results", "step Finalize Job", "job Indexer tests", "job Contract tests"],
            CollectionOrdering.Matching);
        await Assert.That(log.StepCount).IsEqualTo(6);
        await Assert.That(log.StepsHeader).IsEqualTo("6 steps · step 4 shown");
        await Assert.That(log.Outline.OfType<StepRow>().All(s => s.IsNested)).IsTrue();

        // j/k walk the other jobs and the steps (not the open job, nor a stage's name); open-step counts steps only.
        await Assert.That(log.Steps.Count).IsEqualTo(9);
        await Assert.That(log.OpenStep("6")).IsTrue();
        await Assert.That(log.Step!.Name).IsEqualTo("Finalize Job");

        // Enter on another job opens it at its opening step: one read, its log; the column keeps every job.
        var before = fixtures.Requests.Count;
        await Assert.That(log.Steps.MoveTo(log.Outline.OfType<LogJobRow>().Single(j => j.Name == "Indexer tests"))).IsTrue();
        await Assert.That(log.Steps.OpenCurrent()).IsTrue();
        await log.Loaded;
        await Assert.That(log.Title).IsEqualTo("Integration tests › Indexer tests");
        await Assert.That(log.Outline.OfType<LogJobRow>().Single(j => j.IsOpen).Name).IsEqualTo("Indexer tests");
        await Assert.That(log.Outline.OfType<LogJobRow>().Count()).IsEqualTo(4);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);

        // F moves the keyboard between the steps and the log (the view does it): an action while a log is open only.
        await Assert.That(detail.ShowsStepsKey).IsTrue();
        await Assert.That(page.StartAction(PipelineRunDetailViewModel.FocusLogStepsAction)).IsTrue();
        await Assert.That(page.StartAction("close-log")).IsTrue();
        await Assert.That(detail.ShowsStepsKey).IsFalse();
        await Assert.That(page.StartAction(PipelineRunDetailViewModel.FocusLogStepsAction)).IsFalse();
    }

    [Test]
    public async Task Grow_shows_only_above_the_log_and_the_width_saved_for_every_run_pane()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;

        log.PaneWidth = 1000;
        await Assert.That(log.IsStepsBeside).IsTrue();
        await Assert.That(log.Column.Width).IsEqualTo(LogStepsLimits.Standard.Width);
        await Assert.That(log.ShowsStepsToggle).IsFalse();

        log.SaveStepsWidth(360.4);
        await Assert.That(test.Services.Settings.Current.PipelineRunOptions.LogStepsWidth).IsEqualTo(360);
        await Assert.That(log.Column.Width).IsEqualTo(360);

        log.PaneWidth = 440; // the side pane
        await Assert.That(log.IsStepsBeside).IsFalse();

        // Show more goes by what the list cuts off (the view measures it), not by its count of rows.
        await Assert.That(log.ShowsStepsToggle).IsFalse();
        log.StepsOverflow = true;
        await Assert.That(log.ShowsStepsToggle).IsTrue();
        await Assert.That(log.ToggleStepsText).IsEqualTo("Show more");
        log.ToggleStepsCommand.Execute(null);
        await Assert.That(log.IsStepsGrown).IsTrue();
        await Assert.That(log.ToggleStepsText).IsEqualTo("Show fewer");
    }

    // A refresh rebuilt every row of the column, so its scroll and the keyboard's row were lost. The
    // headless JobLogPaneLayoutTests check the focus and the scroll; this checks the rows stay the same objects.
    [Test]
    public async Task A_refresh_with_a_job_open_keeps_the_columns_rows_its_cursor_and_its_step_and_reads_nothing_more()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var detail = page.Panel.Detail;
        var log = detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        await Assert.That(log.Steps.MoveTo(log.Outline.OfType<LogJobRow>().Single(j => j.Name == "Contract tests"))).IsTrue();
        var rows = log.Outline.ToList();
        var step = log.Step;
        var changes = 0;
        log.Outline.CollectionChanged += (_, _) => changes++;

        await RefreshAsync(page);
        log.Update(detail.Selected!.Stages); // what a refresh with new stages does
        var before = fixtures.Requests.Count;
        log.Update(detail.Selected!.Stages);

        await Assert.That(log.Outline.Count).IsEqualTo(rows.Count);
        await Assert.That(log.Outline.Zip(rows).All(p => ReferenceEquals(p.First, p.Second))).IsTrue();
        await Assert.That(changes).IsEqualTo(0);
        await Assert.That(log.Step).IsSameReferenceAs(step);
        await Assert.That(((LogJobRow)log.Steps.Current!.Value).Name).IsEqualTo("Contract tests");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    // Opening another job from the column keeps every job's row (only the steps change places).
    [Test]
    public async Task Opening_another_job_from_the_column_keeps_the_job_rows()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;
        var jobs = log.Outline.OfType<LogJobRow>().ToList();

        await Assert.That(log.Steps.MoveTo(jobs.Single(j => j.Name == "Indexer tests"))).IsTrue();
        await Assert.That(log.Steps.OpenCurrent()).IsTrue();
        await log.Loaded;

        var after = log.Outline.OfType<LogJobRow>().ToList();
        await Assert.That(after.Zip(jobs).All(p => ReferenceEquals(p.First, p.Second))).IsTrue();
        await Assert.That(after.Single(j => j.IsOpen).Name).IsEqualTo("Indexer tests");
        await Assert.That(log.Outline.OfType<StepRow>().Count()).IsEqualTo(log.StepCount);
    }

    // The heading says which step shows, and reads right with none shown or no steps at all.
    [Test]
    public async Task The_steps_heading_says_which_step_is_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test, 9117);
        var log = page.Panel.Detail.JobLog;
        await Assert.That(page.StartAction("open-job")).IsTrue();
        await log.Loaded;

        await Assert.That(log.StepsHeader).IsEqualTo("6 steps · step 4 shown");
        await Assert.That(log.OpenStep("1")).IsTrue();
        await Assert.That(log.StepsHeader).IsEqualTo("6 steps · step 1 shown");
    }

    // A job that did not run, or has not started, says so instead of pointing at the browser.
    [Test]
    [Arguments(StageState.Completed, StageResult.Skipped, "Deploy did not run (skipped), so it has no steps or log.")]
    [Arguments(StageState.Completed, StageResult.Canceled, "Deploy did not run (cancelled), so it has no steps or log.")]
    [Arguments(StageState.Pending, StageResult.None, "Deploy has not started, so it has no steps or log yet.")]
    [Arguments(StageState.Completed, StageResult.Failed, "The run's timeline records no step of this job; Open in browser shows its log.")]
    public async Task A_job_without_steps_says_whether_it_ran(StageState state, StageResult result, string expected)
    {
        var job = new JobSnapshot(Guid.NewGuid(), "Deploy", 1, state, result, null, null, null, null, []);
        await Assert.That(LoadJobLog.NoStepsText(job)).IsEqualTo(expected);
    }

    private static string Describe(object row) => row switch
    {
        LogStageRow stage => $"stage {stage.Name}",
        LogJobRow { IsOpen: true } job => $"open {job.Name}",
        LogJobRow job => $"job {job.Name}",
        StepRow step => $"step {step.Name}",
        _ => row.ToString() ?? string.Empty,
    };

    private static int Reads(DefaultFixtures fixtures, string path) => fixtures.Requests.Count(r => r.Contains(path, StringComparison.Ordinal));

    private static async Task RefreshAsync(PipelinesViewModel page)
    {
        var source = page.Panel.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        page.Refresh();
        await again;
    }

    private static async Task<PipelinesViewModel> OpenAsync(TestServices test, int runId)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction($"select-run:{runId}")).IsTrue();
        await page.WhenLoadedAsync();
        return page;
    }
}
