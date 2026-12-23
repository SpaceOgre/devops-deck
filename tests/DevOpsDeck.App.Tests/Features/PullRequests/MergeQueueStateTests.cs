using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Features.MergeQueue;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// A pull request's merge queue standing as rows and panes show it: in the queue only with auto-complete set and
/// published, its badge, tone, priority, the pane's line, and the auto-complete confirm texts.
/// </summary>
public class MergeQueueStateTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

    private static PullRequestSnapshot Pr(MergeQueuePlace? queue) => MergeQueueRulesTests.Pr(4821, "orders-api", "main", queue);

    [Test]
    public async Task A_place_is_shown_only_with_auto_complete_set_on_a_published_pull_request()
    {
        var placed = Pr(MergeQueueRulesTests.Placed(2));

        await Assert.That(MergeQueueState.Of(placed)!.Standing).IsEqualTo(MergeQueueStanding.Placed);
        await Assert.That(MergeQueueState.Of(placed with { AutoCompleteSetBy = null })).IsNull();
        await Assert.That(MergeQueueState.Of(placed with { IsDraft = true })).IsNull();
        await Assert.That(MergeQueueState.Of(placed with { State = PullRequestState.Completed })).IsNull();
        await Assert.That(PullRequestPresenter.RowBadges(placed with { AutoCompleteSetBy = null }, _now).Any(b => b.Text.StartsWith("Queue", StringComparison.Ordinal))).IsFalse();
        await Assert.That(MergeQueueState.Of(placed with { MergeQueue = null })).IsNull();
    }

    [Test]
    public async Task A_waiting_pull_request_shows_as_in_the_queue_waiting()
    {
        var waiting = Pr(MergeQueueRulesTests.Waiting());

        var badge = PullRequestPresenter.RowBadges(waiting, _now).Single(b => b.Text == "Queue");

        await Assert.That(badge.Tone).IsEqualTo(BadgeTone.Waiting);
        await Assert.That(badge.Compact).IsEqualTo("Q");
        await Assert.That(badge.ToolTip).IsEqualTo("On the platform, missing: Minimum number of reviewers");
    }

    [Test]
    public async Task Left_or_removed_or_no_status_with_auto_complete_set_is_not_yet_picked_up()
    {
        var left = SampleMergeQueue.Read("No ticket. Turn on auto-complete to board");
        var stale = MergeQueueRulesTests.Removed();

        foreach (var status in new[] { left, MergeQueueStatus.NoStatus, stale })
        {
            var state = MergeQueueState.Of(Pr(status))!;
            await Assert.That(state.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
            await Assert.That(state.BadgeText).IsEqualTo("Queue");
            await Assert.That(state.Activity).IsEqualTo("Not yet picked up by the queue");
            await Assert.That(state.Tone).IsEqualTo(BadgeTone.Neutral);
        }

        // Without auto-complete, one that says it left and no status show nothing: it is not in the queue.
        await Assert.That(MergeQueueState.Of(Pr(left) with { AutoCompleteSetBy = null })).IsNull();
        await Assert.That(PullRequestPresenter.RowBadges(Pr(MergeQueueStatus.NoStatus) with { AutoCompleteSetBy = null }, _now)
            .Any(b => b.Text.StartsWith("Queue", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task The_queues_last_word_is_said_beside_not_yet_picked_up_in_the_line_and_the_tooltips()
    {
        var removed = MergeQueueRulesTests.Removed() with { Since = _now.AddHours(-2) };
        const string Both = "Not yet picked up by the queue. Its last word, 2h ago: Taken off the train: the reason is in its thread";
        var pr = Pr(removed);

        await Assert.That(PullRequestPresenter.StateLine(pr, _now)).EndsWith(Both);
        await Assert.That(PullRequestPresenter.RowBadges(pr, _now).Single(b => b.Text == "Queue").ToolTip).IsEqualTo(Both);
        await Assert.That(MergeQueueRules.ToolTip(MergeQueueRules.Entries([pr], null)[0], _now)).EndsWith(Both + ".");
        await Assert.That(PullRequestPresenter.DescribeQueue(Pr(removed with { Since = null }), _now))
            .IsEqualTo("Not yet picked up by the queue. Its last word: Taken off the train: the reason is in its thread");
        await Assert.That(PullRequestPresenter.DescribeQueue(Pr(MergeQueueStatus.NoStatus), _now)).IsEqualTo("Not yet picked up by the queue");
    }

    [Test]
    public async Task Left_or_removed_after_auto_complete_was_set_is_out_of_the_queue()
    {
        var removed = MergeQueueRulesTests.Removed() with { Since = _now, Joined = _now.AddMinutes(-5) };
        var left = SampleMergeQueue.Read("No ticket. Turn on auto-complete to board") with { Since = _now, Joined = _now.AddMinutes(-5) };

        var state = MergeQueueState.Of(Pr(removed))!;
        await Assert.That((state.Standing, state.IsInQueue)).IsEqualTo((MergeQueueStanding.Removed, false));
        await Assert.That(state.Describe(_now)).IsEqualTo("Taken off the train: the reason is in its thread");
        await Assert.That(MergeQueueState.Of(Pr(left))).IsNull();

        // Set again since: put back, until the queue posts again.
        await Assert.That(MergeQueueState.Of(Pr(removed with { Joined = _now.AddMinutes(5) }))!.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
    }

    [Test]
    public async Task Without_joined_by_nothing_is_said_of_joining()
    {
        var unsaid = SampleMergeQueue.Settings with { JoinedBy = null };
        var none = MergeQueueState.Of(Pr(MergeQueueStatus.Find([], unsaid)))!;
        await Assert.That((none.Standing, none.Describe(_now))).IsEqualTo((MergeQueueStanding.NotPickedUp, "No status from the queue yet"));

        var left = SampleMergeQueue.Read("No ticket", settings: unsaid) with { Since = _now.AddHours(-3) };
        await Assert.That(PullRequestPresenter.DescribeQueue(Pr(left), _now)).IsEqualTo("No newer status from the queue. Its last word, 3h ago: No ticket");

        // Auto-complete set after the place was given does not make the place an old one.
        var placed = SampleMergeQueue.Read("Car 1: inspection under way", settings: unsaid) with { Since = _now.AddHours(-3), Joined = _now };
        await Assert.That(MergeQueueState.Of(Pr(placed))!.Standing).IsEqualTo(MergeQueueStanding.Placed);
    }

    [Test]
    public async Task A_removal_without_auto_complete_is_failed_on_the_row()
    {
        var removed = Pr(MergeQueueRulesTests.Removed()) with { AutoCompleteSetBy = null };

        var state = MergeQueueState.Of(removed)!;

        await Assert.That(state.Standing).IsEqualTo(MergeQueueStanding.Removed);
        await Assert.That(state.IsInQueue).IsFalse();
        await Assert.That(PullRequestRules.RowStatus(removed)).IsEqualTo(StatusKind.Failed);
        await Assert.That(PullRequestPresenter.RowBadges(removed, _now).Single(b => b.Tone == BadgeTone.Failed).Text).IsEqualTo("Removed from queue");
        await Assert.That(PullRequestPresenter.StateLine(removed, _now)).IsEqualTo("Taken off the train: the reason is in its thread");
    }

    [Test]
    [Arguments(true, "cleared on main 3f9c2ab, departing", BadgeTone.Succeeded)]
    [Arguments(false, "inspection under way", BadgeTone.Running)]
    [Arguments(false, "inspection booked on main 3f9c2ab", BadgeTone.Running)]
    [Arguments(false, "cleared on main 3f9c2ab, follows !4840", BadgeTone.Running)]
    [Arguments(false, "next departure, once main is clear", BadgeTone.Waiting)]
    public async Task A_places_tone_says_succeeded_running_or_waiting_its_turn(bool succeeded, string activity, BadgeTone tone)
    {
        var pr = Pr(SampleMergeQueue.Read($"Car 1: {activity}", succeeded ? GitStatusState.Succeeded : GitStatusState.Pending));

        var badge = PullRequestPresenter.RowBadges(pr, _now).Single(b => b.Text == "Queue 1st");

        await Assert.That(badge.Tone).IsEqualTo(tone);
        await Assert.That(badge.Compact).IsEqualTo("1st");
    }

    [Test]
    public async Task Priority_comes_from_the_label_too_and_leaves_the_queues_sentence_as_posted()
    {
        var placed = Pr(MergeQueueRulesTests.Placed(2) with { HasPriorityLabel = true });
        var said = Pr(SampleMergeQueue.Read("Car 2 express: inspection under way"));

        await Assert.That(MergeQueueState.Of(placed)!.IsPriority).IsTrue();
        await Assert.That(PullRequestPresenter.DescribeQueue(placed, _now)).IsEqualTo("Car 2: inspection under way");
        await Assert.That(MergeQueueState.Of(said)!.IsPriority).IsTrue();
        await Assert.That(PullRequestPresenter.DescribeQueue(said, _now)).IsEqualTo("Car 2 express: inspection under way");

        // The queue page's tooltip says it where the text does not.
        await Assert.That(MergeQueueRules.ToolTip(MergeQueueRules.Entries([placed], null)[0], _now)).EndsWith("Car 2: inspection under way. Priority (label).");
        await Assert.That(MergeQueueRules.ToolTip(MergeQueueRules.Entries([said], null)[0], _now)).EndsWith("Car 2 express: inspection under way.");
    }

    [Test]
    public async Task A_failure_the_profile_does_not_describe_is_shown_as_posted_in_the_queue_or_out_of_it()
    {
        var bare = SampleMergeQueue.Settings with { Statuses = null };
        var failed = Pr(SampleMergeQueue.Read("Derailed", GitStatusState.Failed, bare));

        var queued = MergeQueueState.Of(failed)!;
        await Assert.That((queued.Standing, queued.Tone, queued.Describe(_now))).IsEqualTo((MergeQueueStanding.Waiting, BadgeTone.Failed, "Merge queue: Derailed"));

        var ended = failed with { AutoCompleteSetBy = null };
        var state = MergeQueueState.Of(ended)!;
        await Assert.That((state.Standing, state.IsInQueue, state.BadgeText, state.Describe(_now))).IsEqualTo((MergeQueueStanding.Failed, false, "Queue failed", "Merge queue: Derailed"));
        await Assert.That(PullRequestRules.RowStatus(ended)).IsEqualTo(StatusKind.Failed);
        await Assert.That(MergeQueueState.Of(ended with { State = PullRequestState.Completed })).IsNull();
    }

    [Test]
    public async Task The_pane_line_shows_the_waiting_sentence()
    {
        var pr = Pr(MergeQueueRulesTests.Waiting()) with { AutoCompleteSetBy = "Noor Sample" };

        await Assert.That(PullRequestPresenter.StateLine(pr, _now))
            .IsEqualTo("Auto-complete set by Noor Sample · On the platform, missing: Minimum number of reviewers");
    }

    [Test]
    public async Task The_list_read_keeps_the_priority_label_and_a_read_by_id_without_labels_keeps_the_lists()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var mine = list.Items.Single(p => p.Id == 4821);
        await Assert.That(mine.MergeQueue!.HasPriorityLabel).IsFalse();

        // The by-id answer as Azure DevOps gives it, without labels: the row's value is kept (here, as if the list
        // had said it carries the label).
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/git/pullrequests/4821?", StringComparison.OrdinalIgnoreCase) ? WithoutLabels(body) : body;
        var row = mine with { MergeQueue = mine.MergeQueue with { HasPriorityLabel = true } };
        var kept = await LoadPullRequests.DetailsAsync(fixtures.Connection, row, CancellationToken.None);
        await Assert.That(kept.Snapshot.MergeQueue!.HasPriorityLabel).IsTrue();

        // With labels in the answer, they decide.
        fixtures.Capture.MapBody = null;
        var read = await LoadPullRequests.DetailsAsync(fixtures.Connection, row, CancellationToken.None);
        await Assert.That(read.Snapshot.MergeQueue!.HasPriorityLabel).IsFalse();
    }

    [Test]
    public async Task A_pull_request_opened_by_id_reads_its_labels_so_its_priority_is_known()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/git/pullrequests/4833?", StringComparison.OrdinalIgnoreCase) ? WithoutLabels(body) : body;

        var details = await LoadPullRequests.ByIdAsync(fixtures.Connection, 4833, CancellationToken.None);

        await Assert.That(fixtures.Requests).Contains(r => r.Contains("/pullRequests/4833/labels", StringComparison.Ordinal));
        await Assert.That(details.Snapshot.Tags).IsEquivalentTo(["Reconciliation", "express"]);
        await Assert.That(details.Snapshot.MergeQueue!.HasPriorityLabel).IsTrue();
        await Assert.That(details.Snapshot.MergeQueue.PriorityLabelId).IsEqualTo("5a3c1e00-0000-4000-8000-000000000920");
        await Assert.That(MergeQueueState.Of(details.Snapshot)!.IsPriority).IsTrue();
    }

    [Test]
    public async Task A_status_from_before_it_last_joined_is_not_yet_picked_up_where_the_join_time_is_known()
    {
        var at = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var merging = MergeQueueRulesTests.Placed(1) with { IsSucceeded = true, Since = at };

        var rejoined = MergeQueueState.Of(Pr(merging with { Joined = at.AddMinutes(5) }))!;
        await Assert.That(rejoined.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
        await Assert.That(rejoined.Tone).IsEqualTo(BadgeTone.Neutral);
        await Assert.That(rejoined.Describe(_now)).IsEqualTo("Not yet picked up by the queue. Its last word, 1h ago: Car 1: inspection under way");

        // Joined before the status, or not known: the status counts.
        await Assert.That(MergeQueueState.Of(Pr(merging with { Joined = at.AddMinutes(-5) }))!.Standing).IsEqualTo(MergeQueueStanding.Placed);
        var unknown = MergeQueueState.Of(Pr(merging))!;
        await Assert.That(unknown.Standing).IsEqualTo(MergeQueueStanding.Placed);
        await Assert.That(unknown.Tone).IsEqualTo(BadgeTone.Succeeded);
    }

    [Test]
    [Arguments(PullRequestState.Completed)]
    [Arguments(PullRequestState.Abandoned)]
    public async Task A_closed_pull_request_with_a_removal_status_shows_nothing(PullRequestState state)
    {
        var removed = Pr(MergeQueueRulesTests.Removed()) with { AutoCompleteSetBy = null, State = state };

        await Assert.That(MergeQueueState.Of(removed)).IsNull();
        await Assert.That(PullRequestPresenter.RowBadges(removed, _now).Any(b => b.Text == "Removed from queue")).IsFalse();
        await Assert.That(PullRequestRules.RowStatus(removed)).IsNotEqualTo(StatusKind.Failed);
    }

    [Test]
    public async Task Statuses_that_could_not_be_read_say_it_is_not_known()
    {
        var state = MergeQueueState.Of(Pr(MergeQueueStatus.NotRead))!;

        await Assert.That(state.Standing).IsEqualTo(MergeQueueStanding.NotKnown);
        await Assert.That(state.IsInQueue).IsTrue();
        await Assert.That(state.Describe(_now)).IsEqualTo(MergeQueueState.NotKnownText);
        await Assert.That(state.BadgeText).IsEqualTo("Queue");
    }

    private static string WithoutLabels(string body)
    {
        var pr = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
        pr.Remove("labels");
        return pr.ToJsonString();
    }

    [Test]
    public async Task Set_and_cancel_auto_complete_say_what_they_do_to_the_queue()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;
        var placed = Pr(MergeQueueRulesTests.Placed(2));
        var me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");

        await Assert.That(SetAutoComplete.Create(connection, placed with { AutoCompleteSetBy = null }, me, new(), null).Consequence)
            .EndsWith("It joins the merge queue of orders-api → main. Boarding is always by the last car.");
        await Assert.That(SetAutoComplete.Create(connection, placed with { AutoCompleteSetBy = null, IsDraft = true }, me, new(), null).Consequence)
            .EndsWith("It joins the merge queue once it is published.");
        await Assert.That(CancelAutoComplete.Create(connection, placed, null).Consequence)
            .EndsWith("It leaves the merge queue and loses its place (2nd). Boarding is always by the last car.");
        await Assert.That(CancelAutoComplete.Create(connection, Pr(MergeQueueRulesTests.Waiting()), null).Consequence)
            .EndsWith("It leaves the merge queue. Boarding is always by the last car.");

        // The queue's last word is that it is out already: not said to leave it.
        await Assert.That(CancelAutoComplete.Create(connection, Pr(MergeQueueRulesTests.Removed()), null).Consequence).DoesNotContain("merge queue");
        await Assert.That(CancelAutoComplete.Create(connection, Pr(SampleMergeQueue.Read("No ticket")), null).Consequence).DoesNotContain("merge queue");

        // A profile that does not say how a pull request joins: nothing about the queue is said.
        var unsaid = SampleConnectionFor(connection, ConnectionProfile.None with { MergeQueue = SampleMergeQueue.Settings with { JoinedBy = null } });
        await Assert.That(CancelAutoComplete.Create(unsaid, placed, null).Consequence).DoesNotContain("merge queue");
        await Assert.That(SetAutoComplete.Create(unsaid, placed, me, new(), null).Consequence).DoesNotContain("merge queue");

        var noQueue = SampleConnectionFor(connection, ConnectionProfile.None);
        await Assert.That(CancelAutoComplete.Create(noQueue, placed, null).Consequence).DoesNotContain("merge queue");
        await Assert.That(SetAutoComplete.Create(noQueue, placed, me, new(), null).Consequence).DoesNotContain("merge queue");
    }

    [Test]
    public async Task It_joined_when_auto_complete_was_last_set_else_it_is_not_known()
    {
        var created = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        static DevOpsDeck.AzureDevOps.Dtos.GitPullRequestCommentThread Update(int id, string? type, string? set, DateTimeOffset at) =>
            new(id, DevOpsDeck.AzureDevOps.Dtos.CommentThreadStatus.Unknown, false, [],
                new(type is null ? null : new DevOpsDeck.AzureDevOps.Dtos.ConnectionIdentityProperty(type))
                {
                    CodeReviewAutoCompleteNowSet = set is null ? null
                        : new DevOpsDeck.AzureDevOps.Dtos.ThreadPropertyValue(System.Text.Json.JsonElement.Parse(set)),
                },
                at);

        var set = Update(1, "AutoCompleteUpdate", "1", created.AddDays(1));
        var cancelled = Update(2, "AutoCompleteUpdate", "0", created.AddDays(2));
        var setAgain = Update(3, "autocompleteupdate", "\"1\"", created.AddDays(3));
        var vote = Update(4, "VoteUpdate", "1", created.AddDays(4));

        await Assert.That(MergeQueueJoinTimes.JoinedFrom([set, cancelled, setAgain, vote])).IsEqualTo(created.AddDays(3));
        await Assert.That(MergeQueueJoinTimes.JoinedFrom([set, cancelled])).IsEqualTo(created.AddDays(1));

        // No thread that set it: not known (never the creation date).
        await Assert.That(MergeQueueJoinTimes.JoinedFrom([cancelled, vote])).IsNull();
        await Assert.That(MergeQueueJoinTimes.JoinedFrom([])).IsNull();
    }

    private static DevOpsDeck.App.Shared.Connection.ActiveConnection SampleConnectionFor(DevOpsDeck.App.Shared.Connection.ActiveConnection connection, ConnectionProfile profile) =>
        new(connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId, profile: profile);
}
