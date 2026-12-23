using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Tests.Features.PullRequests;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>Every kind's rule over invented lists: what is present, what notifies, and the edge cases each rule names.</summary>
public class NotificationRulesTests
{
    private static readonly Guid _me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
    private static readonly Guid _other = Guid.Parse("5a3c1e00-0000-4000-8000-000000000002");
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static NotificationContext Context(params string[] seen) => new(_me, _now, seen.ToHashSet().Contains);

    private static PullRequestSnapshot Review(int id, PullRequestGroup group = PullRequestGroup.NeedsMyReview, bool draft = false) =>
        Snapshot.Sample() with { Id = id, Group = group, IsDraft = draft };

    private static PullRequestSnapshot Mine(int id, IReadOnlyList<CommentMark>? comments = null, params ReviewerSnapshot[] reviewers) =>
        Snapshot.Sample(mine: true) with { Id = id, OthersComments = comments, Reviewers = reviewers };

    private static CommentMark Comment(int thread, int comment, string author = "Noor Sample", double hoursAgo = 1) =>
        new(thread, comment, _now.AddHours(-hoursAgo), author);

    [Test]
    public async Task A_pull_request_newly_in_needs_my_review_notifies_once()
    {
        var list = new PullRequestList([Review(4821), Review(4822)]);

        var first = PullRequestNotifications.ReviewRequested(list, Context("review:4822"));

        await Assert.That(first.Present).IsEquivalentTo(["review:4821", "review:4822"]);
        await Assert.That(first.Events.Select(e => e.Key)).IsEquivalentTo(["review:4821"]);
        var e = first.Events[0];
        await Assert.That(e.WithTitles.Title).IsEqualTo("Review requested by Noor Sample");
        await Assert.That(e.WithTitles.Body).IsEqualTo("!4821 Add a retry to the sample job · sample-repo");
        await Assert.That(e.IdsOnly.Title).IsEqualTo("Review requested");
        await Assert.That(e.IdsOnly.Body).IsEqualTo("!4821 · sample-repo");
        await Assert.That(e.Item!.ToString()).IsEqualTo("pullrequest:4821");

        var again = PullRequestNotifications.ReviewRequested(list, Context("review:4821", "review:4822"));
        await Assert.That(again.Events).IsEmpty();
    }

    // The memory across checks, as the service keeps it: every present key is seen from the next check on.
    private sealed class Memory
    {
        private readonly HashSet<string> _seen = [];

        public bool Baseline { get; init; }

        public IReadOnlyList<string> Check(params PullRequestSnapshot[] reviewing)
        {
            var result = PullRequestNotifications.ReviewRequested(new PullRequestList(reviewing), new NotificationContext(_me, _now, _seen.Contains));
            var first = _seen.Count == 0 && Baseline;
            _seen.UnionWith(result.Present);
            return first ? [] : [.. result.Events.Select(e => e.Key)];
        }
    }

    private static PullRequestSnapshot Voted(int id, int vote = 10) =>
        Review(id, PullRequestGroup.Other) with { Reviewers = [new ReviewerSnapshot("Alex Example", vote, false, false, true, _me.ToString())] };

    private static PullRequestSnapshot Waiting(int id) =>
        Review(id) with { Reviewers = [new ReviewerSnapshot("Alex Example", 0, false, false, true, _me.ToString())] };

    [Test]
    public async Task A_cleared_vote_asks_again_once_per_reset()
    {
        var memory = new Memory();
        await Assert.That(memory.Check(Waiting(4821))).IsEquivalentTo(["review:4821"]);
        await Assert.That(memory.Check(Voted(4821))).IsEmpty();
        await Assert.That(memory.Check(Voted(4821, 5))).IsEmpty();

        // A push clears my vote: back in Needs my review.
        await Assert.That(memory.Check(Waiting(4821))).IsEquivalentTo(["again:4821:1"]);
        await Assert.That(memory.Check(Waiting(4821))).IsEmpty();
        await Assert.That(memory.Check(Waiting(4821))).IsEmpty();

        // Voted and cleared once more: told again, once.
        await Assert.That(memory.Check(Voted(4821))).IsEmpty();
        await Assert.That(memory.Check(Waiting(4821))).IsEquivalentTo(["again:4821:2"]);
        await Assert.That(memory.Check(Waiting(4821))).IsEmpty();
    }

    [Test]
    public async Task The_again_notification_has_its_own_line_and_no_title_in_ids_only()
    {
        var result = PullRequestNotifications.ReviewRequested(new PullRequestList([Waiting(4821)]), Context("review:4821", "voted:4821:1"));

        var e = result.Events.Single();
        await Assert.That(e.Key).IsEqualTo("again:4821:1");
        await Assert.That(e.WithTitles.Title).IsEqualTo("Needs your review again");
        await Assert.That(e.IdsOnly.Title).IsEqualTo("Needs your review again");
        await Assert.That(e.IdsOnly.Body).DoesNotContain(Snapshot.Sample().Title);
        await Assert.That(e.Item!.ToString()).IsEqualTo("pullrequest:4821");
    }

    [Test]
    public async Task A_reset_while_the_app_was_closed_asks_at_the_next_check()
    {
        // What the memory kept from before the app closed: reviewed, voted, one reset already told.
        var result = PullRequestNotifications.ReviewRequested(
            new PullRequestList([Waiting(4821)]),
            Context("review:4821", "voted:4821:1", "again:4821:1", "voted:4821:2"));

        await Assert.That(result.Events.Select(e => e.Key)).IsEquivalentTo(["again:4821:2"]);
        await Assert.That(result.Present).IsEquivalentTo(["review:4821", "again:4821:1", "again:4821:2"]);
    }

    [Test]
    public async Task A_pull_request_I_never_voted_on_asks_nothing_when_it_comes_back()
    {
        var memory = new Memory();
        await Assert.That(memory.Check(Waiting(4821))).IsEquivalentTo(["review:4821"]);

        // Out of my lists (a list that did not come back whole, a reviewer removed and added), then back: nothing.
        await Assert.That(memory.Check()).IsEmpty();
        await Assert.That(memory.Check(Waiting(4821))).IsEmpty();

        // In Other without a vote of mine (I declined, or a group vote): nothing either.
        await Assert.That(memory.Check(Review(4821, PullRequestGroup.Other))).IsEmpty();
        await Assert.That(memory.Check(Waiting(4821))).IsEmpty();
    }

    [Test]
    public async Task The_baseline_is_silent_and_a_vote_seen_there_still_counts()
    {
        var memory = new Memory { Baseline = true };
        await Assert.That(memory.Check(Voted(4821), Waiting(4822))).IsEmpty();

        await Assert.That(memory.Check(Waiting(4821), Waiting(4822))).IsEquivalentTo(["again:4821:1"]);
    }

    [Test]
    public async Task Resets_are_told_at_most_max_resets_times()
    {
        var memory = new Memory();
        memory.Check(Waiting(4821));
        var told = 0;
        for (var i = 0; i < PullRequestNotifications.MaxResets + 3; i++)
        {
            memory.Check(Voted(4821));
            told += memory.Check(Waiting(4821)).Count;
        }

        await Assert.That(told).IsEqualTo(PullRequestNotifications.MaxResets);
    }

    [Test]
    public async Task A_review_I_voted_on_stays_known_so_coming_back_without_a_seen_vote_asks_nothing_but_a_published_draft_does()
    {
        // In Other (a vote the app never saw as mine): the key stays present.
        var voted = PullRequestNotifications.ReviewRequested(new PullRequestList([Review(4821, PullRequestGroup.Other)]), Context("review:4821"));
        await Assert.That(voted.Present).IsEquivalentTo(["review:4821"]);

        // Back in Needs my review with no vote of mine seen: already seen, nothing.
        var reset = PullRequestNotifications.ReviewRequested(new PullRequestList([Review(4821)]), Context("review:4821"));
        await Assert.That(reset.Events).IsEmpty();

        // A draft I review is not kept: publishing it notifies.
        var draft = PullRequestNotifications.ReviewRequested(new PullRequestList([Review(4824, PullRequestGroup.Other, draft: true)]), Context());
        await Assert.That(draft.Present).IsEmpty();
        var published = PullRequestNotifications.ReviewRequested(new PullRequestList([Review(4824)]), Context());
        await Assert.That(published.Events.Select(e => e.Key)).IsEquivalentTo(["review:4824"]);
    }

    [Test]
    public async Task Several_new_replies_on_my_pull_request_are_one_event()
    {
        var pr = Mine(4821, [Comment(7, 1), Comment(7, 2, "Ivo Sample"), Comment(9, 1)]);

        var result = PullRequestNotifications.Activity(new PullRequestList([pr]), Context("comment:4821:7:1"));

        await Assert.That(result.Present).IsEquivalentTo(["comment:4821:7:1", "comment:4821:7:2", "comment:4821:9:1"]);
        await Assert.That(result.Events).Count().IsEqualTo(1);
        var e = result.Events[0];
        await Assert.That(e.Kind).IsEqualTo(NotificationKind.MyPullRequestActivity);
        await Assert.That(e.WithTitles.Title).IsEqualTo("2 new comments on your pull request (Ivo Sample, Noor Sample)");
        await Assert.That(e.IdsOnly.Title).IsEqualTo("2 new comments on your pull request");
        await Assert.That(e.IdsOnly.Body).IsEqualTo("!4821 · sample-repo");
        await Assert.That(e.Key).IsEqualTo("comment:4821:9:1");
    }

    [Test]
    public async Task A_vote_by_someone_else_notifies_and_my_own_vote_or_a_groups_never_does()
    {
        var pr = Mine(
            4821,
            null,
            new ReviewerSnapshot("Noor Sample", 10, false, false, false, _other.ToString()),
            new ReviewerSnapshot("Alex Example", 10, false, false, true, _me.ToString()),
            new ReviewerSnapshot("Release approvers", -10, false, true, false, "group"),
            new ReviewerSnapshot("Ivo Sample", 0, false, false, false, "ivo"));

        var result = PullRequestNotifications.Activity(new PullRequestList([pr]), Context());

        await Assert.That(result.Present).IsEquivalentTo([$"vote:4821:{_other}:10"]);
        await Assert.That(result.Events.Single().WithTitles.Title).IsEqualTo("Noor Sample approved your pull request");
        await Assert.That(result.Events.Single().IdsOnly.Title).IsEqualTo("A reviewer approved your pull request");

        // A changed vote is a new key.
        var changed = pr with { Reviewers = [new ReviewerSnapshot("Noor Sample", -5, false, false, false, _other.ToString())] };
        var after = PullRequestNotifications.Activity(new PullRequestList([changed]), Context($"vote:4821:{_other}:10"));
        await Assert.That(after.Events.Single().WithTitles.Title).IsEqualTo("Noor Sample is waiting for you on your pull request");
    }

    [Test]
    public async Task Comments_and_votes_together_are_counted_and_old_comments_are_recorded_quietly()
    {
        var pr = Mine(4821, [Comment(7, 1), Comment(8, 1, hoursAgo: 30)], new ReviewerSnapshot("Noor Sample", 5, false, false, false, _other.ToString()));

        var result = PullRequestNotifications.Activity(new PullRequestList([pr]), Context());

        await Assert.That(result.Present).Contains("comment:4821:8:1");
        await Assert.That(result.Events.Single().WithTitles.Title).IsEqualTo("1 new comment and 1 new vote on your pull request");
    }

    [Test]
    public async Task Someone_elses_pull_request_in_the_created_list_is_ignored()
    {
        var notMine = Mine(4830, [Comment(1, 1)]) with { CreatedByMe = false };
        await Assert.That(PullRequestNotifications.Activity(new PullRequestList([notMine]), Context()).Present).IsEmpty();
    }

    private static PipelineRunSnapshot Run(int id, RunResult result, double finishedHoursAgo = 1, StageSnapshot? stage = null, RunState state = RunState.Completed) => new(
        id, 1, "orders-api CI", $"20261214.{id}", state, result, "refs/heads/main", null, null, null,
        "Alex Example", "Push", _now.AddHours(-2), _now.AddHours(-2), state == RunState.Completed ? _now.AddHours(-finishedHoursAgo) : null, null,
        stage is null ? [] : [stage]);

    private static StageSnapshot FailedStage(string name, StageCheckSnapshot? stoppedBy = null) =>
        new(name, name.ToLowerInvariant(), 1, StageState.Completed, StageResult.Failed, [], stoppedBy);

    [Test]
    public async Task A_failed_run_of_mine_notifies_and_partial_cancelled_running_and_rejected_do_not()
    {
        var rejected = Run(9125, RunResult.Failed, stage: FailedStage(
            "Deploy to Prod", new StageCheckSnapshot(StageCheckOutcome.ApprovalRejected, "Approval", "Alex Example", null, null, [])));
        var list = new PipelineRunList([
            Run(9117, RunResult.Failed, stage: FailedStage("Integration tests")),
            Run(9116, RunResult.PartiallySucceeded),
            Run(9114, RunResult.Canceled),
            Run(9120, RunResult.None, state: RunState.Running),
            rejected,
        ]);

        var result = PipelineNotifications.RunFailed(list, Context());

        await Assert.That(result.Events).Count().IsEqualTo(1);
        var e = result.Events[0];
        await Assert.That(e.WithTitles.Body).IsEqualTo("orders-api CI 20261214.9117 · Integration tests");
        await Assert.That(e.IdsOnly.Body).IsEqualTo("Run 9117");
        await Assert.That(e.Item!.ToString()).IsEqualTo("pipelinerun:9117");
        await Assert.That(result.Present).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task An_incomplete_run_is_not_alerted_or_remembered_until_a_failure_can_be_confirmed(bool timelineRead)
    {
        var failed = Run(9117, RunResult.Failed, stage: FailedStage("Integration tests"));
        var incomplete = failed with { Stages = timelineRead ? [failed.Stages![0] with { ApprovalUnread = true }] : null };
        var deferred = PipelineNotifications.RunFailed(new PipelineRunList([incomplete]), Context());

        await Assert.That(deferred.Events).IsEmpty();
        await Assert.That(deferred.Present).IsEmpty();

        var confirmed = PipelineNotifications.RunFailed(new PipelineRunList([failed]), Context([.. deferred.Present]));
        await Assert.That(confirmed.Events).Count().IsEqualTo(1);
        await Assert.That(confirmed.Present).Contains(PipelineNotifications.RunKey(failed));
    }

    [Test]
    public async Task A_run_retried_that_fails_again_notifies_again_and_an_old_failure_does_not()
    {
        var first = Run(9117, RunResult.Failed, finishedHoursAgo: 2);
        var seen = PipelineNotifications.RunFailed(new PipelineRunList([first]), Context()).Present.Single();

        var retried = first with { FinishedAt = _now.AddMinutes(-5) };
        var again = PipelineNotifications.RunFailed(new PipelineRunList([retried]), Context(seen));
        await Assert.That(again.Events).Count().IsEqualTo(1);

        var old = PipelineNotifications.RunFailed(new PipelineRunList([Run(9100, RunResult.Failed, finishedHoursAgo: 30)]), Context());
        await Assert.That(old.Present).Count().IsEqualTo(1);
        await Assert.That(old.Events).IsEmpty();
    }

    private static ApprovalSnapshot Approval(Guid id, double waitingHours) => new(
        id, ApproverStatus.Pending, _now.AddHours(-waitingHours), Run(9131, RunResult.None, state: RunState.Running), "orders-api Deploy", "Deploy to Test",
        "deploy_test", null, "Test", "environment", null, null, 0, false, null, [], false, [], true, false, null, null);

    [Test]
    public async Task An_approval_newly_waiting_notifies_once_unless_it_waited_more_than_a_day()
    {
        var fresh = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131");
        var old = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130");

        var result = PipelineNotifications.ApprovalWaiting(new ApprovalList([Approval(fresh, 1), Approval(old, 30)]), Context());

        await Assert.That(result.Present).IsEquivalentTo([$"approval:{fresh}", $"approval:{old}"]);
        var e = result.Events.Single();
        await Assert.That(e.WithTitles.Body).IsEqualTo("orders-api CI 20261214.9131: Deploy to Test · Test");
        await Assert.That(e.IdsOnly.Body).IsEqualTo("Run 9131 · Deploy to Test");
        await Assert.That(e.Item!.ToString()).IsEqualTo($"approval:{fresh}");

        var again = PipelineNotifications.ApprovalWaiting(new ApprovalList([Approval(fresh, 1)]), Context($"approval:{fresh}"));
        await Assert.That(again.Events).IsEmpty();
    }

    private static WorkItemSnapshot Item(int id, Guid? changedBy, double changedHoursAgo = 1, bool mine = true) =>
        new(id, 3, "Task", "Write the sample", "Active", mine ? _me : _other, "Alex Example", "Sample\\Sprint 23", null, _now.AddHours(-changedHoursAgo),
            string.Empty, mine, null, changedBy);

    [Test]
    public async Task A_work_item_assigned_to_me_by_someone_else_notifies_and_my_own_doing_does_not()
    {
        var list = new WorkItemList([], [Item(4101, _other), Item(4102, _me), Item(4103, _other, changedHoursAgo: 30), Item(4104, _other, mine: false)], [], []);

        var result = WorkItemNotifications.Assigned(list, Context());

        await Assert.That(result.Present).IsEquivalentTo(["workitem:4101", "workitem:4102", "workitem:4103"]);
        var e = result.Events.Single();
        await Assert.That(e.WithTitles.Body).IsEqualTo("Task 4101 Write the sample");
        await Assert.That(e.IdsOnly.Body).IsEqualTo("Task 4101");
        await Assert.That(e.Item!.ToString()).IsEqualTo("workitem:4101");

        await Assert.That(WorkItemNotifications.Assigned(list, Context("workitem:4101")).Events).IsEmpty();
    }

    [Test]
    public async Task No_text_form_holds_comment_text_or_branch_names()
    {
        var pr = Mine(4821, [Comment(7, 1)]);
        var e = PullRequestNotifications.Activity(new PullRequestList([pr]), Context()).Events.Single();
        string[] texts = [e.WithTitles.Title, e.WithTitles.Body, e.IdsOnly.Title, e.IdsOnly.Body];
        await Assert.That(texts.Any(t => t.Contains("feature/retry", StringComparison.Ordinal))).IsFalse();
        await Assert.That(texts.Skip(2).Any(t => t.Contains("Add a retry", StringComparison.Ordinal))).IsFalse();
    }
}
