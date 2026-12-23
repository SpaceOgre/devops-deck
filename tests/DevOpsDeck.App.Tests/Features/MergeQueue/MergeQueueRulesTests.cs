using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.MergeQueue;

/// <summary>The merge queue page's rules as plain functions: which pull requests, the queues, their order, priority.</summary>
public class MergeQueueRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task Each_repository_and_target_branch_is_a_queue_of_the_pull_requests_with_auto_complete()
    {
        var entries = MergeQueueRules.Entries(
        [
            Pr(1, "orders-api", "main", Placed(2)),
            Pr(2, "orders-api", "main", Placed(1)),
            Pr(3, "billing-web", "main", Placed(1)),
            Pr(4, "orders-api", "release/2026.12", Placed(1)),
            Pr(5, "orders-api", "main", MergeQueueStatus.NoStatus),
            Pr(6, "orders-api", "main", Removed()) with { AutoCompleteSetBy = null },
            Pr(7, "billing-web", "main", null),
            Pr(8, "orders-api", "main", Placed(3)) with { AutoCompleteSetBy = null },
            Pr(9, "orders-api", "main", Placed(4)) with { IsDraft = true },
        ], "express");

        var groups = MergeQueueRules.Groups(entries);

        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["billing-web → main", "orders-api → main", "orders-api → release/2026.12"], CollectionOrdering.Matching);
        await Assert.That(groups[1].Entries.Select(e => e.PullRequest.Id)).IsEquivalentTo([2, 1, 5], CollectionOrdering.Matching);
        await Assert.That(groups[1].Entries[2].Queue.Standing).IsEqualTo(MergeQueueStanding.NotPickedUp);
    }

    [Test]
    public async Task Placed_by_place_then_priority_then_when_they_joined_then_id()
    {
        var early = Pr(1, "r", "main", Waiting() with { Joined = _now.AddHours(-3) });
        var late = Pr(2, "r", "main", Waiting() with { Joined = _now.AddHours(-1) });
        var priority = Pr(3, "r", "main", Waiting() with { Joined = _now.AddMinutes(-5) }) with { Tags = ["express"] };
        var sameTime = Pr(4, "r", "main", Waiting() with { Joined = _now.AddHours(-1) });
        var second = Pr(5, "r", "main", Placed(2));
        var first = Pr(6, "r", "main", Placed(1));

        var order = MergeQueueRules.Order(MergeQueueRules.Entries([late, sameTime, priority, early, second, first], "express"));

        await Assert.That(order.Select(e => e.PullRequest.Id)).IsEquivalentTo([6, 5, 3, 1, 2, 4], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Without_a_join_time_the_creation_date_counts()
    {
        var created = Pr(1, "r", "main", Waiting()) with { CreatedAt = _now.AddDays(-3) };
        var joined = Pr(2, "r", "main", Waiting() with { Joined = _now.AddDays(-2) });

        var order = MergeQueueRules.Order(MergeQueueRules.Entries([joined, created], null));

        await Assert.That(order.Select(e => e.PullRequest.Id)).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        await Assert.That(MergeQueueRules.AgeToolTip(order[0], _now)).Contains("when auto-complete was set is not known");
        await Assert.That(MergeQueueRules.AgeToolTip(order[1], _now)).Contains("Auto-complete was last set 2d ago");
    }

    [Test]
    public async Task Priority_is_the_label_ignoring_case_or_the_queues_own_words()
    {
        var labelled = Pr(1, "r", "main", Placed(1)) with { Tags = ["Backend", "Express"] };
        var said = Pr(2, "r", "main", Placed(2) with { IsPriority = true }) with { Tags = [] };
        var neither = Pr(3, "r", "main", Placed(3)) with { Tags = null };
        var labelRead = Pr(4, "r", "main", Waiting() with { HasPriorityLabel = true }) with { Tags = null };

        var entries = MergeQueueRules.Entries([labelled, said, neither, labelRead], "express");

        await Assert.That(entries[0].HasPriorityLabel).IsTrue();
        await Assert.That(entries[0].IsPriority).IsTrue();
        await Assert.That(entries[1].HasPriorityLabel).IsFalse();
        await Assert.That(entries[1].IsPriority).IsTrue();
        await Assert.That(entries[2].IsPriority).IsFalse();
        await Assert.That(entries[3].HasPriorityLabel).IsTrue();
        await Assert.That(entries[3].IsPriority).IsTrue();
        await Assert.That(MergeQueueRules.Entries([labelled], null)[0].HasPriorityLabel).IsFalse();
    }

    [Test]
    public async Task A_row_says_its_place_the_queues_words_mine_and_its_age_in_the_queue()
    {
        var entry = MergeQueueRules.Entries(
            [Pr(4821, "orders-api", "main", Placed(2) with { Joined = _now.AddHours(-2), Since = _now.AddMinutes(-5) }) with { CreatedByMe = true }],
            null)[0];
        var row = new MergeQueueRowViewModel(4821);

        row.Update(entry, _now);

        await Assert.That(row.Place).IsEqualTo("2nd");
        await Assert.That(row.Activity).IsEqualTo("Inspection under way");
        await Assert.That(row.ActivityTone).IsEqualTo(BadgeTone.Running);
        await Assert.That(row.Status).IsEqualTo(StatusKind.Running);
        await Assert.That(row.IsMine).IsTrue();
        await Assert.That(row.Author).IsEqualTo("You");
        await Assert.That(row.Age).IsEqualTo("2h");
        await Assert.That(row.AgeToolTip).IsEqualTo("Auto-complete was last set 2h ago. The queue's status has said this since 5m ago.");
        await Assert.That(row.TargetNote).IsEqualTo("→ main");
        await Assert.That(row.PullRequest.Snapshot).IsSameReferenceAs(entry.PullRequest);
    }

    [Test]
    public async Task The_dot_follows_the_tone_succeeded_running_waiting()
    {
        var entries = MergeQueueRules.Entries(
        [
            Pr(1, "r", "main", Placed(1) with { IsSucceeded = true }),
            Pr(2, "r", "main", SampleMergeQueue.Read("Car 2: next departure, once main is clear")),
            Pr(3, "r", "main", Waiting()),
            Pr(4, "r", "main", MergeQueueStatus.NoStatus),
        ], null);

        await Assert.That(entries.Select(e => MergeQueueRules.Status(e.Queue))).IsEquivalentTo(
            [StatusKind.Succeeded, StatusKind.Waiting, StatusKind.Waiting, StatusKind.Neutral], CollectionOrdering.Matching);
        await Assert.That(MergeQueueRules.PlaceText(entries[2].Queue)).IsEqualTo("–");
        await Assert.That(MergeQueueRules.Activity(entries[3].Queue)).IsEqualTo(MergeQueueState.NotPickedUpText);
    }

    internal static MergeQueuePlace Placed(int place) => SampleMergeQueue.Read($"Car {place}: inspection under way");

    internal static MergeQueuePlace Waiting() => SampleMergeQueue.Read("On the platform, missing: Minimum number of reviewers");

    internal static MergeQueuePlace Removed() =>
        SampleMergeQueue.Read("Taken off the train: the reason is in its thread", DevOpsDeck.AzureDevOps.Dtos.GitStatusState.Failed);

    /// <summary>An active, published pull request with auto-complete set (so in the queue) and the queue's status.</summary>
    internal static PullRequestSnapshot Pr(int id, string repository, string target, MergeQueuePlace? queue) =>
        new(
            id, PullRequestGroup.AllActive, $"Pull request {id}", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), repository, null,
            "Noor Sample", false, "feature/x", target, _now.AddDays(-1), false, null, [], ReviewState.Waiting, [], CheckState.None,
            null, "Noor Sample", false, queue, string.Empty, null, false, null, null, [], null, null, null, null, null, null, PullRequestState.Active);
}
