using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// What a side tab's poll may show (docs/agents/shell-and-panes.md, "Keeping up"): never a list's row that is older than
/// what is shown, a listed pull request's new comments, a finished run's stages until they are read again, and no answer
/// that failed as if it were one.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SideTabsFreshnessTests
{
    private static readonly TimeSpan _beat = TimeSpan.FromMinutes(1);

    [Test]
    public async Task A_failed_timeline_is_asked_for_again_and_a_finished_runs_one_is_kept_until_it_is_rerun_or_f5()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var finish = "2026-12-14T09:20:00Z";
        var fail = true;
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) && uri.Contains("minTime", StringComparison.Ordinal)
            ? Finished(body, 9132, finish)
            : body;
        fixtures.Capture.Status = (_, uri) => fail && uri.Contains("/9132/timeline", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;

        // Without deploy targets, which read the same timelines on their own.
        var from = fixtures.Connection;
        var connection = new ActiveConnection(from.Http, from.Project, from.ProjectId, from.Team, from.TeamId, from.UserId);
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.Detail.Selected!.Snapshot!.Details).IsEqualTo(ApprovalReadState.Failed);
        int Reads() => fixtures.Capture.Sent.Count(r => r.Uri.Contains("/9132/timeline", StringComparison.Ordinal));
        await Assert.That(Reads()).IsEqualTo(1);

        // The failure is not kept: the next poll asks again.
        fail = false;
        await BeatAsync(test, tab);
        await Assert.That(tab.Detail.Selected.Snapshot!.Details).IsEqualTo(ApprovalReadState.Read);
        await Assert.That(Reads()).IsEqualTo(2);

        // The answer is.
        await BeatAsync(test, tab);
        await Assert.That(Reads()).IsEqualTo(2);

        // Rerun and finished again, under the same id: read again. So does F5.
        finish = "2026-12-14T09:31:00Z";
        await BeatAsync(test, tab);
        await Assert.That(Reads()).IsEqualTo(3);
        tab.Reload();
        await tab.WhenIdleAsync();
        await Assert.That(Reads()).IsEqualTo(4);
    }

    [Test]
    [Arguments("pullrequest", false)]
    [Arguments("pullrequest", true)]
    [Arguments("workitem", false)]
    [Arguments("workitem", true)]
    [Arguments("pipelinerun", false)]
    [Arguments("pipelinerun", true)]
    [Arguments("approval", false)]
    [Arguments("approval", true)]
    public async Task An_open_item_is_read_every_minute_beside_a_list_that_is_read_less_often(string kind, bool rowIsOld)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var sync = test.Services.Sync;
        var from = fixtures.Connection;
        var connection = new ActiveConnection(from.Http, from.Project, from.ProjectId, from.Team, from.TeamId, from.UserId) { Follow = ProjectFollow.WhatNeedsMe };
        switch (kind)
        {
            case "pullrequest":
                await CheckAsync(PullRequestLists.Acquire(connection, sync), new PullRequestItemTab(4821, connection, test.Services), "/_apis/git/pullrequests/4821?");
                break;
            case "workitem":
                await CheckAsync(WorkItemLists.Acquire(connection, sync), new WorkItemItemTab(4102, connection, test.Services), "/_apis/wit/workitemsbatch");
                break;
            case "pipelinerun":
                await CheckAsync(PipelineRunLists.Acquire(connection, sync, test.Services.Settings), new PipelineRunItemTab(9120, connection, test.Services), "buildIds=9120");
                break;
            default:
                await CheckAsync(ApprovalLists.Acquire(connection, sync), new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), connection, test.Services), "/_apis/pipelines/approvals/");
                break;
        }

        async Task CheckAsync<TLists, TData>(ConnectionShared<TLists>.Lease lists, ItemTab<TData> opened, string byId)
            where TLists : class, ISharedSources
        {
            using var lease = lists;
            using var tab = opened;
            lease.IsBeside = true;
            lease.IsPageVisible = true;
            await sync.WhenSettledAsync();

            // Opened with the row when it was just read, and by id from then on: the list is read every second minute.
            int Reads() => fixtures.Capture.Sent.Count(r => r.Uri.Contains(byId, StringComparison.OrdinalIgnoreCase));
            var opening = Reads();
            if (rowIsOld)
            {
                test.Time.Advance(TimeSpan.FromSeconds(90));
                await sync.WhenSettledAsync();
                await Assert.That(Reads()).IsEqualTo(opening);
            }

            await ShowAsync(tab);
            if (rowIsOld)
            {
                await Assert.That(Reads()).IsGreaterThan(opening);
                return;
            }

            for (var minute = 1; minute <= 3; minute++)
            {
                var before = Reads();
                await BeatAsync(test, tab);
                await Assert.That(Reads()).IsGreaterThan(before).Because($"minute {minute}");
            }
        }
    }

    [Test]
    public async Task A_reply_that_comes_with_a_shown_lists_row_shows_on_the_comments_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync);
        lease.IsPageVisible = true;
        await lease.Value.WhenLoadedAsync();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.StartAction("tab:comments")).IsTrue();
        await tab.WhenIdleAsync();
        const string Before = "The budget is shared by every export job, so one stuck tenant can use it up for everyone.";
        const string After = "A new answer that came a minute later.";
        await Assert.That(Shown(tab, Before)).IsTrue();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullRequests/4821/threads", StringComparison.Ordinal)
            ? body.Replace(Before, After, StringComparison.Ordinal)
            : body;

        var parked = await Wait.ForAsync(tab.BeatParkedAsync());
        test.Time.Advance(TimeSpan.FromSeconds(30));
        await lease.Value.CreatedSource.RefreshNowAsync();
        var requests = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromSeconds(30));
        await Wait.ForAsync(tab.BeatParkedAsync(parked));
        await tab.WhenIdleAsync();

        await Assert.That(Shown(tab, After)).IsTrue();
        await Assert.That(fixtures.Requests.Skip(requests).Any(r => r.Contains("/pullrequests/4821?", StringComparison.Ordinal))).IsFalse();

        static bool Shown(PullRequestItemTab tab, string text) =>
            tab.Detail.Selected!.Threads!.SelectMany(t => t.Comments).Any(c => c.Content.Contains(text, StringComparison.Ordinal));
    }

    [Test]
    public async Task A_poll_never_puts_a_lists_older_row_over_what_was_read_by_id_after_a_write()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync);
        lease.IsPageVisible = true;
        await lease.Value.WhenLoadedAsync();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var old = tab.Title;

        // The write changed it, the tab read it by id, and the list fails from now on.
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/pullrequests/4821?", StringComparison.Ordinal)
            ? body.Replace($"\"title\": \"{old}\"", "\"title\": \"Changed by the write\"", StringComparison.Ordinal)
            : body;
        fixtures.Capture.Status = (_, uri) => uri.Contains("searchCriteria", StringComparison.Ordinal) ? System.Net.HttpStatusCode.InternalServerError : null;
        test.Time.Advance(TimeSpan.FromSeconds(10));
        tab.ReloadItem();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Title).IsEqualTo("Changed by the write");

        for (var i = 0; i < 4; i++)
        {
            await BeatAsync(test, tab);
            await Assert.That(tab.Title).IsEqualTo("Changed by the write");
        }

        // Nor when it is shown again.
        tab.OnHidden();
        test.Time.Advance(ItemTabs.StaleAfter);
        await ShowAsync(tab);
        await Assert.That(tab.Title).IsEqualTo("Changed by the write");
    }

    [Test]
    public async Task A_work_item_takes_the_shown_lists_row_and_not_my_works_older_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var mine = WorkItemLists.Acquire(fixtures.Connection, test.Services.Sync);
        await mine.Value.Source.RefreshNowAsync();
        var old = mine.Value.Value!.Items.Single(i => i.Id == 4112).Title;
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            ? body.Replace(old, "Renamed since", StringComparison.Ordinal)
            : body;
        test.Time.Advance(TimeSpan.FromSeconds(30));
        using var team = TeamWorkItemLists.Acquire(fixtures.Connection, test.Services.Sync);
        team.IsPageVisible = true;
        await team.Value.Source.RefreshNowAsync();

        using var tab = new WorkItemItemTab(4112, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.Title).IsEqualTo("Renamed since");
        await BeatAsync(test, tab);
        await Assert.That(tab.Title).IsEqualTo("Renamed since");
    }

    [Test]
    public async Task A_run_that_finishes_keeps_its_stages_and_its_cursor_until_they_are_read_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9120, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.Detail.Links.Move(1)).IsTrue();
        await Assert.That(tab.Detail.Links.Move(1)).IsTrue();
        var stages = tab.Detail.Selected!.Stages.Count;
        var blank = false;
        tab.Detail.Selected.PropertyChanged += (_, _) => blank |= tab.Detail.Selected.Stages.Count == 0;
        var place = tab.Detail.Jobs.Items.ToList().IndexOf(tab.Detail.Jobs.Current!);
        var timelines = fixtures.Requests.Count(r => r.Contains("/9120/timeline", StringComparison.Ordinal));
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("buildIds=9120", StringComparison.Ordinal) ? Finished(body, 9120, "2026-12-14T09:30:30Z") : body;

        await BeatAsync(test, tab);

        await Assert.That(tab.Detail.Selected.Snapshot!.State).IsEqualTo(RunState.Completed);
        await Assert.That(blank).IsFalse();
        await Assert.That(tab.Detail.Selected.Stages.Count).IsEqualTo(stages);
        await Assert.That(tab.Detail.Jobs.Items.ToList().IndexOf(tab.Detail.Jobs.Current!)).IsEqualTo(place);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/9120/timeline", StringComparison.Ordinal))).IsEqualTo(timelines + 1);
    }

    [Test]
    public async Task A_poll_whose_answer_comes_at_once_and_ends_it_is_not_waited_for_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9120, fixtures.Connection, test.Services);
        var body = string.Empty;
        fixtures.Capture.MapBody = (uri, read) => uri.Contains("buildIds=9120", StringComparison.Ordinal) ? body = read : read;
        await ShowAsync(tab);
        await Assert.That(tab.IsKeepingUp).IsTrue();
        fixtures.Capture.AtOnce = uri => uri.Contains("buildIds=9120", StringComparison.Ordinal) ? Finished(body, 9120, "2026-12-14T09:30:30Z") : null;

        await BeatAsync(test, tab);

        await Assert.That(tab.Detail.Selected!.Snapshot!.State).IsEqualTo(RunState.Completed);
        await Assert.That(tab.IsKeepingUp).IsFalse();
    }

    [Test]
    public async Task Stages_that_waited_side_by_side_waited_once_and_work_beside_a_wait_is_said()
    {
        var queued = new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);
        var asked = queued.AddMinutes(5);
        var answered = asked.AddHours(17);
        StageSnapshot Waited(string name) => new(name, name, 1, StageState.Completed, StageResult.Succeeded, []) { ApprovalAskedAt = asked, ApprovalAnsweredAt = answered };
        var run = new PipelineRunSnapshot(
            1, 2, "web Deploy", "1", RunState.Completed, RunResult.Succeeded, "refs/heads/main", null, null, null, "Alex Example", "manual",
            queued, queued, answered.AddMinutes(4), null, [Waited("Demo"), Waited("Prod")]);
        var row = new PipelineRunRowViewModel(1);

        row.Update(run, answered.AddHours(1));
        await Assert.That(row.TimesLine).EndsWith("took 17h 9m, 17h 0m of it waiting for approval");

        var held = Waited("Prod") with { State = StageState.Pending, Result = StageResult.None, AwaitingApproval = true, ApprovalAnsweredAt = null };
        var works = new StageSnapshot("Test", "test", 2, StageState.Running, StageResult.None, []);
        row.Update(run with { State = RunState.Running, Result = RunResult.None, FinishedAt = null, Stages = [held, works] }, asked.AddHours(1));
        await Assert.That(row.TimesLine).EndsWith("running for 1h 5m, one stage waiting for approval for 1h 0m");
    }

    [Test]
    public async Task A_run_seen_in_a_list_waits_for_retry_after()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests/4821?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.TooManyRequests : null;
        await BeatAsync(test, tab);
        await Assert.That(tab.ErrorText).IsNotNull();
        fixtures.Capture.Status = null;
        var before = fixtures.Requests.Count;

        ListSightings.For(fixtures.Connection).ReportRuns([new SeenRun(9990, 4821, 41, "Running/None", false, test.Time.GetUtcNow())], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);

        // Once the pause is over, the beat reads it.
        for (var i = 0; i < 10 && fixtures.Requests.Count == before; i++)
        {
            await BeatAsync(test, tab);
        }

        await Assert.That(fixtures.Requests.Count).IsGreaterThan(before);
        await Assert.That(tab.ErrorText).IsNull();
    }

    // The build with this id, completed at that time.
    private static string Finished(string body, int id, string finishTime)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(body)!;
        foreach (var build in root["value"]!.AsArray().Where(b => (int)b!["id"]! == id))
        {
            build!["status"] = "completed";
            build["result"] = "succeeded";
            build["finishTime"] = finishTime;
        }

        return root.ToJsonString();
    }

    private static async Task ShowAsync<T>(ItemTab<T> tab)
    {
        tab.OnShown();
        await tab.WhenIdleAsync();
    }

    private static async Task BeatAsync<T>(TestServices test, ItemTab<T> tab)
    {
        var parked = await Wait.ForAsync(tab.BeatParkedAsync());
        test.Time.Advance(_beat);
        await Wait.ForAsync(tab.BeatParkedAsync(parked));
        await tab.WhenIdleAsync();
    }
}
