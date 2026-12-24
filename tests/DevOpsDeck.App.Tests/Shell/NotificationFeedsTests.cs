using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The slices' real feeds on the default fixtures: a lease on a list only while its kind is on, none at all (and no
/// request) while everything is off, and a first check that notifies nothing.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class NotificationFeedsTests
{
    private static NotificationFeed[] Feeds() =>
        [.. PullRequestNotifications.Feeds(), .. PipelineNotifications.Feeds(), WorkItemNotifications.Feed()];

    [Test]
    public async Task Every_kind_has_a_feed_registered_by_its_slice()
    {
        await Assert.That(Feeds().Select(f => f.Kind)).IsEquivalentTo(NotificationKinds.All);
    }

    [Test]
    public async Task Lists_are_leased_only_while_their_kind_is_on_and_the_first_check_is_silent()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var service = new NotificationService(Feeds(), test.Services, new RecordingNavigator());

        service.Start();
        await Assert.That(service.Subscribed).IsEmpty();
        await Assert.That(PullRequestLists.Peek(connection)).IsNull();
        await Assert.That(fixtures.Requests).IsEmpty();

        test.Services.Settings.Update(s => s with
        {
            Notifications = new NotificationSettings(true, NotificationKindSettings.Default with { MyRunFailed = false, ApprovalWaiting = false }),
        });

        var pullRequests = PullRequestLists.Peek(connection);
        var workItems = WorkItemLists.Peek(connection);
        await Assert.That(pullRequests).IsNotNull();
        await Assert.That(workItems).IsNotNull();
        await Assert.That(PipelineRunLists.Peek(connection)).IsNull();
        await Assert.That(ApprovalLists.Peek(connection)).IsNull();

        await pullRequests!.CreatedSource.ParkedAsync(0);
        await pullRequests.ReviewingSource.ParkedAsync(0);
        await workItems!.Source.ParkedAsync(0);
        await service.WhenIdleAsync();

        await Assert.That(test.Notifier.Shown).IsEmpty();
        var review = await test.Snapshots.GetNotificationsAsync(connection.CacheKey, NotificationKinds.Name(NotificationKind.ReviewRequested));
        await Assert.That(review.HasBaseline).IsTrue();
        await Assert.That(review.Seen).Contains("review:4833");
        var assigned = await test.Snapshots.GetNotificationsAsync(connection.CacheKey, NotificationKinds.Name(NotificationKind.WorkItemAssigned));
        await Assert.That(assigned.Seen).Contains("workitem:4101");

        test.Services.Settings.Update(s => s with { Notifications = s.NotificationOptions with { Enabled = false } });
        await Assert.That(PullRequestLists.Peek(connection)).IsNull();
        await Assert.That(WorkItemLists.Peek(connection)).IsNull();
        await Assert.That(service.Subscribed).IsEmpty();
    }

    [Test]
    public async Task With_homes_lists_running_turning_every_kind_on_adds_no_request_and_no_list()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var pullRequests = PullRequestLists.Acquire(connection, test.Services.Sync);
        using var runs = PipelineRunLists.Acquire(connection, test.Services.Sync, test.Services.Settings);
        using var approvals = ApprovalLists.Acquire(connection, test.Services.Sync);
        using var workItems = WorkItemLists.Acquire(connection, test.Services.Sync);
        await pullRequests.Value.CreatedSource.ParkedAsync(0);
        await pullRequests.Value.ReviewingSource.ParkedAsync(0);
        await runs.Value.Source.ParkedAsync(0);
        await approvals.Value.Source.ParkedAsync(0);
        await workItems.Value.Source.ParkedAsync(0);
        // The order field's name, read once after the list's first read.
        await workItems.Value.WhenLoadedAsync();
        var before = fixtures.Requests.Count;
        using var service = new NotificationService(Feeds(), test.Services, new RecordingNavigator());

        service.Start();
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true) });
        await service.WhenIdleAsync();

        await Assert.That(service.Subscribed).IsEquivalentTo(NotificationKinds.All);
        await Assert.That(PullRequestLists.Peek(connection)).IsSameReferenceAs(pullRequests.Value);
        await Assert.That(WorkItemLists.Peek(connection)).IsSameReferenceAs(workItems.Value);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    /// <summary>
    /// With every kind on and the window hidden to the tray, the lists the kinds lease poll every 5 minutes (10 on battery
    /// saver): the requests of one hour on the default fixtures, after the first refresh. The numbers are in docs/agents/people-notifications.md
    /// ("Tray and background").
    /// </summary>
    [Test]
    [Arguments(false, HiddenRequestsPerHour)]
    [Arguments(true, HiddenRequestsPerHourOnBatterySaver)]
    public async Task While_hidden_the_kinds_lists_poll_every_five_minutes(bool batterySaver, int perHour)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        var visibility = test.Services.Sync.Visibility;
        visibility.BatterySaver = () => batterySaver;
        using var service = new NotificationService(Feeds(), test.Services, new RecordingNavigator());
        service.Start();
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true) });
        var pullRequests = PullRequestLists.Peek(connection)!;
        Func<long, Task<SyncPark>>[] sources =
        [
            Parks(pullRequests.CreatedSource),
            Parks(pullRequests.ReviewingSource),
            Parks(PipelineRunLists.Peek(connection)!.Source),
            Parks(ApprovalLists.Peek(connection)!.Source),
            Parks(WorkItemLists.Peek(connection)!.Source),
        ];
        var seen = await WaitAll(sources, [0, 0, 0, 0, 0]);
        await service.WhenIdleAsync();
        // The order field's name, read once after the work items' first read.
        await WorkItemLists.Peek(connection)!.WhenLoadedAsync();

        visibility.IsWindowVisible = false;
        seen = await WaitAll(sources, seen);
        var step = SyncSchedule.HiddenInterval * (batterySaver ? SyncSchedule.BatterySaverFactor : 1);
        // The first hidden refresh reads once the stages of a run the visible list leaves out (9099: a newer run is going).
        test.Time.Advance(step);
        seen = await WaitAll(sources, seen);
        var before = fixtures.Requests.Count;
        for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromHours(1); elapsed += step)
        {
            test.Time.Advance(step);
            seen = await WaitAll(sources, seen);
        }

        await service.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(perHour);
    }

    [Test]
    public async Task While_hidden_only_the_enabled_review_feed_fetches_and_restoring_the_page_loads_full_rows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var lists = PullRequestLists.Acquire(connection, test.Services.Sync);
        lists.IsPageVisible = true;
        using var feed = PullRequestNotifications.Feeds().Single(f => f.Kind == NotificationKind.ReviewRequested)
            .Subscribe(connection, test.Services.Sync, test.Services.Settings);
        var reviewing = lists.Value.ReviewingSource;
        var created = lists.Value.CreatedSource;
        var reviewPark = await reviewing.ParkedAsync();
        var createdPark = await created.ParkedAsync();
        var foreground = reviewing.Value;
        var updated = reviewing.LastUpdated;

        test.Services.Sync.Visibility.IsWindowVisible = false;
        reviewPark = await reviewing.ParkedAsync(reviewPark.Number);
        createdPark = await created.ParkedAsync(createdPark.Number);
        var before = fixtures.Requests.Count;
        test.Time.Advance(SyncSchedule.HiddenInterval);
        reviewPark = await reviewing.ParkedAsync(reviewPark.Number);

        await Assert.That(createdPark.Wait).IsNull();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
        await Assert.That(reviewing.Value).IsSameReferenceAs(foreground);
        await Assert.That(reviewing.LastUpdated).IsEqualTo(updated);

        test.Services.Sync.Visibility.IsWindowVisible = true;
        await reviewing.ParkedAsync(reviewPark.Number);
        await Assert.That(reviewing.Value).IsNotSameReferenceAs(foreground);
        await Assert.That(reviewing.LastUpdated).IsEqualTo(test.Time.GetUtcNow());
    }

    [Test]
    public async Task While_hidden_a_list_no_kind_leases_does_not_poll()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var lease = PullRequestLists.Acquire(connection, test.Services.Sync);
        var first = await lease.Value.CreatedSource.ParkedAsync(0);
        await lease.Value.ReviewingSource.ParkedAsync(0);

        test.Services.Sync.Visibility.IsWindowVisible = false;
        var park = await lease.Value.CreatedSource.ParkedAsync(first.Number);
        var before = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromHours(1));

        await Assert.That(park.Wait).IsNull();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task While_hidden_the_deployments_and_release_lists_stay_paused_while_the_kinds_lists_poll()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var service = new NotificationService(Feeds(), test.Services, new RecordingNavigator());
        service.Start();
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true) });
        using var deployments = DevOpsDeck.App.Features.Deployments.DeploymentLists.Acquire(connection, test.Services.Sync);
        var deploymentsFirst = await deployments.Value.Source.ParkedAsync(0);
        using var releases = DevOpsDeck.App.Features.Releases.ReleaseLists.Acquire(connection, test.Services.Sync);
        var releasesFirst = await releases.Value.Source.ParkedAsync(0);
        var reviewing = PullRequestLists.Peek(connection)!.ReviewingSource;
        var reviewingSeen = (await reviewing.ParkedAsync(0)).Number;
        await service.WhenIdleAsync();

        test.Services.Sync.Visibility.IsWindowVisible = false;
        var paused = await deployments.Value.Source.ParkedAsync(deploymentsFirst.Number);
        var releasesPaused = await releases.Value.Source.ParkedAsync(releasesFirst.Number);
        reviewingSeen = (await reviewing.ParkedAsync(reviewingSeen)).Number;
        test.Time.Advance(SyncSchedule.HiddenInterval);
        await reviewing.ParkedAsync(reviewingSeen);

        // The kinds' list went round; no kind leases the deployments or release lists, so each is still in the same
        // wait, unwoken.
        await Assert.That(paused.Wait).IsNull();
        await Assert.That(deployments.Value.Source.CurrentPark).IsSameReferenceAs(paused);
        await Assert.That(releasesPaused.Wait).IsNull();
        await Assert.That(releases.Value.Source.CurrentPark).IsSameReferenceAs(releasesPaused);
    }

    private static Func<long, Task<SyncPark>> Parks<T>(SyncSource<T> source)
        where T : class => after => source.ParkedAsync(after);

    // Waits until every source has gone round and waits again after the park numbered in after; returns the new numbers.
    private static async Task<long[]> WaitAll(Func<long, Task<SyncPark>>[] sources, long[] after)
    {
        var parks = await Task.WhenAll(sources.Select((parked, i) => parked(after[i])));
        return [.. parks.Select(p => p.Number)];
    }

    /// <summary>Requests in one hour hidden, every kind on, default fixtures: 12 rounds of 11, the iterations in every second one and the backlog settings (2) once (5-minute polling; TeamReads keeps them 10 minutes and an hour).</summary>
    private const int HiddenRequestsPerHour = 140;

    /// <summary>The same on battery saver: 6 rounds of 12, and the backlog settings (2).</summary>
    private const int HiddenRequestsPerHourOnBatterySaver = 74;

    [Test]
    public async Task The_activity_rule_counts_the_comments_others_wrote_on_4821_as_its_pane_shows_them()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        using var lists = PullRequestLists.Acquire(connection, test.Services.Sync);
        await lists.Value.CreatedSource.ParkedAsync(0);

        var context = new NotificationContext(DefaultFixtures.Me, test.Time.GetUtcNow(), _ => false);
        var result = PullRequestNotifications.Activity(lists.Value.CreatedSource.Value!, context);

        // !4821's threads: 15 shown with a comment by someone else, 17 such comments (the system, deleted and
        // coverage-bot rules are the pane's); and one reviewer voted. Its event is one, however many.
        await Assert.That(result.Present.Count(k => k.StartsWith("comment:4821:", StringComparison.Ordinal))).IsEqualTo(17);
        var e = result.Events.Single(x => x.Item?.ToString() == "pullrequest:4821");
        await Assert.That(e.IdsOnly.Title).IsEqualTo("17 new comments and 1 new vote on your pull request");
    }

    [Test]
    public async Task Hidden_pull_request_activity_reports_comments_and_votes_once()
    {
        using var fixtures = new DefaultFixtures();
        Task<PullRequestList> Read() => LoadPullRequests.CreatedByMeAsync(fixtures.Connection, null, notificationOnly: true, CancellationToken.None);

        var result = PullRequestNotifications.Activity(await Read(), Context(fixtures));
        var alert = result.Events.Single(e => e.Item?.ToString() == "pullrequest:4821");
        await Assert.That(result.Present.Count(k => k.StartsWith("comment:4821:", StringComparison.Ordinal))).IsEqualTo(17);
        await Assert.That(alert.IdsOnly.Title).IsEqualTo("8 new comments and 1 new vote on your pull request");

        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var next = PullRequestNotifications.Activity(await Read(), Context(fixtures, result.Present));
        await Assert.That(next.Events).IsEmpty();
    }

    [Test]
    public async Task Hidden_review_poll_reports_a_cleared_vote_once()
    {
        using var fixtures = new DefaultFixtures();
        Task<PullRequestList> Read() => LoadPullRequests.ReviewingAsync(fixtures.Connection, null, notificationOnly: true, CancellationToken.None);

        var baseline = PullRequestNotifications.ReviewRequested(await Read(), Context(fixtures));
        await Assert.That(baseline.Present).Contains("voted:4819:1");
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("searchCriteria.reviewerId=", StringComparison.Ordinal))
            {
                return body;
            }

            var json = JsonNode.Parse(body)!;
            var pr = json["value"]!.AsArray().Single(p => p!["pullRequestId"]!.GetValue<int>() == 4819)!;
            var me = pr["reviewers"]!.AsArray().Single(r => r!["id"]!.GetValue<Guid>() == DefaultFixtures.Me)!;
            me["vote"] = 0;
            return json.ToJsonString();
        };

        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var result = PullRequestNotifications.ReviewRequested(await Read(), Context(fixtures, baseline.Present));
        var alert = result.Events.Single();
        await Assert.That(alert.Item?.ToString()).IsEqualTo("pullrequest:4819");
        await Assert.That(alert.IdsOnly.Title).IsEqualTo("Needs your review again");

        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var next = PullRequestNotifications.ReviewRequested(await Read(), Context(fixtures, result.Present.Concat(baseline.Present)));
        await Assert.That(next.Events).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Hidden_run_poll_reports_failures_once_and_excludes_rejections_and_superseded_failures(bool timelineUnavailable)
    {
        using var fixtures = new DefaultFixtures();
        if (timelineUnavailable)
        {
            fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/builds/9125/timeline", StringComparison.Ordinal);
        }

        var runs = await LoadPipelineRuns.ForNotificationsAsync(fixtures.Connection, null, null, fixtures.Time, CancellationToken.None);
        var result = PipelineNotifications.RunFailed(runs, Context(fixtures));
        await Assert.That(result.Events.Select(e => e.Item?.ToString())).Contains("pipelinerun:9117");
        await Assert.That(result.Events.Select(e => e.Item?.ToString())).DoesNotContain("pipelinerun:9125");
        await Assert.That(runs.Runs.Any(r => r.Id == 9110)).IsFalse();
        await Assert.That(runs.Runs.Any(r => r.Id == 9125 && r.IsRejected)).IsEqualTo(!timelineUnavailable);

        fixtures.Capture.NoAnswer = null;
        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var nextRuns = await LoadPipelineRuns.ForNotificationsAsync(fixtures.Connection, runs, null, fixtures.Time, CancellationToken.None);
        await Assert.That(nextRuns.Runs.Any(r => r.Id == 9125 && r.IsRejected)).IsTrue();
        var next = PipelineNotifications.RunFailed(nextRuns, Context(fixtures, result.Present));
        await Assert.That(next.Events).IsEmpty();

        var before = fixtures.Requests.Count;
        var foreground = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, nextRuns, fixtures.Time, CancellationToken.None);
        await Assert.That(foreground.Runs.Single(r => r.Id == 9117).Stages).IsNotNull();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/builds/9117/timeline", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Hidden_run_poll_retries_an_unread_approval_even_when_another_check_failed()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/builds/9125/timeline", StringComparison.Ordinal))
            {
                return body;
            }

            var json = JsonNode.Parse(body)!;
            json["records"]!.AsArray().Add(new JsonObject
            {
                ["id"] = "5a3c1e00-0000-4000-8000-00000000b125",
                ["parentId"] = "5a3c1e00-0000-4000-8000-00000000c125",
                ["type"] = "Checkpoint.TaskCheck",
                ["name"] = "Business hours",
                ["state"] = "completed",
                ["result"] = "failed",
            });
            return json.ToJsonString();
        };
        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("/approvals/5a3c1e00-0000-4000-8000-00000000a125", StringComparison.Ordinal);

        var foreground = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        var stage = foreground.Runs.Single(r => r.Id == 9125).Stages!.Single(s => s.Name == "Deploy to Prod");
        await Assert.That(stage.CheckUnread).IsFalse();
        await Assert.That(stage.ApprovalUnread).IsTrue();

        var before = fixtures.Requests.Count;
        var foregroundRetry = await LoadPipelineRuns.RunAsync(fixtures.Connection, foreground, fixtures.Time, CancellationToken.None);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/builds/9125/timeline", StringComparison.Ordinal))).IsTrue();
        await Assert.That(foregroundRetry.Runs.Single(r => r.Id == 9125).Stages!.Any(s => s.ApprovalUnread)).IsTrue();

        before = fixtures.Requests.Count;
        var hidden = await LoadPipelineRuns.ForNotificationsAsync(fixtures.Connection, null, foreground, fixtures.Time, CancellationToken.None);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/builds/9125/timeline", StringComparison.Ordinal))).IsTrue();
        await Assert.That(hidden.Runs.Any(r => r.Id == 9125)).IsFalse();
        var result = PipelineNotifications.RunFailed(hidden, Context(fixtures));
        await Assert.That(result.Events.Select(e => e.Item?.ToString())).DoesNotContain("pipelinerun:9125");

        // Restoring the window uses the full read and sends its value to the same rule.
        var restoredDuringOutage = await LoadPipelineRuns.RunAsync(fixtures.Connection, foreground, hidden, fixtures.Time, CancellationToken.None);
        var incomplete = restoredDuringOutage.Runs.Single(r => r.Id == 9125);
        await Assert.That(incomplete.HasCompleteStages).IsFalse();
        await Assert.That(incomplete.IsRejected).IsFalse();
        var restoreResult = PipelineNotifications.RunFailed(restoredDuringOutage, Context(fixtures, result.Present));
        await Assert.That(restoreResult.Events.Select(e => e.Item?.ToString())).DoesNotContain("pipelinerun:9125");
        await Assert.That(restoreResult.Present).DoesNotContain(PipelineNotifications.RunKey(incomplete));

        fixtures.Capture.NoAnswer = null;
        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        before = fixtures.Requests.Count;
        var next = await LoadPipelineRuns.ForNotificationsAsync(fixtures.Connection, hidden, foreground, fixtures.Time, CancellationToken.None);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/builds/9125/timeline", StringComparison.Ordinal))).IsTrue();
        await Assert.That(next.Runs.Single(r => r.Id == 9125).IsRejected).IsTrue();
        var nextResult = PipelineNotifications.RunFailed(next, Context(fixtures, result.Present));
        await Assert.That(nextResult.Events.Select(e => e.Item?.ToString())).DoesNotContain("pipelinerun:9125");

        before = fixtures.Requests.Count;
        var restored = await LoadPipelineRuns.RunAsync(fixtures.Connection, foreground, next, fixtures.Time, CancellationToken.None);
        await Assert.That(restored.Runs.Single(r => r.Id == 9125).IsRejected).IsTrue();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/builds/9125/timeline", StringComparison.Ordinal))).IsFalse();

        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var last = await LoadPipelineRuns.ForNotificationsAsync(fixtures.Connection, next, restored, fixtures.Time, CancellationToken.None);
        var lastResult = PipelineNotifications.RunFailed(last, Context(fixtures, result.Present.Concat(nextResult.Present)));
        await Assert.That(lastResult.Events).IsEmpty();
    }

    [Test]
    public async Task Hidden_run_poll_leaves_out_hidden_runs_and_known_closed_pull_requests_without_reading_them()
    {
        using var fixtures = new DefaultFixtures();
        var read = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        await Assert.That(read.PullRequests!.Where(c => c.State != PullRequestLookState.Open).Select(c => c.Id)).IsEquivalentTo([4760]);

        var before = fixtures.Requests.Count;
        var runs = await LoadPipelineRuns.ForNotificationsAsync(
            fixtures.Connection, null, read, fixtures.Time, CancellationToken.None, run => run.Id == 9117);

        await Assert.That(runs.Runs.Select(r => r.Id)).DoesNotContain(9098).And.DoesNotContain(9117);
        await Assert.That(runs.Runs.Select(r => r.Id)).Contains(9113);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/_apis/git/pullrequests", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Hidden_approval_poll_reports_direct_and_group_approvals_once()
    {
        using var fixtures = new DefaultFixtures();
        var approvals = await LoadApprovals.ForNotificationsAsync(fixtures.Connection, null, null, CancellationToken.None);
        var result = PipelineNotifications.ApprovalWaiting(approvals, Context(fixtures));
        await Assert.That(result.Events.Select(e => e.Item?.ToString() ?? string.Empty)).IsEquivalentTo(
            ["approval:5a3c1e00-0000-4000-8000-00000000a130", "approval:5a3c1e00-0000-4000-8000-00000000a131"]);

        fixtures.Time.Advance(SyncSchedule.HiddenInterval);
        var nextApprovals = await LoadApprovals.ForNotificationsAsync(fixtures.Connection, approvals, null, CancellationToken.None);
        var next = PipelineNotifications.ApprovalWaiting(nextApprovals, Context(fixtures, result.Present));
        await Assert.That(next.Events).IsEmpty();
    }

    private static NotificationContext Context(DefaultFixtures fixtures, IEnumerable<string>? seen = null) =>
        new(DefaultFixtures.Me, fixtures.Time.GetUtcNow(), (seen ?? []).ToHashSet(StringComparer.Ordinal).Contains);
}
