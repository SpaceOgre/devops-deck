using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// The side tab that is shown keeps up (docs/agents/shell-and-panes.md, "Keeping up"): it reads on the lists' minute while
/// seen and its item can change, at once when a list shows one of its runs change, and a build check says when a newer run
/// than its own exists. Fixtures: !4840's check passed four days ago while the merge queue runs run 9960.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SideTabsKeepUpTests
{
    private static readonly TimeSpan _beat = TimeSpan.FromMinutes(1);

    [Test]
    public async Task A_shown_pull_request_is_read_once_a_minute_and_its_linked_work_items_are_not()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var before = fixtures.Requests.Count;

        await BeatAsync(test, tab);

        var read = fixtures.Requests.Skip(before).ToList();
        await Assert.That(read.Count(r => r.Contains("/_apis/git/pullrequests/4821", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(read.Any(r => r.Contains("/threads", StringComparison.Ordinal))).IsTrue();
        await Assert.That(read.Any(r => r.Contains("workitem", StringComparison.OrdinalIgnoreCase))).IsFalse();
        await Assert.That(read.Any(r => r.Contains("/iterations", StringComparison.Ordinal) || r.Contains("/commits", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_hidden_window_or_tab_reads_nothing_and_a_window_back_reads_at_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var before = fixtures.Requests.Count;

        test.Services.Sync.Visibility.IsWindowVisible = false;
        await Assert.That(tab.IsKeepingUp).IsFalse();
        test.Time.Advance(_beat * 3);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);

        test.Services.Sync.Visibility.IsWindowVisible = true;
        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count).IsGreaterThan(before);

        tab.OnHidden();
        await Assert.That(tab.IsKeepingUp).IsFalse();
    }

    [Test]
    public async Task A_pull_request_merged_while_shown_says_so_and_is_no_longer_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.IsKeepingUp).IsTrue();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/git/pullrequests/4821", StringComparison.Ordinal)
            ? body.Replace("\"status\": \"active\"", "\"status\": \"completed\"", StringComparison.Ordinal)
            : body;

        await BeatAsync(test, tab);

        await Assert.That(tab.Detail.Selected!.Snapshot!.State).IsEqualTo(PullRequestState.Completed);
        await Assert.That(tab.IsKeepingUp).IsFalse();
    }

    [Test]
    public async Task Nothing_is_read_while_a_comment_is_being_written()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.StartAction("new-comment")).IsTrue();
        await Assert.That(test.Services.Actions.IsBusy).IsTrue();
        var before = fixtures.Requests.Count;

        var parked = await Wait.ForAsync(tab.BeatParkedAsync());
        test.Time.Advance(_beat);
        await Wait.ForAsync(tab.BeatParkedAsync(parked));
        await tab.WhenIdleAsync();

        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task An_open_tag_list_and_its_typed_text_survive_a_poll()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.Detail.TagEditing.Open("back")).IsTrue();
        await tab.Detail.TagEditing.Loading;
        var before = PullRequestReads(fixtures);

        await BeatAsync(test, tab);

        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 1);
        await Assert.That(tab.Detail.TagEditing.IsPickerOpen).IsTrue();
        await Assert.That(tab.Detail.TagEditing.Query).IsEqualTo("back");
    }

    [Test]
    public async Task A_run_of_the_pull_request_that_finishes_in_a_list_is_followed_at_once_and_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var sightings = ListSightings.For(fixtures.Connection);
        var run = new SeenRun(9990, 4821, 41, "InProgress/None", false, test.Time.GetUtcNow());

        var before = PullRequestReads(fixtures);
        sightings.ReportRuns([run], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 1);

        sightings.ReportRuns([run], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 1);

        sightings.ReportRuns([run with { State = "Completed/Succeeded", Finished = true }], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 2);

        // An older list's answer changes nothing; its failed jobs rerun later, under the same id, does.
        sightings.ReportRuns([run], test.Time.GetUtcNow().AddMinutes(-1));
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 2);
        sightings.ReportRuns([run], test.Time.GetUtcNow().AddMinutes(1));
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 3);

        // Not while an action is being confirmed.
        await Assert.That(tab.StartAction("new-comment")).IsTrue();
        sightings.ReportRuns([run with { Id = 9991 }], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();
        await Assert.That(PullRequestReads(fixtures)).IsEqualTo(before + 3);
    }

    [Test]
    public async Task A_failed_poll_keeps_what_is_shown_and_says_since_when()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var title = tab.Title;
        fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/git/pullrequests/4821", StringComparison.Ordinal)
            ? System.Net.HttpStatusCode.Unauthorized
            : null;

        await BeatAsync(test, tab);
        var error = tab.ErrorText;
        await Assert.That(error).StartsWith("Could not load !4821");
        await Assert.That(error).Contains("Shown as read at ");
        await Assert.That(tab.Title).IsEqualTo(title);

        // The next failure leaves the same line.
        await BeatAsync(test, tab);
        await Assert.That(tab.ErrorText).IsEqualTo(error);
    }

    [Test]
    public async Task A_passed_check_names_the_merge_queues_newer_run_and_its_own_age()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4840, fixtures.Connection, test.Services);
        await ShowAsync(tab);

        var check = tab.Detail.Checks.Entries.Single(c => c.Row.IsBuild);
        await Assert.That(check.Row.Status).IsEqualTo(StatusKind.Succeeded);
        await Assert.That(check.Metadata).Contains("days ago");
        await Assert.That(check.NewerText).StartsWith("The merge queue is running it again now, ");
        await Assert.That(((CheckLink)check.NewerLink!.Value).Run!.Value.Id).IsEqualTo("9960");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("branchName=", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Without_a_run_tag_in_the_profile_no_newer_run_is_called_the_queues()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { MergeQueue = p.MergeQueue! with { RunTag = null } });
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4840, fixtures.Connection, test.Services);
        await ShowAsync(tab);

        await Assert.That(tab.Detail.Checks.Entries.Single(c => c.Row.IsBuild).NewerText).StartsWith("A newer run is running");
    }

    [Test]
    public async Task A_newer_run_a_list_has_seen_is_asked_for_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        static bool IsNewerRead(string r) => r.Contains("branchName=", StringComparison.Ordinal);
        var check = tab.Detail.Selected!.Checks.First(c => c is { IsBuild: true, RunId: not null, PipelineId: not null });
        fixtures.Capture.MapBody = (uri, answer) => uri.Contains("branchName=", StringComparison.Ordinal)
            ? $$$"""{"count":1,"value":[{"id":9960,"buildNumber":"1","status":"inProgress","queueTime":"2026-12-14T08:55:00Z","definition":{"id":{{{check.PipelineId}}},"name":"orders-api CI"}}]}"""
            : answer;
        var before = fixtures.Requests.Count(IsNewerRead);

        ListSightings.For(fixtures.Connection).ReportRuns([new SeenRun(9960, 4821, check.PipelineId!.Value, "Running/None", false, test.Time.GetUtcNow())], test.Time.GetUtcNow());
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.Checks.Entries.Any(c => c.NewerText is not null)).IsTrue();
        await Assert.That(fixtures.Requests.Count(IsNewerRead)).IsEqualTo(before + 1);
    }

    [Test]
    [Arguments(BuildResult.Succeeded, false, "Ran again 14:25: passed")]
    [Arguments(BuildResult.Failed, true, "Ran again 14:25: failed")]
    public async Task A_newer_run_that_finished_says_when_and_how(BuildResult result, bool queue, string text)
    {
        var finished = new DateTimeOffset(2026, 12, 14, 14, 25, 0, TimeSpan.Zero);
        var run = new NewerRun(1, 41, BuildStatus.Completed, result, finished.AddMinutes(-10), finished, queue);

        await Assert.That(NewerRuns.Text(run, finished.AddHours(1), TimeZoneInfo.Utc)).IsEqualTo(text);
    }

    [Test]
    public async Task A_running_run_that_is_not_the_queues_is_named_plainly()
    {
        var queued = new DateTimeOffset(2026, 12, 14, 14, 25, 0, TimeSpan.Zero);
        var run = new NewerRun(1, 41, BuildStatus.InProgress, BuildResult.None, queued, null, false);

        await Assert.That(NewerRuns.Text(run, queued.AddMinutes(9), TimeZoneInfo.Utc)).IsEqualTo("A newer run is running, 9 min");
    }

    [Test]
    public async Task A_run_names_the_pull_request_it_validates_and_keeps_its_words_without_access()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9113, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        await Assert.That(tab.Detail.Selected!.PullRequestLink!.Note).EndsWith(" · Active");

        using var other = new DefaultFixtures();
        using var services = other.Services();
        other.Capture.Status = (_, uri) => uri.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var refused = new PipelineRunItemTab(9113, other.Connection, services.Services);
        await ShowAsync(refused);
        await Assert.That(refused.Detail.Selected!.PullRequestLink!.Note).IsEqualTo("the pull request this run validates");
        await Assert.That(refused.ErrorText).IsNull();
    }

    [Test]
    public async Task A_finished_run_is_not_polled()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9113, fixtures.Connection, test.Services);
        await ShowAsync(tab);

        await Assert.That(tab.IsKeepingUp).IsFalse();
    }

    [Test]
    public async Task A_hidden_tab_takes_its_dot_from_a_list_with_no_request()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9120, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        tab.OnHidden();
        await Assert.That(tab.Status).IsEqualTo(StatusKind.Running);
        var before = fixtures.Requests.Count;

        var failed = tab.Detail.Selected!.Snapshot! with { State = RunState.Completed, Result = RunResult.Failed, FinishedAt = test.Time.GetUtcNow() };
        ListSightings.For(fixtures.Connection).Report([(tab.Ref, failed)], test.Time.GetUtcNow().AddMinutes(1));

        await Assert.That(tab.Status).IsEqualTo(StatusKind.Failed);

        // Its failed jobs rerun: the dot runs again.
        ListSightings.For(fixtures.Connection).Report([(tab.Ref, tab.Detail.Selected!.Snapshot!)], test.Time.GetUtcNow().AddMinutes(2));
        await Assert.That(tab.Status).IsEqualTo(StatusKind.Running);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_run_that_waited_for_an_approval_says_waiting_and_working_apart()
    {
        var queued = new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);
        var asked = queued.AddMinutes(10);
        var answered = asked.AddHours(17);
        var deploy = new StageSnapshot("Deploy to Prod", "deploy_prod", 2, StageState.Running, StageResult.None, []) { ApprovalAskedAt = asked, ApprovalAnsweredAt = answered };
        var run = new PipelineRunSnapshot(
            1, 2, "web Deploy", "1", RunState.Running, RunResult.None, "refs/heads/main", null, null, null, "Alex Example", "manual",
            queued, queued, null, null, [deploy]);
        var row = new PipelineRunRowViewModel(1);

        row.Update(run, answered.AddMinutes(2));
        await Assert.That(row.TimesLine).EndsWith("waited 17h 0m for approval, running for 2m 0s");

        row.Update(run with { Stages = [deploy with { AwaitingApproval = true, ApprovalAnsweredAt = null, State = StageState.Pending }] }, asked.AddHours(17));
        await Assert.That(row.TimesLine).EndsWith("waiting for approval for 17h 0m");
    }

    [Test]
    public async Task A_running_time_is_not_counted_past_a_read_over_two_minutes_old()
    {
        var started = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var run = new PipelineRunSnapshot(
            1, 2, "web Deploy", "1", RunState.Running, RunResult.None, "refs/heads/main", null, null, null, "Alex Example", "manual",
            started, started, null, null, []);
        var row = new PipelineRunRowViewModel(1);

        row.Update(run, started.AddHours(1), started.AddMinutes(5));

        await Assert.That(row.TimesLine).EndsWith("running for 5m 0s");
    }

    [Test]
    public async Task A_pull_request_read_beside_refreshes_every_list_after_an_action()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync);
        lease.IsPageVisible = true;
        await lease.Value.WhenLoadedAsync();
        using var tab = new PullRequestItemTab(4779, fixtures.Connection, test.Services);
        await ShowAsync(tab);
        var asked = false;
        lease.Value.AllActiveRefreshRequested += (_, _) => asked = true;

        lease.Value.RefreshFor(tab.Detail.Selected!);

        await Assert.That(tab.Detail.Selected!.Group).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(asked).IsTrue();
    }

    private static int PullRequestReads(DefaultFixtures fixtures) =>
        fixtures.Requests.Count(r => r.Contains("/_apis/git/pullrequests/4821", StringComparison.Ordinal));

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
