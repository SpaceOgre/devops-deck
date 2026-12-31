using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// The request counts the guides in docs/agents/ state for the default fixture, the first refresh and the next one, so a change that
/// asks Azure DevOps for more than it says fails here.
/// </summary>
// As in the app, all that comes back from a read runs on one thread: on the thread pool two loads can meet halfway.
[TestExecutor<DedicatedThreadExecutor>]
public class RequestCountTests
{
    [Test]
    public async Task Pipeline_runs_take_14_requests_then_4()
    {
        using var fixtures = new DefaultFixtures();

        var first = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadPipelineRuns.RunAsync(fixtures.Connection, first, fixtures.Time, CancellationToken.None);

        // 2 lists, the pull requests of the failed runs 9113 and 9098, 8 timelines and the approvals of 9124 and 9125;
        // then the lists and the 2 running runs' timelines (both pull requests are remembered: one open, one completed).
        await Assert.That(afterFirst).IsEqualTo(14);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(4);
    }

    [Test]
    public async Task The_project_runs_take_17_requests_then_7()
    {
        using var fixtures = new DefaultFixtures();

        var first = await LoadProjectPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadProjectPipelineRuns.RunAsync(fixtures.Connection, first, fixtures.Time, CancellationToken.None);

        // 1 list of 24 runs; the timelines of the 6 runs not completed and of the 8 newest completed that did not succeed
        // (the other 10 rows get theirs when selected), and the approvals of 9124 and 9125; then the list and the 6
        // running runs' timelines (the completed ones' are kept).
        await Assert.That(first.Runs.Count).IsEqualTo(24);
        await Assert.That(afterFirst).IsEqualTo(17);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(7);
    }

    [Test]
    public async Task The_pipelines_view_takes_1_request_and_1_for_the_first_pipelines_runs_a_deploy_ones_too_then_2_on_refresh_1_on_a_poll()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        var before = fixtures.Requests.Count;

        await Assert.That(page.StartAction(PipelinesViewModel.ViewAction + "pipelines")).IsTrue();
        await page.WhenLoadedAsync();

        // One Definitions - List with every pipeline's latest run, never one call per pipeline; and the first pipeline's
        // newest twelve runs for its pane (orders-api Deploy, a deploy pipeline: reading its runs starts none).
        var sent = fixtures.Requests.Skip(before).ToList();
        await Assert.That(page.PipelineList.VisibleRows.Count).IsEqualTo(11);
        await Assert.That(sent).IsEquivalentTo(
            [
                "GET Sample Project/_apis/build/definitions?queryOrder=definitionNameAscending&includeLatestBuilds=true&api-version=7.1",
                RecentRuns51,
            ],
            CollectionOrdering.Any);

        // Refresh (F5): the list and the selected pipeline's runs; selecting it again reads nothing.
        before = fixtures.Requests.Count;
        var source = page.PipelineList.Lists!.Source;
        var parked = await source.ParkedAsync(0);
        var again = source.ParkedAsync(parked.Number);
        page.Refresh();
        await again;
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "51")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before)).IsEquivalentTo(
            ["GET Sample Project/_apis/build/definitions?queryOrder=definitionNameAscending&includeLatestBuilds=true&api-version=7.1", RecentRuns51],
            CollectionOrdering.Any);

        // A poll that shows the same latest run: the list only.
        before = fixtures.Requests.Count;
        parked = await source.ParkedAsync(0);
        again = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await again;
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);

        // Another pipeline: its runs, 1.
        before = fixtures.Requests.Count;
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "43")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
        page.OnHidden();
    }

    private const string RecentRuns51 = "GET Sample Project/_apis/build/builds?definitions=51&queryOrder=queueTimeDescending&$top=12&api-version=7.1";

    [Test]
    public async Task Run_new_reads_the_pipeline_once_when_its_dialog_opens_and_nothing_else_before_confirm()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9120")).IsTrue();
        await page.WhenLoadedAsync();
        var before = fixtures.Requests.ToList();

        await Assert.That(page.StartAction(PipelineActions.RunNew.Name)).IsTrue();
        await page.WhenLoadedAsync();
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        form.Fill("variable:buildConfiguration=Debug");
        form.Fill("branch:main");

        // Definitions - Get of orders-api CI (41); the branches offered come from the runs already read.
        await Assert.That(fixtures.Requests.Skip(before.Count)).IsEquivalentTo(["GET Sample Project/_apis/build/definitions/41?api-version=7.1"]);

        // The dry run is the one request more, and still nothing is queued.
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
        await Assert.That(fixtures.Requests.Count - before.Count).IsEqualTo(2);
        await Assert.That(fixtures.Bodies.Count(b => b.Uri.Contains("/_apis/pipelines/41/runs", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task A_hidden_pipeline_adds_the_pipelines_read_once_a_day_and_a_new_window_takes_7()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;
        var definitions = new PipelineDefinitions(connection, fixtures.Snapshots, fixtures.Time);
        var hidden = new PipelineRunQuery(7, [46]);

        var first = await LoadProjectPipelineRuns.RunAsync(connection, null, fixtures.Time, hidden, definitions, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        var second = await LoadProjectPipelineRuns.RunAsync(connection, first, fixtures.Time, hidden, definitions, CancellationToken.None);
        var afterSecond = fixtures.Requests.Count;

        // The project's pipelines (1), then as with nothing hidden: the list (naming the nine kept), 14 timelines and 2
        // approvals; then the list and the 6 running runs' timelines (the pipelines are kept for a day).
        await Assert.That(first.Hiding).IsEqualTo(PipelineHiding.Sent);
        await Assert.That(afterFirst).IsEqualTo(18);
        await Assert.That(afterSecond - afterFirst).IsEqualTo(7);

        // Another window (or hide-list): the new list and the running runs' timelines; the completed ones' are kept.
        var thirty = await LoadProjectPipelineRuns.RunAsync(connection, second, fixtures.Time, new PipelineRunQuery(30, [46]), definitions, CancellationToken.None);
        await Assert.That(thirty.Runs.Count).IsEqualTo(132);
        await Assert.That(fixtures.Requests.Count - afterSecond).IsEqualTo(7);

        // A day later the pipelines are read once more.
        var before = fixtures.Requests.Count;
        fixtures.Time.Advance(DailyList.MaxAge);
        await LoadProjectPipelineRuns.RunAsync(connection, second, fixtures.Time, hidden, definitions, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(8);
    }

    [Test]
    public async Task The_deploy_targets_take_31_requests_then_14()
    {
        using var fixtures = new DefaultFixtures();

        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadDeployments.RunAsync(fixtures.Connection, first, CancellationToken.None);

        // 5 lists (run tags Test, Prod and Demo, and the untagged web Deploy and search-indexer Deploy) for 9 targets, the unfinished
        // runs of the tagged targets' pipelines without a tag (1), the project's pending approvals
        // and the one run they wait in that no list found (9129, the hotfix tagged only "Hotfix", by id), the timelines of
        // the 19 runs that count for a target (with 9134, the v2.6.4 hotfix to Prod, and search-indexer's 9160 and 9161), the source of the one redeploy (9071,
        // by id) and the approvals that stopped a deploy stage (a124 timed out, a125 and a123 rejected: what the row calls
        // it): 31. Then the lists (with the unfinished one), the pending
        // approvals, 9129 by id and the timelines of the 6 runs not completed (9115, 9129, 9130, 9131, 9132, 9133): 14; the
        // completed ones' stages, their stopping approvals and the source are kept. Before the run tag stopped being a
        // condition and the pending approvals were read (with the fixtures of then: 13 runs, no 9115, 9123 or 9133, 9129
        // found by the Prod tag), the same fixtures' counts were 20 then 8: the rule itself costs nothing, the pending
        // approvals 1 per refresh, and a run only they name 1 more (its timeline as for any run). Before search-indexer's
        // targets (its own pipeline's list and its 2 runs' timelines): 27 then 12. Before the unfinished-runs list: 30 then 13.
        await Assert.That(first.Runs.Count).IsEqualTo(19);
        await Assert.That(afterFirst).IsEqualTo(31);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(14);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_deployments_page_takes_its_two_lists_and_nothing_once_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);

        page.OnShown();
        await page.WhenLoadedAsync();
        var source = page.Targets.Lists!.Source;
        var approvals = ApprovalLists.Peek(test.Services.Connection.Primary!)!.Source;
        var parked = await source.ParkedAsync(0);
        var approvalsParked = await approvals.ParkedAsync(0);
        var shown = fixtures.Requests.Count;
        page.Refresh();
        await source.ParkedAsync(parked.Number);
        await approvals.ParkedAsync(approvalsParked.Number);
        var refreshed = fixtures.Requests.Count - shown;

        // The deploy targets (31, see above), the approvals waiting for me (11) and who I am (connectionData, once per
        // connection), less the pending approvals and the timelines of the 3 unfinished runs both need, which are read once a
        // round (ApprovalRounds); a refresh (F5) reads both: the targets 14 and the approvals 7, less the same 4. Once hidden
        // the targets' lease is let go.
        await Assert.That(shown).IsEqualTo(31 + 11 + 1 - 4);
        await Assert.That(refreshed).IsEqualTo(14 + 7 - 4);
        page.OnHidden();
        await Assert.That(DeploymentLists.Peek(test.Services.Connection.Primary!)).IsNull();
    }

    [Test]
    public async Task The_profile_editors_pick_lists_take_1_request_each_when_their_form_opens_then_none()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var editor = new DevOpsDeck.App.Features.Settings.ProfileEditorViewModel(test.Services, new RecordingNavigator());
        int Count(string path) => fixtures.Requests.Count(r => r.Contains(path, StringComparison.Ordinal));
        var start = fixtures.Requests.Count;

        // The summary reads nothing; each form reads its lists once (the pipelines through the Pipelines slice's cached
        // Definitions list, the stages from the stored deploy runs: no request), and opening a form again reads nothing.
        await Assert.That(fixtures.Requests.Count).IsEqualTo(start);
        await Assert.That(editor.StartAction("profile:edit:environments")).IsTrue();
        await editor.WhenPickListsLoadedAsync();
        await Assert.That(editor.StartAction("profile:edit:versioning")).IsTrue();
        await editor.WhenPickListsLoadedAsync();
        await Assert.That(editor.StartAction("profile:edit:deployments")).IsTrue();
        await editor.WhenPickListsLoadedAsync();
        var opened = fixtures.Requests.Count - start;
        foreach (var section in new[] { "environments", "versioning", "deployments", "environments" })
        {
            editor.StartAction("profile:back");
            editor.StartAction($"profile:edit:{section}");
            await editor.WhenPickListsLoadedAsync();
        }

        await Assert.That(opened).IsEqualTo(3);
        await Assert.That(Count("/_apis/wit/fields")).IsEqualTo(1);
        await Assert.That(Count("/_apis/git/repositories")).IsEqualTo(1);
        await Assert.That(Count("/_apis/build/definitions")).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Count - start).IsEqualTo(3);
        await Assert.That(editor.PickLists!.WorkItemFields.Options.Select(o => o.Value)).Contains("Custom.OnTest");
        await Assert.That(editor.PickLists.Pipelines.Options.Select(o => o.Label)).Contains("orders-api Deploy");
        await Assert.That(editor.PickLists.Repositories.Failure).IsNull();
    }

    [Test]
    public async Task A_pick_list_that_failed_takes_no_request_when_its_field_opens_or_is_typed_in_and_1_when_its_form_opens_again()
    {
        var routes = SampleJson.Organisation().Status("Sample%20Project/_apis/wit/fields", System.Net.HttpStatusCode.InternalServerError);
        using var test = new TestServices(routes);
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var editor = new DevOpsDeck.App.Features.Settings.ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.StartEmpty();
        await Assert.That(editor.StartAction("profile:edit:environments")).IsTrue();
        editor.Environments!.Add();
        int Fields() => test.Handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/fields", StringComparison.Ordinal));
        await editor.WhenPickListsLoadedAsync();
        await Assert.That(Fields()).IsEqualTo(1);
        await Assert.That(editor.PickLists!.WorkItemFields.Failure).IsNotNull();

        // The field's list opened twice and typed in: no request.
        var field = editor.Environments.Rows[0].Field;
        field.Open();
        field.IsDropDownOpen = false;
        field.Open();
        field.Text = "Custom.On";
        await editor.WhenPickListsLoadedAsync();
        await Assert.That(Fields()).IsEqualTo(1);

        // The form opened again: one read more.
        editor.StartAction("profile:back");
        editor.StartAction("profile:edit:environments");
        await editor.WhenPickListsLoadedAsync();
        await Assert.That(Fields()).IsEqualTo(2);
    }

    [Test]
    public async Task A_step_log_takes_1_request_even_the_50000_line_one()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;

        // Under the download cap (32 MB) a log is one read; only a longer one adds the list of logs and a ranged read.
        var tail = await connection.Builds.GetLogTailAsync(connection.Project, 9117, 23, LoadJobLog.Limits);

        await Assert.That(tail.TotalLines).IsEqualTo(50_033);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_jobs_steps_column_takes_no_request_and_opening_another_job_from_it_1()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;
        var log = tab.Detail.JobLog;
        var before = fixtures.Requests.Count;

        // Opening the first failed job reads its opening step's log; the column (the run's jobs, the steps, its layout)
        // comes with the timeline the pane already has.
        await Assert.That(tab.Detail.StartAction("open-job")).IsTrue();
        await log.Loaded;
        log.PaneWidth = 1200;
        log.PaneWidth = 440;
        await Assert.That(log.Outline.Count).IsEqualTo(12);
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);

        // Another job from the column: its opening step's log, nothing else.
        await Assert.That(log.Steps.MoveTo(log.Outline.OfType<LogJobRow>().Single(j => j.Name == "Contract tests"))).IsTrue();
        await Assert.That(log.Steps.OpenCurrent()).IsTrue();
        await log.Loaded;
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(2);
    }

    // A run beside has no list polling it: while its open job runs and the tab is shown, it reads the run's timeline on
    // the run list's interval (1 request each time; a running step with a log adds its log), and nothing once hidden,
    // closed or finished.
    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_running_job_beside_reads_its_timeline_every_30_s_while_shown_and_nothing_when_hidden()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9141, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;
        var log = tab.Detail.JobLog;
        await Assert.That(tab.Detail.StartAction("open-job:Build and test")).IsTrue();
        await log.Loaded;
        var before = fixtures.Requests.Count;
        var timeline = Timelines(fixtures);

        // Shown and running: 1 request (the timeline) each 30 s.
        var beat = await Wait.ForAsync(tab.BeatParkedAsync());
        await TickAsync(test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 1);
        await TickAsync(test, tab);
        await tab.Loaded;
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 2);
        // With them, once a minute, the run itself by id (its timeline is not read twice).
        await Wait.ForAsync(tab.BeatParkedAsync(beat));
        await tab.WhenIdleAsync();
        // (The run's YAML, which it has none to give while it runs, is asked with each timeline and is left out here.)
        await Assert.That(fixtures.Requests.Skip(before).Count(r => !DefaultFixtures.IsYamlRead(r))).IsEqualTo(3);

        // Hidden (another tab shown, the side pane hidden): nothing.
        tab.OnHidden();
        await StoppedAsync(fixtures, test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 2);

        // Shown again over a minute later: the run is read again by id and its timeline with it (the job stays open), then
        // the timeline again on the next interval.
        test.Time.Advance(DevOpsDeck.App.Shared.Items.ItemTabs.StaleAfter);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.TimelineLoaded;
        await Assert.That(log.IsOpen).IsTrue();
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 3);
        await TickAsync(test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 4);

        // The window minimised: nothing.
        test.Services.Sync.Visibility.IsWindowVisible = false;
        await StoppedAsync(fixtures, test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 4);
        test.Services.Sync.Visibility.IsWindowVisible = true;
        await Assert.That(tab.IsFollowing).IsTrue();

        // The job closed: nothing.
        log.Close();
        await StoppedAsync(fixtures, test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 4);
    }

    // The race behind a rare failure of the test above: a run read again by id comes without its stages, and its timeline
    // arrived while the row was still being shown, so the row then put its own empty stages over the ones just read and
    // the open job closed. The order is forced here: every notification of the row waits for the timeline's read.
    [Test]
    public async Task A_timeline_that_arrives_while_the_run_is_still_being_shown_keeps_the_open_job()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9141, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var log = tab.Detail.JobLog;
        await Assert.That(tab.Detail.StartAction("open-job:Build and test")).IsTrue();
        await log.Loaded;
        var stages = tab.Detail.Selected!.Stages.Count;
        var row = tab.Detail.Selected;
        row.PropertyChanged += (_, e) =>
        {
            // Not for the notifications the timeline's own read raises (the row then has its stages): it is not over yet.
            if (e.PropertyName is nameof(row.Snapshot) or nameof(row.NeedsTimeline) && !row.HasTimeline)
            {
                tab.Detail.Timeline.Loaded.Wait(TimeSpan.FromSeconds(10));
            }
        };

        tab.Refresh();
        await tab.WhenIdleAsync();

        await Assert.That(log.IsOpen).IsTrue();
        await Assert.That(tab.Detail.Selected.Stages.Count).IsEqualTo(stages);
    }

    // A job waiting to start, in a run still in progress, is followed too.
    [Test]
    public async Task A_job_beside_waiting_to_start_is_followed_while_its_run_is_in_progress()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9141, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.StartAction("open-job:Publish coverage")).IsTrue();
        await tab.Detail.JobLog.Loaded;
        var timeline = Timelines(fixtures);

        await Assert.That(tab.IsFollowing).IsTrue();
        await TickAsync(test, tab);
        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline + 1);
    }

    // An interval that ended just as the tab was hidden (its continuation waiting for the UI thread behind the
    // hide) read the timeline anyway.
    [Test]
    public async Task An_interval_ending_as_the_tab_is_hidden_reads_nothing()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9141, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.StartAction("open-job:Build and test")).IsTrue();
        await tab.Detail.JobLog.Loaded;
        tab.OnHidden();
        await tab.Following;
        var timeline = Timelines(fixtures);

        // Following starts on a UI thread stand-in whose posts wait until pumped.
        var ui = new QueuedContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            tab.OnShown();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        test.Time.Advance(PipelineRunLists.VisibleInterval);
        tab.OnHidden();
        ui.RunAll();
        await tab.Following;

        await Assert.That(Timelines(fixtures)).IsEqualTo(timeline);
    }

    // A finished job beside is not polled.
    [Test]
    public async Task A_finished_job_beside_reads_nothing_on_its_own()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.StartAction("open-job")).IsTrue();
        await tab.Detail.JobLog.Loaded;

        // A tab's idle does not wait for the tests and coverage (nor the names of its test runs): counted after them.
        await tab.Detail.Tests.Loaded;
        var before = fixtures.Requests.Count;

        await StoppedAsync(fixtures, test, tab);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_abandoned_group_takes_none_while_off_or_hidden_2_in_mine_1_in_all_active_and_none_per_row()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new PullRequestsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        static bool Abandoned(string r) => r.Contains("searchCriteria.status=abandoned", StringComparison.Ordinal);

        // Off (the default): never, also on F5 and in All active.
        await page.Panel.RefreshAndWaitAsync();
        page.StartAction("view:All active");
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Count(Abandoned)).IsEqualTo(0);

        // On in All active: one list call for the project, nothing for its rows.
        var before = fixtures.Requests.Count;
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        var sent = fixtures.Requests.Skip(before).ToList();
        await Assert.That(sent.Count(Abandoned)).IsEqualTo(1);
        await Assert.That(sent.Count).IsEqualTo(1);

        // On in Mine: two (created by me, reviewed by me).
        page.StartAction("view:Mine");
        before = fixtures.Requests.Count;
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        sent = [.. fixtures.Requests.Skip(before)];
        await Assert.That(sent.Count(Abandoned)).IsEqualTo(2);
        await Assert.That(sent.Count).IsEqualTo(2);

        // Hidden: none, however long.
        page.OnHidden();
        before = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromHours(1));
        await Assert.That(fixtures.Requests.Skip(before).Count(Abandoned)).IsEqualTo(0);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    private static int Timelines(DefaultFixtures fixtures) => fixtures.Requests.Count(r => r.Contains("/timeline", StringComparison.Ordinal));

    // One poll interval on: waits until the follow loop waits on its timer (so the clock's step ends that wait), steps the
    // clock, then waits until the loop has gone round and waits again (so the read it starts has started), and for that
    // read. No real-time wait: under load a fixed one let the step land before the timer was set, and the count was off.
    private static async Task TickAsync(TestServices test, PipelineRunItemTab tab)
    {
        await Assert.That(tab.IsFollowing).IsTrue();
        var parked = await Wait.ForAsync(tab.ParkedAsync());
        test.Time.Advance(PipelineRunLists.VisibleInterval);
        await Wait.ForAsync(tab.ParkedAsync(parked));
        await tab.Detail.TimelineLoaded;
    }

    // Not following, and its loop has ended (no read can come from it any more); then an interval on, which then can
    // start nothing (a wait of real time let a late read pass under load).
    private static async Task StoppedAsync(DefaultFixtures fixtures, TestServices test, PipelineRunItemTab tab)
    {
        await Assert.That(tab.IsFollowing).IsFalse();
        await tab.Following;
        var before = Timelines(fixtures);
        test.Time.Advance(PipelineRunLists.VisibleInterval);
        await tab.Detail.TimelineLoaded;
        await Assert.That(Timelines(fixtures)).IsEqualTo(before);
    }

    // A UI thread stand-in: posts wait in a queue until RunAll.
    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback, object?)> _posted = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_posted)
            {
                _posted.Enqueue((d, state));
            }
        }

        public void RunAll()
        {
            while (true)
            {
                (SendOrPostCallback Callback, object? State) next;
                lock (_posted)
                {
                    if (!_posted.TryDequeue(out next))
                    {
                        return;
                    }
                }

                next.Callback(next.State);
            }
        }
    }

    [Test]
    public async Task Deploy_approvals_take_11_requests_then_7()
    {
        using var fixtures = new DefaultFixtures();

        var first = await LoadApprovals.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadApprovals.RunAsync(fixtures.Connection, first, CancellationToken.None);

        // The list, the runs, 2 pipelines, 3 timelines, 2 check suites and 2 configurations; then without the checks.
        await Assert.That(afterFirst).IsEqualTo(11);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(7);
    }

    [Test]
    public async Task Avatars_take_1_request_per_person_shown_then_none()
    {
        using var fixtures = new DefaultFixtures();
        var people = new[]
        {
            new PersonKey("5a3c1e00-0000-4000-8000-000000000001", "Alex Example", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAx"),
            new PersonKey("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx"),
            new PersonKey("5a3c1e00-0000-4000-8000-000000000012", "Ivo Sample", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEy"),
            new PersonKey("5a3c1e00-0000-4000-8000-000000000002", "Robin Sample", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAy"),
        };
        var group = new PersonKey("5a3c1e00-0000-4000-8000-000000000301", "[Sample Project]\\Release approvers", IsGroup: true, "vssgp.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMzAx");
        using (var source = new AvatarSource(() => fixtures.Connection, fixtures.Snapshots, fixtures.Time, AvatarSourceSetup.Decode))
        {
            // A page of N people, each on several rows at once (an author of three pull requests, a reviewer, a
            // commenter): N requests, whatever the number of avatars; a group none.
            var avatars = people.Concat(people).Concat(people).Append(group).Select(p => source.GetAsync(p, CancellationToken.None));
            var pictures = await Task.WhenAll(avatars);
            await Assert.That(pictures.Count(p => p is not null)).IsEqualTo(12);
        }

        var afterFirst = fixtures.Requests.Count;
        using (var nextRun = new AvatarSource(() => fixtures.Connection, fixtures.Snapshots, fixtures.Time, AvatarSourceSetup.Decode))
        {
            await Task.WhenAll(people.Select(p => nextRun.GetAsync(p, CancellationToken.None)));
        }

        // 3 pictures and Robin Sample's auto-generated one; the next run reads them all from snapshots.db.
        await Assert.That(afterFirst).IsEqualTo(4);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(0);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Opening_a_person_card_takes_no_request()
    {
        using var fixtures = new DefaultFixtures();
        var noor = new PersonKey("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx");
        var sam = new PersonKey("5a3c1e00-0000-4000-8000-0000000009ff", "Sam Sample", Descriptor: "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwOWZm");
        await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        using var source = new AvatarSource(() => fixtures.Connection, fixtures.Snapshots, fixtures.Time, AvatarSourceSetup.Decode, decodeLarge: AvatarSourceSetup.Decode);

        // Noor Sample's picture was shown in a row (1 request, kept); Sam Sample's never was.
        await source.GetAsync(noor, CancellationToken.None);
        var before = fixtures.Requests.Count;

        // What a card asks: the facts, and the large picture from the kept bytes. Sam's card has none: initials.
        var facts = source.Facts(noor);
        var large = await source.GetLargeAsync(noor, CancellationToken.None);
        var none = await source.GetLargeAsync(sam, CancellationToken.None);

        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(0);
        await Assert.That(facts.SignInName).IsEqualTo("noor@example.test");
        await Assert.That(large).IsNotNull();
        await Assert.That(none).IsNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Person_mentions_take_one_identities_read_for_those_nothing_names_and_none_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var selection = fixtures.Requests.Count;
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        var asked = fixtures.Requests.Skip(selection).ToList();

        // !4821 mentions a reviewer, someone only in a thread's identities and the signed-in user (known from what the
        // selection reads anyway) and two ids nothing carries: both are asked for in one Identities - Read Identities
        // call on the identity service, the only request that leaves the organisation's host for a mention.
        var offHost = asked.Where(r => !r.StartsWith("GET Sample Project/", StringComparison.Ordinal) && !r.StartsWith("POST ", StringComparison.Ordinal)).ToList();
        await Assert.That(offHost.Count(r => r.Contains("_apis/identities", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(offHost.Single(r => r.Contains("_apis/identities", StringComparison.Ordinal)))
            .Contains("identityIds=5a3c1e000000400080000000000009ff,5a3c1e000000400080000000000009fe&queryMembership=None&api-version=7.1");
        await Assert.That(offHost.Where(r => !r.Contains("_apis/identities", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(panel.Detail.Mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009ff"))!.Text).IsEqualTo("@Sam Sample");
        await Assert.That(panel.Detail.Mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009fe"))).IsNull();

        // Selecting it again, after another pull request, asks for nobody: the names, and who was not returned, are kept.
        panel.Detail.Selected = panel.CreatedByMe.First(r => r.Id != 4821);
        await panel.Detail.AllLoaded;
        var again = fixtures.Requests.Count;
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        await Assert.That(fixtures.Requests.Skip(again).Any(r => r.Contains("_apis/identities", StringComparison.Ordinal))).IsFalse();
        await Assert.That(panel.Detail.Mentions.FindPerson(Guid.Parse("5a3c1e00-0000-4000-8000-0000000009ff"))!.Text).IsEqualTo("@Sam Sample");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Checks_link_to_their_runs_with_no_request_of_their_own()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        var before = fixtures.Requests.Count;

        // The links come from the policy evaluations and statuses the selection reads anyway (its details: 0 more requests),
        // and a refresh reads nothing more for them; opening one beside is the run tab's own read, not the pull request's.
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        var selected = fixtures.Requests.Skip(before).ToList();
        var afterSelect = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        var refreshed = fixtures.Requests.Skip(afterSelect).ToList();

        // Selecting: the pull request, its work item links, the names of the people its text mentions, the work
        // items, and their three types' states and fields (10). The checks come from the list's own reads of statuses and
        // policy evaluations, so there is no read of a check's run and none of a status's page. !4821 is in the
        // merge queue, so its merge ref's newest runs are read once, for a run newer than its check's (1): 11.
        await Assert.That(selected.Count).IsEqualTo(11);
        await Assert.That(selected.Count(r => r.Contains("branchName=", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(selected.Count(r => r.Contains("/statuses", StringComparison.Ordinal) || r.Contains("policy/evaluations", StringComparison.Ordinal))).IsEqualTo(0);

        // Refreshing: the two lists (2), the threads, statuses and evaluations of the selected one and the 3 that wait for
        // my review (12), the statuses of !4817 in the merge queue (1), and the selection's work item links, batch and newer
        // runs (3), 18 in all. The selection uses the list's threads.
        await Assert.That(refreshed.Count).IsEqualTo(18);
        await Assert.That(refreshed.Count(r => r.Contains("/statuses", StringComparison.Ordinal))).IsEqualTo(5);

        await Assert.That(detail.Checks.Entries.Count(c => c.IsLink)).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("_apis/build/", StringComparison.Ordinal) && !r.Contains("branchName=", StringComparison.Ordinal))).IsFalse();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("quality.example.com", StringComparison.Ordinal))).IsFalse();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_finished_build_checks_tests_are_at_most_1_read_per_kind_on_selection_and_never_in_a_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        async Task SelectAsync(int id)
        {
            detail.Selected = detail.Selection.Rows().Single(r => r.Id == id);
            await Wait.RoundsAsync(
                async () =>
                {
                    await detail.AllLoaded;
                    await detail.Checks.Tests.Loaded;
                },
                () => !detail.Checks.Tests.IsLoading);
        }

        // The lists' loads read no test results.
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);

        // !4821's one build check is running (9120): nothing.
        var before = fixtures.Requests.Count;
        await SelectAsync(4821);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);

        // !4809's failed check (9151): its test runs, the first failed test run's first three results, the coverage summary.
        before = fixtures.Requests.Count;
        await SelectAsync(4809);
        var reads = fixtures.Requests.Skip(before).Where(DefaultFixtures.IsTestsRead).ToList();
        await Assert.That(reads).IsEquivalentTo(
            [
                "GET Sample Project/_apis/test/runs?buildUri=vstfs%3A%2F%2F%2FBuild%2FBuild%2F9151&includeRunDetails=true&$top=100&api-version=7.1",
                "GET Sample Project/_apis/test/Runs/30460/results?outcomes=Failed%2CError%2CTimeout%2CAborted&$top=3&api-version=7.1",
                "GET Sample Project/_apis/test/codecoverage?buildId=9151&api-version=7.1-preview.1",
            ],
            CollectionOrdering.Matching);

        // A refresh, another pull request and back: kept on the row, so nothing again.
        before = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        await SelectAsync(4821);
        await SelectAsync(4809);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_selected_runs_tests_and_coverage_are_read_once_on_selection_and_never_in_a_poll()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        // The run the page selects first (it published nothing): its test runs, the coverage summary and modules.
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(3);

        // 9117: its test runs, the failed results of its two test runs with failures, the first and the last result of each
        // of its four counted test runs (to name them by their assembly; the earlier attempt is not read), the coverage
        // summary and modules.
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(13);
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/results?$top=1&", StringComparison.Ordinal))).IsEqualTo(4);
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/results?$skip=", StringComparison.Ordinal))).IsEqualTo(4);

        // 9111: three test runs named by both ends each, read side by side, and the coverage summary and modules (its file
        // tree reads nothing more).
        before = fixtures.Requests.Count;
        await Assert.That(page.StartAction("select-run:9111")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(9);

        // A poll of the page's lists reads none of them again.
        before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(page.Refresh);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_selected_run_a_poll_sees_finished_reads_its_tests_and_coverage_once_more_and_never_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-run:9120")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.Tests.IsRunActive).IsTrue();

        // The poll's answer has 9120 finished: the one read a poll starts (its partial results were read while running).
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) ? Finished(body, 9120) : body;
        var before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(page.Refresh);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(3);
        await Assert.That(page.Panel.Detail.Tests.IsRunActive).IsFalse();

        // Later polls read none of them again.
        before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(page.Refresh);
        await page.WhenLoadedAsync();
        await test.Sync.RefreshedAsync(page.Refresh);
        await page.WhenLoadedAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);
    }

    // A build list's answer with one build finished (succeeded).
    private static string Finished(string body, int id)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(body)!;
        foreach (var build in node["value"]!.AsArray())
        {
            if ((int)build!["id"]! == id)
            {
                build["status"] = "completed";
                build["result"] = "succeeded";
                build["finishTime"] = "2026-12-14T09:30:00Z";
            }
        }

        return node.ToJsonString();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Why_a_check_failed_is_1_timeline_per_failed_build_check_on_selection_and_in_a_refresh_only_for_a_new_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        static bool IsTimeline(string r) => r.Contains("_apis/build/builds/", StringComparison.Ordinal) && r.Contains("/timeline", StringComparison.Ordinal);

        // The lists' loads read no timeline: the reason is read only for the selection.
        await Assert.That(fixtures.Requests.Count(IsTimeline)).IsEqualTo(0);

        // !4809 has one failed build check with a run (9151): one timeline, its only extra request.
        var before = fixtures.Requests.Count;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
        await detail.AllLoaded;
        await detail.Checks.Failures.Loaded;
        var timelines = fixtures.Requests.Skip(before).Where(IsTimeline).ToList();
        await Assert.That(timelines.Count).IsEqualTo(1);
        await Assert.That(timelines[0]).StartsWith("GET Sample Project/_apis/build/builds/9151/timeline");

        // A refresh, another pull request and back: the reason is kept on the row, so no timeline again.
        var afterSelect = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        detail.Selected = panel.CreatedByMe.First(r => r.Id != 4809);
        await detail.AllLoaded;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
        await detail.AllLoaded;
        await detail.Checks.Failures.Loaded;
        await Assert.That(fixtures.Requests.Skip(afterSelect).Count(IsTimeline)).IsEqualTo(0);
        await Assert.That(detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI").HasFailureText).IsTrue();

        // A refresh in which the failed check has a new run that failed too (9117): that run's timeline, once.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("_apis/policy/evaluations", StringComparison.Ordinal)
            ? body.Replace("\"buildId\": 9151", "\"buildId\": 9117", StringComparison.Ordinal)
            : body;
        var beforeNewRun = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        await Wait.RoundsAsync(
            async () =>
            {
                await detail.AllLoaded;
                await detail.Checks.Failures.Loaded;
            },
            () => !detail.Checks.Failures.IsLoading);
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        var newRun = fixtures.Requests.Skip(beforeNewRun).Where(IsTimeline).ToList();
        await Assert.That(newRun.Count).IsEqualTo(1);
        await Assert.That(newRun[0]).StartsWith("GET Sample Project/_apis/build/builds/9117/timeline");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_commit_is_read_only_when_opened_in_1_request_and_each_file_in_1_or_2()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        static bool IsCommitRead(string r) => r.Contains("/commits/86f7e437faa5a7fce15d1ddcb9eaeaea377667b8", StringComparison.Ordinal)
            || r.Contains("/commits/e9d71f5ee7c92d6dc9e92ffdad17b8bd49418f98", StringComparison.Ordinal);

        // Selecting, the Commits tab and a refresh read no commit's changes.
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Commits);
        await detail.AllLoaded;
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Any(IsCommitRead)).IsFalse();

        // Opening a commit: Commits - Get with its changes, 1 request.
        var start = fixtures.Requests.Count;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;
        var opened = fixtures.Requests.Skip(start).ToList();
        await Assert.That(opened.Count).IsEqualTo(1);
        await Assert.That(opened[0]).Contains("changeCount=1000");

        // An edited file: both sides by path (no object ids in a commit's changes); an added or deleted file: one side.
        async Task<int> OpenFile(string path)
        {
            var before = fixtures.Requests.Count;
            await Assert.That(detail.StartAction("open-file:" + path)).IsTrue();
            await detail.AllLoaded;
            return fixtures.Requests.Count - before;
        }

        await Assert.That(await OpenFile("/src/Export/RetryBudget.cs")).IsEqualTo(2);
        await Assert.That(await OpenFile("/src/Export/TenantBudget.cs")).IsEqualTo(1);
        await Assert.That(await OpenFile("/src/Export/RetryPolicy.cs")).IsEqualTo(1);
        await Assert.That(await OpenFile("/src/Export/Options/ExportRetryOptions.cs")).IsEqualTo(2);

        // Back to the Commits tab and the same commit again: what was read is kept.
        detail.CloseCommit();
        var again = fixtures.Requests.Count;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(again);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Whole_file_find_and_the_matching_word_read_nothing_the_diff_has_both_sides_whole()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("open-file:/src/Export/ExportWorker.cs")).IsTrue();
        await detail.AllLoaded;

        // The blobs read are the whole files (the gaps are only how they are drawn), so Shift+W on and off costs 0, and
        // so do the matching word and the find box, which search both sides whole, folded lines too, and a click on the
        // marks strip that opens a folded region. The keys go through the slice's key map, as the router sends them.
        var before = fixtures.Requests.Count;
        bool Key(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers) =>
            PullRequestKeyboard.ActionFor(key, modifiers) is { } name && detail.StartAction(name);

        await Assert.That(Key(Avalonia.Input.Key.W, Avalonia.Input.KeyModifiers.Shift)).IsTrue();
        await Assert.That(detail.FileDiff.WholeFile).IsTrue();
        await Assert.That(Key(Avalonia.Input.Key.W, Avalonia.Input.KeyModifiers.Shift)).IsTrue();
        await Assert.That(detail.FileDiff.WholeFile).IsFalse();
        await Assert.That(detail.StartAction("find:export")).IsTrue();
        await Assert.That(detail.FileDiff.Find.FindMatches.Count).IsGreaterThan(0);

        // A click on a mark in a folded region ("a" is on nearly every line, folded ones too): it opens, still nothing read.
        await Assert.That(detail.StartAction("find:a")).IsTrue();
        var folded = detail.FileDiff.Find.Marks.First(m => m.At is { } at && detail.FileDiff.Layout!.IsHidden(at));
        detail.FileDiff.Find.GoToMarkCommand.Execute(folded);
        await Assert.That(detail.FileDiff.Layout!.IsHidden(folded.At!.Value)).IsFalse();
        await Assert.That(detail.StartAction("find:export")).IsTrue();
        await Assert.That(detail.StartAction(PullRequestActions.FindNext.Name)).IsTrue();
        await Assert.That(detail.StartAction("find-case:on")).IsTrue();
        await Assert.That(detail.StartAction(PullRequestActions.FindPrevious.Name)).IsTrue();
        await Assert.That(detail.StartAction("word:Export")).IsTrue();
        await Assert.That(Key(Avalonia.Input.Key.Down, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift)).IsTrue();
        await Assert.That(Key(Avalonia.Input.Key.Up, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift)).IsTrue();

        await Assert.That(detail.StartAction("word:")).IsTrue();
        await Assert.That(detail.FileDiff.Find.MatchWord).IsNull();
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Threads_are_read_tracked_to_the_latest_iteration_once_the_files_are_known()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        static bool IsThreadsRead(string r) => r.StartsWith("GET ", StringComparison.Ordinal) && r.Contains("/pullRequests/4821/threads", StringComparison.Ordinal);

        // Selecting uses the list's untracked threads. The latest iteration is not known yet.
        var selection = fixtures.Requests.Count;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        var selected = fixtures.Requests.Skip(selection).Where(IsThreadsRead).ToList();
        await Assert.That(selected).IsEmpty();
        await Assert.That(detail.Comments.UnresolvedThreads).IsNotEmpty();

        // The Files tab: the iterations, the changes, and the threads once more, tracked to iteration 3.
        var files = fixtures.Requests.Count;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        var tracked = fixtures.Requests.Skip(files).ToList();
        await Assert.That(tracked.Count).IsEqualTo(3);
        await Assert.That(tracked.Single(IsThreadsRead)).Contains("iteration=3");

        // A diff then reads only its blobs; another pull request and back again read no threads (both are kept).
        var diff = fixtures.Requests.Count;
        await Assert.That(detail.StartAction("open-file:/src/Export/TenantBudget.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Skip(diff).Any(IsThreadsRead)).IsFalse();
        detail.Selected = panel.CreatedByMe.First(r => r.Id != 4821);
        await detail.AllLoaded;
        var back = fixtures.Requests.Count;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Skip(back).Any(IsThreadsRead)).IsFalse();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_pull_request_whose_mentions_are_all_known_reads_no_identity()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var selection = fixtures.Requests.Count;
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
        await panel.Detail.AllLoaded;

        await Assert.That(fixtures.Requests.Skip(selection).Any(r => r.Contains("vssps", StringComparison.OrdinalIgnoreCase) || r.Contains("_apis/identities", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Work_items_take_12_requests_then_4()
    {
        using var fixtures = new DefaultFixtures();

        await LoadWorkItemsAsync(fixtures);
        var afterFirst = fixtures.Requests.Count;
        await LoadWorkItemsAsync(fixtures);

        // Iterations, WIQL, 2 batches and the states and type of 4 types; then the states and types are cached.
        await Assert.That(afterFirst).IsEqualTo(12);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(4);
    }

    [Test]
    public async Task The_sprints_pages_team_items_take_15_requests_then_5()
    {
        using var fixtures = new DefaultFixtures();

        await LoadTeamWorkItemsAsync(fixtures);
        var afterFirst = fixtures.Requests.Count;
        await LoadTeamWorkItemsAsync(fixtures);

        // Iterations, the team's areas, WIQL, 2 batches and the states and type of 4 types, and once a connection the team's
        // settings and backlog configuration (the order field's name); then the states, types and settings are cached.
        await Assert.That(afterFirst).IsEqualTo(15);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(5);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/teamfieldvalues", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_backlog_view_takes_17_requests_then_9()
    {
        using var fixtures = new DefaultFixtures();
        var states = new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        var list = await DevOpsDeck.App.Features.Sprints.LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        _ = await DevOpsDeck.App.Features.Sprints.LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None);

        // Iterations, the team's settings and backlog configuration, its areas, the stories WIQL and their batch, the
        // children WIQL and their batch (one each: 11 stories, 26 children), the batch for the stories' one parent outside the backlog (Feature 4090), and the states and type of 4 types; a refresh
        // (or a poll: the same read) reads all but the states and types again.
        await Assert.That(fixtures.Requests.Take(afterFirst).Select(Shape)).IsEquivalentTo(
            [
                "iterations", "teamsettings", "backlogconfiguration", "teamfieldvalues", "wiql", "workitemsbatch", "wiql", "workitemsbatch", "workitemsbatch",
                "states", "type", "states", "type", "states", "type", "states", "type",
            ],
            CollectionOrdering.Any);
        await Assert.That(afterFirst).IsEqualTo(17);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(9);
        await Assert.That(list.Stories.Count).IsEqualTo(11);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        static string Shape(string uri)
        {
            var path = uri.Split('?')[0];
            var last = path[(path.LastIndexOf('/') + 1)..];
            return path.Contains("/workitemtypes/", StringComparison.Ordinal) && last != "states" ? "type" : last;
        }
    }

    [Test]
    public async Task A_level_above_the_stories_takes_7_requests_with_its_types_states_then_3_and_the_tick_2_more()
    {
        using var fixtures = new DefaultFixtures();
        var states = new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        var team = DevOpsDeck.App.Features.Sprints.TeamReads.For(fixtures.Connection, fixtures.Time);
        await team.SprintsAsync(CancellationToken.None);
        await team.BacklogAsync(CancellationToken.None);
        await team.AreasAsync(CancellationToken.None);
        async Task<int> ReadAsync(bool withFinished)
        {
            var before = fixtures.Requests.Count;
            await DevOpsDeck.App.Features.Sprints.LoadBacklog.RunLevelAsync(
                fixtures.Connection, states, "Custom.IdeaCategory", withFinished, team, CancellationToken.None);
            return fixtures.Requests.Count - before;
        }

        // The items' WIQL and batch and their parents' batch; once a day the states and type of Idea (which the
        // configuration maps in part) and of the parent's type. A poll reads no states.
        await Assert.That(await ReadAsync(withFinished: false)).IsEqualTo(7);
        await Assert.That(await ReadAsync(withFinished: false)).IsEqualTo(3);
        await Assert.That(await ReadAsync(withFinished: true)).IsEqualTo(5);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    // On one thread, as the app's UI thread: without it the page's reads (the board's list and backlog settings, the
    // pane's comments and children) are applied on pool threads at once, and two of them can change one list together.
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_move_reads_the_storys_children_fresh_then_sends_one_patch_per_item_and_reads_the_list_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await DevOpsDeck.App.Tests.Features.Sprints.BacklogViewTests.OpenBacklogAsync(test);
        static string Shape(string uri)
        {
            var path = uri.Split('?')[0];
            return path[(path.LastIndexOf('/') + 1)..] is var last && int.TryParse(last, out _) ? "workitem" : last;
        }

        // 4160 in the backlog, with open children: the sprints and the team's settings (what the lists keep may be old), the
        // WIQL by parent and its batch, though the view lists them (its copy may be a poll old), then the dialog.
        string[] team = ["iterations", "teamsettings", "backlogconfiguration"];
        _ = page.StartAction("select-work-item:4160");
        var before = fixtures.Requests.Count;
        _ = page.StartAction("move-to-sprint:Sprint 24");
        await page.Backlog.Detail.Moving;
        await Assert.That(fixtures.Requests.Skip(before).Select(Shape)).IsEquivalentTo([.. team, "wiql", "workitemsbatch"], CollectionOrdering.Matching);

        // Confirm: the 4 PATCHes, each after its project check, then the list is read again (as a poll: 5, with the
        // sprints, settings and areas it has); the pane reads the story's own texts again since its revision changed (its own rule).
        var asked = fixtures.Requests.Count;
        test.Services.Actions.Confirm();
        await test.Services.Actions.LastRun;
        await test.Sync.WhenSettledAsync();
        await page.WhenLoadedAsync();
        var sent = fixtures.Requests.Skip(asked).ToList();
        await Assert.That(sent.Take(8).Select(Shape)).IsEquivalentTo(
            ["workitemsbatch", "workitem", "workitemsbatch", "workitem", "workitemsbatch", "workitem", "workitemsbatch", "workitem"], CollectionOrdering.Matching);
        await Assert.That(sent.Count(r => r.StartsWith("PATCH", StringComparison.Ordinal))).IsEqualTo(4);
        await Assert.That(sent.Count(r => r.Contains("/_apis/work/", StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(sent.Count(r => r.Contains("top=401", StringComparison.Ordinal))).IsEqualTo(1);

        // 4165 with no children: the same three and the WIQL only (no batch for none), then the project check and its 1 PATCH.
        _ = page.StartAction("select-work-item:4165");
        before = fixtures.Requests.Count;
        _ = page.StartAction("move-to-sprint:Sprint 24");
        await page.Backlog.Detail.Moving;
        await test.Services.Actions.LastRun;
        await Assert.That(fixtures.Requests.Skip(before).Take(6).Select(Shape)).IsEquivalentTo([.. team, "wiql", "workitemsbatch", "workitem"], CollectionOrdering.Matching);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_sprints_view_reads_the_backlog_settings_once_and_the_backlog_view_reads_only_while_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await DevOpsDeck.App.Tests.Features.Sprints.BacklogViewTests.OpenAsync(test);
        int Count(string path) => fixtures.Requests.Count(r => r.Contains(path, StringComparison.Ordinal));

        // The Sprints view: its list, and the team's backlog settings once (2 requests) for Move to sprint.
        await Assert.That(Count("/_apis/work/teamsettings?")).IsEqualTo(1);
        await Assert.That(Count("/_apis/work/backlogconfiguration")).IsEqualTo(1);
        await Assert.That(Count("top=401")).IsEqualTo(0);
        page.OnHidden();
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(Count("/_apis/work/backlogconfiguration")).IsEqualTo(1);

        // The Backlog view reads its list, with the settings read already; hidden, nothing more.
        await Assert.That(page.StartAction("view:backlog")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(Count("top=401")).IsEqualTo(1);
        await Assert.That(Count("/_apis/work/backlogconfiguration")).IsEqualTo(1);
        page.OnHidden();
        var hidden = fixtures.Requests.Count;
        fixtures.Time.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(50);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(hidden);
    }

    [Test]
    public async Task All_active_pull_requests_take_1_request_per_100_and_no_detail_calls()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.AllActiveAsync(fixtures.Connection, CancellationToken.None);

        // 21 active pull requests: one page of 100. At most 3 pages (the cap of 300); details load on selection only.
        await Assert.That(list.Items.Count).IsEqualTo(21);
        await Assert.That(list.MayHaveMore).IsFalse();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task The_pull_request_lists_read_the_repositories_once_then_not_for_a_day()
    {
        using var fixtures = new DefaultFixtures();
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);

        await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);

        // The list's answer carries no default branch, so the project's repositories are read once (1 request);
        // the next refresh reads only the list again.
        await Assert.That(afterFirst).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(1);
    }

    [Test]
    public async Task Version_tags_take_6_requests_then_2()
    {
        using var fixtures = new DefaultFixtures();

        var first = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await LoadVersionTags.RunAsync(fixtures.Connection, first, CancellationToken.None);

        // The iterations, the repositories (for the repository's id), the tags, one commits batch for the 4 lightweight
        // tags' dates and the 2 annotated tags; then the iterations and the tags (dates and id kept).
        await Assert.That(afterFirst).IsEqualTo(6);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(2);
    }

    [Test]
    public async Task A_versions_contents_take_9_requests_then_none()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        // The work item types' states and types as the work item lists leave them in the store (read once a day).
        await new LinkedWorkItems(fixtures.Connection, fixtures.Snapshots, fixtures.Time).LoadAsync([4101, 4102, 4103, 4090], CancellationToken.None);
        var loader = new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        var range = VersionRanges.Of(new VersionNumber(2, 8, 0), data.Tags)!;
        var before = fixtures.Requests.Count;

        await loader.RunAsync(data, range, CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await loader.RunAsync(data, range, CancellationToken.None);

        // The range's commits, those of the five older lines' patches in v2.8.0's window (v2.6.5, v2.6.6, v2.7.1, v2.6.7 and
        // v2.6.8: all of them, up to MaxEarlierPatches), one artifact query for all, the work items and their stories; then
        // nothing (a range between tags is kept for the run). With the fixtures of before (v2.7.1 the only one): 5.
        await Assert.That(afterFirst - before).IsEqualTo(9);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(afterFirst);

        // Main since v2.8.0: its range (no earlier patch since), the artifact query, the work items and their stories,
        // every time (a branch moves).
        var main = VersionRanges.NextOnMain(data.Tags, fixtures.Connection.Profile.Versioning!)!;
        await loader.RunAsync(data, main, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(4);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task What_is_new_in_an_approval_takes_5_requests_after_the_tags_and_none_when_refused()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var contents = test.Services.ApprovalContents;

        // The work item types' states as the work item lists leave them in the store.
        await new LinkedWorkItems(fixtures.Connection, test.Services.Sync.Store, fixtures.Time).LoadAsync([4101, 4102, 4103, 4090], CancellationToken.None);
        using (var releases = ReleaseLists.Acquire(fixtures.Connection, test.Services.Sync))
        {
            await releases.Value.WhenLoadedAsync();
            var before = fixtures.Requests.Count;
            var read = await contents.ReadAsync(fixtures.Connection, "v2.7.1", "v2.8.0", again: false, CancellationToken.None);
            var first = fixtures.Requests.Count - before;
            await contents.ReadAsync(fixtures.Connection, "v2.7.1", "v2.8.0", again: false, CancellationToken.None);

            // Both ranges, the artifact query and the work items; the stories above them are the fifth, once their level is known.
            await Assert.That(read.Read).IsTrue();
            await Assert.That(first).IsLessThanOrEqualTo(5);
            await Assert.That(first).IsEqualTo(4);
            await Assert.That(fixtures.Requests.Count - before).IsEqualTo(first);

            // F5: the work items again, whose states may have moved.
            await contents.ReadAsync(fixtures.Connection, "v2.7.1", "v2.8.0", again: true, CancellationToken.None);
            await Assert.That(fixtures.Requests.Count - before).IsEqualTo(first + 1);
        }

        // The repositories are refused: nothing is sent, and it says so.
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.Releases], fixtures.Time.GetUtcNow()) });
        var sent = fixtures.Requests.Count;
        var refused = await contents.ReadAsync(fixtures.Connection, "v2.7.0", "v2.8.0", again: true, CancellationToken.None);
        await Assert.That((contents.IsLeftOut(fixtures.Connection), refused.Read)).IsEqualTo((true, false));
        await Assert.That(refused.Problem!).Contains("refused");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(sent);
    }

    [Test]
    public async Task A_versions_contents_on_an_empty_store_read_the_types_states_too()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var before = fixtures.Requests.Count;

        await new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time)
            .RunAsync(data, VersionRanges.Of(new VersionNumber(2, 8, 0), data.Tags)!, CancellationToken.None);

        // The 9, and the states and type of Task, User Story, Bug and (for 4124's parent) Feature.
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(17);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_releases_page_takes_50_requests_then_16_and_a_version_9_then_none_and_opening_a_sprint_none()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var afterFirst = fixtures.Requests.Count;

        var releases = page.Board.Lists!.Source;
        var deployments = page.Board.TargetLists!.Source;
        var releasesParked = await releases.ParkedAsync();
        var deploymentsParked = await deployments.ParkedAsync();
        var releasesAgain = releases.ParkedAsync(releasesParked.Number);
        var deploymentsAgain = deployments.ParkedAsync(deploymentsParked.Number);
        page.Refresh();
        await Task.WhenAll(releasesAgain, deploymentsAgain);
        await page.WhenLoadedAsync();
        var afterRefresh = fixtures.Requests.Count;

        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var afterSelect = fixtures.Requests.Count;
        await Assert.That(page.StartAction("select-version:v2.7.1")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();

        // Opening an earlier and a later sprint reads nothing, nor does hiding them: the sprints and tags are already read.
        page.Board.ShowEarlier();
        page.Board.ShowLater();
        page.Board.HideEarlier();
        page.Board.HideLater();
        await page.WhenLoadedAsync();

        // First show: the version tags' 6 and the deploy targets' 31 (Version_tags_take_6_requests_then_2,
        // The_deploy_targets_take_31_requests_then_14), then the first row's contents (v2.7.1) on an empty store: its
        // range, the artifact query, the work items, their stories, the signed-in user (once per connection) and the
        // states and type of Task, Bug, User Story and Feature (once a day): 13. A refresh: the tags' 2 and the targets'
        // 14; v2.7.1's range is between tags, so its contents are not read again. v2.8.0: its range, the commits of the
        // five older lines' patches in its window, the artifact query, the work items and their stories (the types are
        // read): 9; then nothing, every range kept. (Before the older-line hotfixes and run 9134: 45, 14 and 5;
        // before search-indexer's targets: 46, 14 and 9.)
        await Assert.That(afterFirst).IsEqualTo(50);
        await Assert.That(afterRefresh - afterFirst).IsEqualTo(16);
        await Assert.That(afterSelect - afterRefresh).IsEqualTo(9);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(afterSelect);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_releases_page_reads_nothing_while_the_window_is_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var releases = page.Board.Lists!.Source;
        var deployments = page.Board.TargetLists!.Source;
        var releasesFirst = await releases.ParkedAsync();
        var deploymentsFirst = await deployments.ParkedAsync();

        test.Services.Sync.Visibility.IsWindowVisible = false;
        var releasesPaused = await releases.ParkedAsync(releasesFirst.Number);
        var deploymentsPaused = await deployments.ParkedAsync(deploymentsFirst.Number);
        var before = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromHours(1));

        // No notification kind leases either list, so the page's own lease does not keep them polling while hidden.
        await Assert.That(releasesPaused.Wait).IsNull();
        await Assert.That(deploymentsPaused.Wait).IsNull();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    // A new states cache each time, as after a restart: the snapshot store still holds the states.
    private static Task<WorkItemList> LoadTeamWorkItemsAsync(DefaultFixtures fixtures) =>
        LoadWorkItems.RunTeamAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None);

    private static Task<WorkItemList> LoadWorkItemsAsync(DefaultFixtures fixtures) =>
        LoadWorkItems.RunAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None);

    // Items opened beside by id (the side pane), each one in no list of the signed-in user. An item a running list
    // holds costs nothing of its own (ItemTabsTests).

    [Test]
    public async Task A_pull_request_by_id_takes_4_requests()
    {
        using var fixtures = new DefaultFixtures();

        var details = await LoadPullRequests.ByIdAsync(fixtures.Connection, 4760, CancellationToken.None);

        // The pull request, then its threads, statuses and policy evaluations.
        await Assert.That(details.Snapshot.Id).IsEqualTo(4760);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(4);
    }

    [Test]
    public async Task A_work_item_by_id_takes_3_requests_then_1()
    {
        using var fixtures = new DefaultFixtures();
        var links = new LinkedWorkItems(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        var first = await links.LoadWithStatesAsync([4150], CancellationToken.None);
        var afterFirst = fixtures.Requests.Count;
        await links.LoadWithStatesAsync([4150], CancellationToken.None);

        // The batch, then its type's states and type; then the batch alone (the states are kept for a day).
        await Assert.That(first.Single().Item.Id).IsEqualTo(4150);
        await Assert.That(afterFirst).IsEqualTo(3);
        await Assert.That(fixtures.Requests.Count - afterFirst).IsEqualTo(1);
    }

    [Test]
    public async Task A_pipeline_run_by_id_takes_1_request()
    {
        using var fixtures = new DefaultFixtures();

        var runs = await fixtures.Connection.Builds.ListRunsByIdAsync(fixtures.Connection.Project, [9132], CancellationToken.None);

        // The build; its pane then reads the timeline (1 more, ItemTabsTests).
        await Assert.That(runs.Single().Id).IsEqualTo(9132);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_deploy_approval_by_id_takes_6_requests()
    {
        using var fixtures = new DefaultFixtures();
        var id = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a132");

        var approval = await LoadApprovals.ByIdAsync(fixtures.Connection, id, CancellationToken.None);

        await Assert.That(approval.Id).IsEqualTo(id);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(6);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Selecting_a_work_item_takes_2_requests_and_selecting_it_again_none()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var before = fixtures.Requests.Count;

        // Task 4114: its formatted texts and relations (1) and its comments (1); no child, no mention. A child no running
        // list holds adds one batch for them all, and a work item mentioned that nothing holds one more.
        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4114));
        await panel.Detail.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(2);

        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4112));
        await panel.Detail.WhenIdleAsync();
        var again = fixtures.Requests.Count;
        panel.Detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4114));
        await panel.Detail.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(again);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_work_item_tab_reads_its_parent_with_one_batch_more_then_2_on_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // The item (a batch, its type's states and type), then its parent 4110, which no running list holds: one more batch,
        // and that type's states and type (kept for a day). With a list holding the parent, the 3 of the item alone. Then
        // the pane: the formatted texts and relations (a batch with $expand, 7.2-preview) and the comments. No page has read the
        // team's backlog settings and no list knows the item's sprint, so the tab reads them too (2, once a connection).
        static bool Pane(string r) => r.Contains("api-version=7.2-preview", StringComparison.Ordinal);
        await Assert.That(fixtures.Requests.Count(r => !Pane(r))).IsEqualTo(8);
        await Assert.That(fixtures.Requests.Count(r => !Pane(r) && r.Contains("workitemsbatch", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Count(Pane)).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(10);

        // A refresh reads the item and its parent (2); the item's revision is the same, so the pane reads nothing again.
        var before = fixtures.Requests.Count;
        tab.Refresh();
        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(2);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_pull_request_tab_refresh_reads_its_threads_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        var before = fixtures.Requests.Count;
        tab.Refresh();
        await tab.WhenIdleAsync();

        // The pull request, its threads, statuses and evaluations (4), then the pane's work item links (1): 5; the
        // threads are not read a second time.
        var refresh = fixtures.Requests.Skip(before).ToList();
        await Assert.That(refresh.Count).IsEqualTo(5);
        await Assert.That(refresh.Count(r => r.Contains("/threads", StringComparison.Ordinal))).IsEqualTo(1);
    }

    // F5 on a page with a selection, as the window does it (PaneF5): the requests it made.
    private static async Task<List<string>> F5Async(DefaultFixtures fixtures, TestServices test, Action pageRefresh, object pane, Func<Task> settled)
    {
        var before = fixtures.Requests.Count;
        await Assert.That(await PaneF5.RunAsync(test.Sync, pageRefresh, pane, settled)).IsTrue();
        return [.. fixtures.Requests.Skip(before)];
    }

    private static int Count(IEnumerable<string> requests, string part) => requests.Count(r => r.Contains(part, StringComparison.Ordinal));

    // The pull request page's panel with !4821 selected (the case's tab or view opened), and F5 and a poll on it.
    private static async Task<(List<string> F5, List<string> Poll, PullRequestDetailViewModel Detail, PullRequestPanel Panel)> PullRequestF5Async(
        DefaultFixtures fixtures, TestServices test, Func<PullRequestDetailViewModel, Task> open, Func<string, bool>? failing = null)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        if (failing is not null)
        {
            fixtures.Capture.Status = (_, uri) => failing(uri) ? System.Net.HttpStatusCode.InternalServerError : null;
        }

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await open(detail);
        fixtures.Capture.Status = null;
        var f5 = await F5Async(fixtures, test, panel.Refresh, detail, () => detail.AllLoaded);
        var before = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        return (f5, [.. fixtures.Requests.Skip(before)], detail, panel);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_and_poll_on_a_pull_request_share_one_threads_read_with_the_list()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (f5, poll, _, panel) = await PullRequestF5Async(fixtures, test, _ => Task.CompletedTask);
        using var disposed = panel;

        // The list reads the threads for both the comment count and the pane. F5 also gets the cut description.
        await Assert.That(Count(f5, "/pullRequests/4821/threads")).IsEqualTo(1);
        await Assert.That(Count(f5, "/pullRequests/4821/workitems")).IsEqualTo(1);
        await Assert.That(Count(f5, "_apis/wit/workitemsbatch")).IsEqualTo(1);
        await Assert.That(Count(f5, "_apis/git/pullrequests/4821?")).IsEqualTo(1);
        await Assert.That(Count(f5, "/commits")).IsEqualTo(0);
        await Assert.That(Count(f5, "/iterations")).IsEqualTo(0);

        // The next poll brings fresh threads and work items, and keeps the description.
        await Assert.That(Count(poll, "/pullRequests/4821/threads")).IsEqualTo(1);
        await Assert.That(Count(poll, "/pullRequests/4821/workitems")).IsEqualTo(1);
        await Assert.That(Count(poll, "_apis/git/pullrequests/4821?")).IsEqualTo(0);
        // Of my other pull requests the poll reads only what moves: not !4809 and !4802 (6), and of !4817 the statuses its
        // merge queue posts (2 less).
        await Assert.That(f5.Count - poll.Count).IsEqualTo(9);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_reads_new_threads_in_the_pane_if_the_list_threads_read_failed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        var before = detail.Selected!.Threads;

        const string threadsPath = "/pullRequests/4821/threads?";
        var reads = 0;
        fixtures.Capture.Status = (_, uri) =>
            uri.Contains(threadsPath, StringComparison.Ordinal) && Interlocked.Increment(ref reads) == 1
                ? System.Net.HttpStatusCode.InternalServerError : null;

        await Assert.That(await PaneF5.RunAsync(test.Sync, panel.Refresh, detail, () => detail.AllLoaded)).IsTrue();
        await Assert.That(reads).IsEqualTo(2);
        await Assert.That(panel.Lists.CreatedSource.LastError).IsNotNull();
        await Assert.That(detail.Comments.Threads.Error).IsNull();
        await Assert.That(detail.Selected.Threads).IsNotSameReferenceAs(before);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_on_an_open_diff_reads_the_files_once_and_not_the_file_and_on_an_open_commit_its_commits_not_the_commit()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        static bool IsFile(string r) => r.Contains("/items", StringComparison.Ordinal) || r.Contains("/blobs/", StringComparison.Ordinal);

        // The Files tab with a diff open: its iterations and changes (2), the threads tracked to its iteration (1); the
        // file's two sides are fixed by the commits they name, so not read again.
        var (diff, _, _, diffPanel) = await PullRequestF5Async(fixtures, test, async detail =>
        {
            await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
            await detail.AllLoaded;
        });
        await Assert.That(Count(diff, "/pullRequests/4821/iterations?")).IsEqualTo(1);
        await Assert.That(Count(diff, "/pullRequests/4821/iterations/3/changes")).IsEqualTo(1);
        await Assert.That(Count(diff, "/pullRequests/4821/threads?$iteration=3")).IsEqualTo(1);
        await Assert.That(diff.Count(IsFile)).IsEqualTo(0);
        diffPanel.Dispose();

        // A commit open with a file: the Commits tab's commits (1); not the commit's changes nor the file.
        using var other = new DefaultFixtures();
        using var otherTest = other.Services();
        var (commit, _, _, commitPanel) = await PullRequestF5Async(other, otherTest, async detail =>
        {
            detail.ShowTab(PullRequestTab.Commits);
            await detail.AllLoaded;
            await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
            await detail.AllLoaded;
            await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
            await detail.AllLoaded;
        });
        await Assert.That(Count(commit, "/pullRequests/4821/commits?")).IsEqualTo(1);
        await Assert.That(Count(commit, "/commits/86f7e437")).IsEqualTo(0);
        await Assert.That(commit.Count(IsFile)).IsEqualTo(0);
        commitPanel.Dispose();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_tries_a_failed_read_again_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (f5, _, detail, failedPanel) = await PullRequestF5Async(
            fixtures,
            test,
            async detail =>
            {
                await Assert.That(detail.WorkItems.Error).IsNotNull();
                detail.ShowTab(PullRequestTab.Commits);
                await detail.AllLoaded;
                await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
                await detail.AllLoaded;
                await Assert.That(detail.CommitDiff.Error).IsNotNull();
            },
            uri => uri.Contains("/4821/workitems", StringComparison.Ordinal) || uri.Contains("/commits/86f7e437", StringComparison.Ordinal));

        using var disposed = failedPanel;

        // The linked work items and the commit's changes, each once; then shown, the error lines gone.
        await Assert.That(Count(f5, "/pullRequests/4821/workitems")).IsEqualTo(1);
        await Assert.That(Count(f5, "/commits/86f7e437")).IsEqualTo(1);
        await Assert.That(detail.WorkItems.Error).IsNull();
        await Assert.That(detail.CommitDiff.Error).IsNull();
        await Assert.That(detail.CommitDiff.Loaded).IsNotNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    [Arguments(false)]
    [Arguments(true)]
    public async Task F5_on_a_work_item_reads_its_pane_once_also_when_the_list_brings_a_new_revision(bool newRevision)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItems.WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);
        var source = board.Lists!.Source;
        async Task PageRefresh()
        {
            var parked = await source.ParkedAsync(0);
            var again = source.ParkedAsync(parked.Number);
            board.Refresh();
            await again;
        }

        if (newRevision)
        {
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
                ? body.Replace("\"id\": 4131,\n      \"rev\": 9,", "\"id\": 4131,\n      \"rev\": 10,", StringComparison.Ordinal)
                    .Replace("\"id\": 4131,\r\n      \"rev\": 9,", "\"id\": 4131,\r\n      \"rev\": 10,", StringComparison.Ordinal)
                : body;
        }

        var f5 = await F5Async(fixtures, test, board.Refresh, board.Detail, board.Detail.WhenIdleAsync);
        static bool IsPane(string r) => r.Contains("api-version=7.2-preview", StringComparison.Ordinal);
        static bool IsPullRequest(string r) => r.Contains("/_apis/git/pullrequests/478", StringComparison.Ordinal);

        // The list (the sprints, the team's area, the query and its batches), then the pane: the texts and relations and the
        // comments (2), and the Environments section's 3 pull requests; their checks are kept (they do not change). Once,
        // also when the list's answer brings a new revision after F5 read the pane.
        await Assert.That(f5.Count(IsPane)).IsEqualTo(2);
        await Assert.That(f5.Count(IsPullRequest)).IsEqualTo(3);
        await Assert.That(Count(f5, "/diffs/commits")).IsEqualTo(0);
        await Assert.That(board.Detail.Selected!.PaneData!.Rev).IsEqualTo(newRevision ? 10 : 9);

        // A poll with the same revision: the list only, as before.
        var before = fixtures.Requests.Count;
        await PageRefresh();
        await board.Detail.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(r => IsPane(r) || IsPullRequest(r))).IsEqualTo(0);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_on_the_backlog_view_reads_its_list_then_the_selected_storys_pane_once()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await DevOpsDeck.App.Tests.Features.Sprints.BacklogViewTests.OpenBacklogAsync(test);
        _ = page.StartAction("select-work-item:4160");
        await page.WhenLoadedAsync();

        var f5 = await F5Async(fixtures, test, page.Refresh, page.SubjectContent!, page.Backlog.Detail.WhenIdleAsync);
        static bool IsPane(string r) => r.Contains("api-version=7.2-preview", StringComparison.Ordinal);

        // The Backlog view's list (9, as a refresh), then the selected story's pane once: its texts and relations and its
        // comments (2), and its child items (1 batch); the Sprints view's list is not read (it is not shown).
        await Assert.That(f5.Count(IsPane)).IsEqualTo(2);
        await Assert.That(f5.Where(r => !IsPane(r)).Take(9).Select(r => r.Split('?')[0].Split('/')[^1])).IsEquivalentTo(
            ["iterations", "teamsettings", "backlogconfiguration", "teamfieldvalues", "wiql", "workitemsbatch", "wiql", "workitemsbatch", "workitemsbatch"],
            CollectionOrdering.Matching);
        await Assert.That(f5.Where(r => !IsPane(r)).Skip(9).Select(r => r.Split('?')[0])).IsEquivalentTo(["POST _apis/wit/workitemsbatch"], CollectionOrdering.Matching);
        await Assert.That(Count(f5, "$top=501") + Count(f5, "%24top=501")).IsEqualTo(0);
        await Assert.That(page.SubjectContent).IsSameReferenceAs(page.Backlog.Detail);
    }

    // F5 with !4821 selected on the page and a pull request beside, as the window does it: the page's lists and the tab's
    // read, then both panes once those are in.
    private static async Task<List<string>> PageAndTabF5Async(DefaultFixtures fixtures, TestServices test, PullRequestPanel panel, PullRequestItemTab tab)
    {
        var before = fixtures.Requests.Count;
        var since = SelectionLoad.Mark();
        var lists = test.Sync.RefreshedAsync(panel.Refresh);
        tab.Reload();
        await Task.WhenAll(lists, tab.Loaded);
        await Assert.That(panel.Detail.RefreshInPane(since)).IsTrue();
        await Assert.That(tab.Detail.RefreshInPane(since)).IsTrue();
        await panel.Detail.AllLoaded;
        await tab.WhenIdleAsync();
        return [.. fixtures.Requests.Skip(before)];
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    [Arguments(4760, false)]
    [Arguments(4833, true)]
    public async Task A_pull_request_beside_reuses_fresh_list_threads_and_refreshes_when_needed(int id, bool listed)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false, IsPageVisible = true };
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        using var tab = new PullRequestItemTab(id, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int Of(List<string> requests, string part) => Count(requests, $"/pullRequests/{key}/{part}");
        int ById(List<string> requests) => Count(requests, $"_apis/git/pullrequests/{key}?");
        int Evaluations(List<string> requests) => Count(requests, $"CodeReviewId%2F5a3c1e00-0000-4000-8000-000000000101%2F{key}");

        // !4760 gets its threads by id. !4833 gets them from the freshly read list. Both panes read their work item links.
        var f5 = await PageAndTabF5Async(fixtures, test, panel, tab);
        await Assert.That(ById(f5)).IsEqualTo(listed ? 0 : 1);
        await Assert.That(Evaluations(f5)).IsEqualTo(1);
        await Assert.That(Of(f5, "statuses")).IsEqualTo(1);
        await Assert.That(Of(f5, "threads")).IsEqualTo(1);
        await Assert.That(Of(f5, "workitems")).IsEqualTo(1);

        // A fresh list response also serves the tab when it refreshes afterwards.
        var before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(panel.Refresh);
        tab.Refresh();
        await panel.Detail.AllLoaded;
        await tab.WhenIdleAsync();
        var polled = fixtures.Requests.Skip(before).ToList();
        await Assert.That(ById(polled)).IsEqualTo(listed ? 0 : 1);
        await Assert.That(Of(polled, "threads")).IsEqualTo(1);
        await Assert.That(Of(polled, "workitems")).IsEqualTo(1);

        // Refreshing just the tab while the list still has the same response needs a new threads read.
        before = fixtures.Requests.Count;
        tab.Refresh();
        await tab.WhenIdleAsync();
        await Assert.That(Of([.. fixtures.Requests.Skip(before)], "threads")).IsEqualTo(1);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task After_F5_and_a_move_a_poll_reads_the_new_pull_request_as_a_poll_always_did()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        // F5, and j to !4833 before its lists are in; the next poll reads fresh threads and links for that selection.
        await PaneF5.RunAsync(test.Sync, panel.Refresh, detail, () => detail.AllLoaded, () => detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4833)));
        await detail.AllLoaded;
        await Assert.That(detail.Selected!.Id).IsEqualTo(4833);
        var before = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        var polled = fixtures.Requests.Skip(before).ToList();
        await Assert.That(Count(polled, "/pullRequests/4833/threads")).IsEqualTo(1);
        await Assert.That(Count(polled, "/pullRequests/4833/workitems")).IsEqualTo(1);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task After_F5_and_a_move_a_new_revision_of_the_new_work_item_reads_its_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItems.WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);
        await PaneF5.RunAsync(test.Sync, board.Refresh, board.Detail, board.Detail.WhenIdleAsync, () => board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4133)));
        await board.Detail.WhenIdleAsync();
        await Assert.That(board.Detail.Selected!.Id).IsEqualTo(4133);

        // The list brings 4133's revision 3: its texts and comments are read again, for that revision.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            ? body.Replace("\"id\": 4133,\n      \"rev\": 2,", "\"id\": 4133,\n      \"rev\": 3,", StringComparison.Ordinal)
                .Replace("\"id\": 4133,\r\n      \"rev\": 2,", "\"id\": 4133,\r\n      \"rev\": 3,", StringComparison.Ordinal)
            : body;
        var before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(board.Refresh);
        await board.Detail.WhenIdleAsync();
        var polled = fixtures.Requests.Skip(before).ToList();
        await Assert.That(polled.Count(r => r.Contains("api-version=7.2-preview", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(board.Detail.Selected!.PaneData!.Rev).IsEqualTo(3);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task After_F5_on_a_work_item_beside_a_new_revision_its_next_read_brings_reads_its_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var since = SelectionLoad.Mark();
        tab.Reload();
        await tab.Loaded;
        await Assert.That(((IPaneRefresh)tab.Content).RefreshInPane(since)).IsTrue();
        await tab.WhenIdleAsync();

        // Right after, the tab's next read brings revision 3: its texts and comments are read for it.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            ? body.Replace("\"id\": 4150,\n      \"rev\": 2,", "\"id\": 4150,\n      \"rev\": 3,", StringComparison.Ordinal)
                .Replace("\"id\": 4150,\r\n      \"rev\": 2,", "\"id\": 4150,\r\n      \"rev\": 3,", StringComparison.Ordinal)
            : body;
        var before = fixtures.Requests.Count;
        tab.Refresh();
        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("api-version=7.2-preview", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(tab.Detail.Selected!.PaneData!.Rev).IsEqualTo(3);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_starts_a_files_read_still_running_from_before_it_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;

        // A poll reads the files again, and that read is slow: its iterations answer only once let go.
        var slow = new TaskCompletionSource();
        var held = 0;
        fixtures.Capture.Hold = uri => uri.Contains("/pullRequests/4821/iterations?", StringComparison.Ordinal) && Interlocked.Increment(ref held) == 1
            ? slow.Task
            : Task.CompletedTask;
        panel.Refresh();
        await Wait.UntilAsync(() => Volatile.Read(ref held) > 0);

        await Assert.That(detail.Files.IsLoading).IsTrue();
        var before = fixtures.Capture.Sent.Count;
        var f5 = PaneF5.RunAsync(test.Sync, panel.Refresh, detail, () => Task.CompletedTask);
        await f5;
        slow.SetResult();
        await detail.AllLoaded;

        // F5 read the files again: its answer, not the slow one from before it, is what shows.
        await Assert.That(fixtures.Capture.Sent.Skip(before).Count(r => r.Uri.Contains("/pullRequests/4821/iterations?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(detail.Files.Error).IsNull();
        await Assert.That(detail.Selected!.Files).IsNotNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_details_read_that_failed_in_F5_is_read_again_by_the_next_refresh()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        panel.IsOtherExpanded = true;
        detail.Selection.SelectRow(panel.Other.Single(r => r.Id == 4824));
        await detail.AllLoaded;
        static bool Details(string uri) => uri.Contains("CodeReviewId%2F5a3c1e00-0000-4000-8000-000000000101%2F4824", StringComparison.Ordinal);

        // F5 reads an Other row's details again; that read fails.
        fixtures.Capture.Status = (_, uri) => Details(uri) ? System.Net.HttpStatusCode.InternalServerError : null;
        async Task Settled()
        {
            try
            {
                await detail.AllLoaded;
            }
            catch (DevOpsDeck.AzureDevOps.AdoApiException)
            {
                // The details read that failed: its error line shows.
            }
        }

        await Assert.That(await PaneF5.RunAsync(test.Sync, panel.Refresh, detail, Settled)).IsTrue();
        await Assert.That(detail.DetailsError).IsNotNull();
        fixtures.Capture.Status = null;

        // The next refresh reads them again, as it does for an Other row, and they show.
        var before = fixtures.Requests.Count;
        await panel.RefreshAndWaitAsync();
        await Assert.That(fixtures.Requests.Skip(before).Count(Details)).IsEqualTo(1);
        await Assert.That(detail.DetailsError).IsNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_on_a_version_still_being_tagged_reads_its_contents_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-version:v2.9.0")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Detail.Contents).IsNotNull();

        // Main since v2.8.0, a range that moves: the page's refresh reads it with the new tags, and F5's pane not again.
        var before = fixtures.Requests.Count;
        var refreshed = await PaneF5.RunAsync(test.Sync, page.Refresh, page.Board.Detail, page.WhenLoadedAsync);
        var f5 = fixtures.Requests.Skip(before).ToList();
        await Assert.That(refreshed).IsFalse();
        await Assert.That(Count(f5, "/commitsbatch")).IsEqualTo(1);
        await Assert.That(Count(f5, "/artifacturiquery")).IsEqualTo(1);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_reads_a_work_items_pull_requests_again_though_an_environments_read_was_running()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItems.WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);

        // Selecting 4131: its Environments read waits on its first pull request.
        var first = new TaskCompletionSource();
        var texts = new TaskCompletionSource();
        var prs = 0;
        var details = 0;
        fixtures.Capture.Hold = uri =>
            uri.Contains("_apis/git/pullrequests/4785", StringComparison.Ordinal) && Interlocked.Increment(ref prs) == 1 ? first.Task
            : uri.Contains("workitemsbatch?api-version=7.2-preview", StringComparison.Ordinal) && Interlocked.Increment(ref details) == 2 ? texts.Task
            : Task.CompletedTask;
        board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4131));
        await Wait.UntilAsync(() => Volatile.Read(ref prs) > 0);

        // F5: the texts read again (held); the Environments read from before is let go and ends meanwhile, then the texts
        // come in.
        var running = board.Detail.Environments.Load.Loaded;
        var before = fixtures.Capture.Sent.Count;
        var since = SelectionLoad.Mark();
        await test.Sync.RefreshedAsync(board.Refresh);
        await Assert.That(board.Detail.RefreshInPane(since)).IsTrue();
        first.SetResult();
        await running;
        texts.SetResult();
        await board.Detail.WhenIdleAsync();

        // Its pull requests are read again after F5, not taken from the read F5 replaced.
        await Assert.That(fixtures.Capture.Sent.Skip(before).Count(r => r.Uri.Contains("_apis/git/pullrequests/4785", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(board.Detail.Environments.Answer).IsNotNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_on_a_work_item_beside_reads_it_and_its_parent_then_its_pane_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4150, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var before = fixtures.Requests.Count;

        // As the window does it: the tab's read, then its pane's.
        var since = SelectionLoad.Mark();
        tab.Reload();
        await tab.Loaded;
        await Assert.That(((IPaneRefresh)tab.Content).RefreshInPane(since)).IsTrue();
        await tab.WhenIdleAsync();

        // The item and its parent (2 batches), then the pane's texts and relations and its comments (2).
        var f5 = fixtures.Requests.Skip(before).ToList();
        await Assert.That(f5.Count).IsEqualTo(4);
        await Assert.That(f5.Count(r => r.Contains("api-version=7.2-preview", StringComparison.Ordinal))).IsEqualTo(2);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task F5_on_a_version_reads_its_contents_again_with_the_page()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var f5 = await F5Async(fixtures, test, page.Refresh, page.Board.Detail, page.WhenLoadedAsync);

        // The page's refresh (16, The_releases_page_takes_50_requests_then_16_…), then v2.8.0's contents though they are
        // kept: its range (1), the artifact query (1), the work items and their stories (2); the older lines' patches in
        // its window are between tags and stay kept.
        await Assert.That(f5.Count).IsEqualTo(16 + 4);
        await Assert.That(Count(f5, "/commitsbatch")).IsEqualTo(1);
        await Assert.That(Count(f5, "/artifacturiquery")).IsEqualTo(1);
        await Assert.That(page.Board.Detail.ContentsLoad.Error).IsNull();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_work_items_environments_take_its_pull_requests_and_checks_once_and_the_lists_while_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItems.WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        static bool IsPullRequest(string r) => r.Contains("/_apis/git/pullrequests/478", StringComparison.Ordinal);
        static bool IsCheck(string r) => r.Contains("/diffs/commits", StringComparison.Ordinal);
        static bool IsDeployments(string r) => r.Contains("/_apis/build/", StringComparison.Ordinal) || r.Contains("/_apis/pipelines/approvals", StringComparison.Ordinal);
        static bool IsTags(string r) => r.Contains("/repositories/orders-api/", StringComparison.Ordinal) && !IsCheck(r)
            || r.Contains("/_apis/git/repositories?", StringComparison.Ordinal) || r.Contains("/teamsettings/iterations", StringComparison.Ordinal);
        int Count(int from, Func<string, bool> kind) => fixtures.Requests.Skip(from).Count(kind);

        // The first row (4101) links no pull request or commit: nothing more than its pane's own reads.
        var start = fixtures.Requests.Count;
        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);
        var first = fixtures.Requests.Count;

        // 4133 has no links (the lists are let go), then 4131 again.
        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, 4133);
        var between = fixtures.Requests.Count;
        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, 4131);

        // First selection: its texts and comments (2), the deploy targets (31, The_deploy_targets_take_31_requests_then_14),
        // the version tags (5: Version_tags_take_6_requests_then_2, whose iterations the Sprints page's list has read), its 3 pull requests in the
        // versioned repository (not !77 of another project; commit links are never read or checked) and 4 checks: !4785
        // against Test and Prod's commit (also v2.7.1 of run 9115, queued at Demo and Test's earlier deployment), against
        // v2.7.1's tag, the first patch of its line from its merge on, against the hotfix v2.7.2 queued at Demo, and against
        // run 9123 (main, an earlier deployment to Test "since when" walks back to: it does not hold it). Demo's v2.7.0 was
        // queued before !4785 was merged: no request. (Before the team's rule: 5, the commit link against both commits, one
        // of them failing, and !4785 against Demo's.)
        await Assert.That(Count(start, IsPullRequest)).IsEqualTo(3);
        await Assert.That(Count(start, IsCheck) - Count(first, IsCheck)).IsEqualTo(4);
        await Assert.That(fixtures.Requests.Skip(start).Take(first - start).Count(IsDeployments)).IsEqualTo(31);
        await Assert.That(fixtures.Requests.Skip(start).Take(first - start).Count(IsTags)).IsEqualTo(5);
        await Assert.That(first - start).IsEqualTo(2 + 31 + 5 + 3 + 4);

        // Again, after the lists were let go: no pull request and no check (the answers are kept with the item), and the
        // two lists' refreshes as they start again: the runs lists (6), without the pending approvals, the run waiting and
        // the 6 unfinished runs' timelines the list let go read under 15 s ago (ApprovalRounds), and the tags (1). 4133
        // itself: its texts and comments.
        await Assert.That(between - first).IsEqualTo(2);
        await Assert.That(Count(between, IsPullRequest)).IsEqualTo(0);
        await Assert.That(Count(between, IsCheck)).IsEqualTo(0);
        await Assert.That(Count(between, IsDeployments)).IsEqualTo(14 - 8);
        await Assert.That(Count(between, IsTags)).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Count - between).IsEqualTo(6 + 1);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    [Arguments(4132, 2, 3)]
    [Arguments(4139, 2, 3)]
    [Arguments(4134, 1, 0)]
    [Arguments(4130, 1, 1)]
    [Arguments(4136, 1, 3)]
    [Arguments(4137, 5, 0)]
    public async Task Each_environment_case_reads_its_pull_requests_and_only_the_checks_it_needs(int item, int pullRequests, int checks)
    {
        // 4137 (pull requests across repositories): the Pull requests section reads all five, the two older repositories'
        // too, and the Environments section none of its own; !4870 was merged after every run read was queued and after
        // the last tag: no check.
        // 4132 (hotfix and port): !4771 against Test and Prod's commit, v2.7.1's tag and the hotfix v2.7.2 queued at Demo;
        // the port merged after every run read was queued (before the team's rule: 5). 4139 (open follow-up): !4773 the
        // same three (before: 3). 4134 (feature branch): none (before: 3). 4130 (not tagged yet): only v2.7.2 (waiting at
        // Prod, queued at Demo) was queued after !4776's merge; no tag of its kind is dated after it (before: 2). 4136
        // (waiting): v2.8.0 waiting on Test and queued at Prod, v2.7.2 queued at Demo, and the v2.8.0 tag (before: 3).
        // Since #75's deployments, 4132 and 4139 take one more: Demo's queued v2.7.2.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await WorkItems.WorkItemEnvironmentsPaneTests.ShownBoardAsync(fixtures, test);
        var start = fixtures.Requests.Count;

        await WorkItems.WorkItemEnvironmentsPaneTests.SelectAsync(board, item);

        var read = fixtures.Requests.Skip(start).ToList();
        await Assert.That(read.Count(r => r.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal))).IsEqualTo(pullRequests);
        await Assert.That(read.Count(r => r.Contains("/diffs/commits", StringComparison.Ordinal))).IsEqualTo(checks);
        await Assert.That(board.Detail.Environments.Answer!.Requests).IsEqualTo(checks);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_merge_queue_page_reads_17_and_its_choice_and_filter_read_nothing_with_the_users_pick_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await MergeQueue.MergeQueuePageTests.OpenAsync(test);
        var queueRead = fixtures.Requests.Count(IsQueueRead);

        // The read (as the guide states it): the active list, 8 statuses and 8 threads; and the selected row's pane (!4842)
        // its statuses and threads. The scope line's counts come from the list's answer.
        await Assert.That(queueRead).IsEqualTo(17 + 2);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/pullRequests/4842/", StringComparison.Ordinal) && IsQueueRead(r))).IsEqualTo(2 + 2);
        await Assert.That(page.Panel.ScopeText).IsNotNull();

        // The user picks !4851 and its pane loads; then a filter typed letter by letter, and a queue chosen, hide it: no
        // request at all (the selection is empty while it is hidden, nothing else is chosen), and the pick comes back
        // once it shows, with what its pane had loaded.
        await Assert.That(page.StartAction("select-pull-request:4851")).IsTrue();
        await page.WhenLoadedAsync();
        var start = fixtures.Requests.Count;
        foreach (var typed in new[] { "l", "le", "led", "ledg", "ledge", "ledger" })
        {
            page.FilterText = typed;
            await page.WhenLoadedAsync();
        }

        await Assert.That(page.Panel.Detail.Selected).IsNull();
        await Assert.That(page.Panel.HiddenPickText).StartsWith("!4851 is not in the list");
        await Assert.That(page.StartAction("queue:orders-api → main")).IsTrue();
        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Detail.Selected).IsNull();
        await Assert.That(page.StartAction("queue:all")).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4851);
        await Assert.That(page.Panel.HiddenPickText).IsNull();
        await Assert.That(fixtures.Requests.Skip(start).ToList()).IsEmpty();
    }

    // The merge queue's own read: the active list, statuses and threads of the queued pull requests.
    private static bool IsQueueRead(string request) =>
        request.Contains("searchCriteria.status=active", StringComparison.OrdinalIgnoreCase)
        || request.Contains("/statuses", StringComparison.Ordinal)
        || request.Contains("/threads", StringComparison.Ordinal);

}
