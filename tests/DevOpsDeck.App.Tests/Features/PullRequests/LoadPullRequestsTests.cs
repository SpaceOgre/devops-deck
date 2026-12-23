using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>The two queries against the default fixtures, which hold a pull request in every state.</summary>
public class LoadPullRequestsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task Created_by_me_maps_every_state()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);

        await Assert.That(list.Items.Select(p => p.Id)).IsEquivalentTo([4821, 4817, 4809, 4802], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(list.Items.All(p => p.Group == PullRequestGroup.CreatedByMe && p.CreatedByMe && p.DetailsLoaded)).IsTrue();

        var running = list.Items.Single(p => p.Id == 4821);
        await Assert.That(running.ChecksSummary).IsEqualTo(CheckState.Running);
        await Assert.That(running.UnresolvedComments).IsEqualTo(11);
        await Assert.That(running.AutoCompleteSetBy).IsEqualTo("Alex Example");
        await Assert.That(running.MergeQueue).IsEqualTo(new MergeQueuePlace(2, "cleared on main 3f9c2ab, follows !4840", false)
        {
            Sentence = "Car 2: cleared on main 3f9c2ab, follows !4840",
            Since = new DateTimeOffset(2026, 12, 14, 9, 16, 0, TimeSpan.Zero),
            RunUrl = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9214",
            HasPriorityLabel = false,
        });
        await Assert.That(running.MayBeTruncated).IsTrue();

        var approved = list.Items.Single(p => p.Id == 4817);
        await Assert.That(approved.ReviewState).IsEqualTo(ReviewState.Approved);
        await Assert.That(approved.ChecksSummary).IsEqualTo(CheckState.Succeeded);
        await Assert.That(approved.SourceBranch).IsEqualTo("feature/decimal-totals");

        var failing = list.Items.Single(p => p.Id == 4809);
        await Assert.That(failing.ChecksSummary).IsEqualTo(CheckState.Failed);
        await Assert.That(failing.HasConflicts).IsTrue();
        await Assert.That(failing.ReviewState).IsEqualTo(ReviewState.ChangesRequested);
        await Assert.That(failing.UnresolvedComments).IsEqualTo(1);

        var draft = list.Items.Single(p => p.Id == 4802);
        await Assert.That(draft.IsDraft).IsTrue();
        await Assert.That(draft.ChecksSummary).IsEqualTo(CheckState.None);
    }

    [Test]
    public async Task Reviewing_splits_needs_my_review_from_drafts_and_voted_ones()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);

        var groups = list.Items.ToDictionary(p => p.Id, p => p.Group);
        await Assert.That(groups[4830]).IsEqualTo(PullRequestGroup.NeedsMyReview);
        await Assert.That(groups[4826]).IsEqualTo(PullRequestGroup.NeedsMyReview);
        await Assert.That(groups[4833]).IsEqualTo(PullRequestGroup.NeedsMyReview);
        var crowded = list.Items.Single(p => p.Id == 4833);
        await Assert.That(crowded.HasConflicts).IsTrue();
        await Assert.That(crowded.ReviewState).IsEqualTo(ReviewState.ChangesRequested);
        await Assert.That(crowded.UnresolvedComments).IsEqualTo(2);
        await Assert.That(groups[4824]).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(groups[4819]).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(list.Items.Single(p => p.Id == 4819).MyVote).IsEqualTo(10);
        await Assert.That(list.Items.Single(p => p.Id == 4826).ReviewState).IsEqualTo(ReviewState.ChangesRequested);
        await Assert.That(list.Items.Single(p => p.Id == 4826).UnresolvedComments).IsEqualTo(3);
        await Assert.That(list.Items.Single(p => p.Id == 4830).ChecksSummary).IsEqualTo(CheckState.Waiting);
    }

    [Test]
    public async Task The_merge_strategy_policy_is_neither_a_check_nor_in_the_summary()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);

        // !4817: builds passed, the merge strategy policy evaluates as rejected (as on an open pull request).
        var pr = list.Items.Single(p => p.Id == 4817);
        await Assert.That(pr.ChecksSummary).IsEqualTo(CheckState.Succeeded);
        await Assert.That(pr.Checks.Select(c => c.Name)).DoesNotContain("Require a merge strategy");
        await Assert.That(pr.MergePolicy).IsEqualTo(new MergeStrategyPolicy(true, false, false, false));
    }

    [Test]
    public async Task A_status_policy_without_a_display_name_is_named_by_its_genre_and_name()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);

        var pr = list.Items.Single(p => p.Id == 4817);
        await Assert.That(pr.Checks.Where(c => c.Name == "sonar/quality-gate").Select(c => (c.State, c.Detail)))
            .IsEquivalentTo([(CheckState.Succeeded, (string?)"required")]);
        await Assert.That(pr.Checks.Select(c => c.Name)).DoesNotContain("Status");
    }

    [Test]
    public async Task The_merge_queues_status_policy_is_not_a_check_when_the_connection_has_a_merge_queue()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);

        // !4826: builds passed, the required release-train/position status policy is still waiting, and the optional
        // work item linking policy failed (it does not make the summary failed).
        var pr = list.Items.Single(p => p.Id == 4826);
        await Assert.That(pr.Checks.Select(c => c.Name)).IsEquivalentTo(["orders-api CI", "Work item linking", "API contract review", "Documentation preview"]);
        await Assert.That(pr.ChecksSummary).IsEqualTo(CheckState.Succeeded);
        await Assert.That(PullRequestRules.OptionalFailed(pr.Checks).Select(c => c.Name)).IsEquivalentTo(["Work item linking"]);
        await Assert.That(PullRequestPresenter.ChecksBadge(pr).Text).IsEqualTo("Checks passed · 1 optional failed");
    }

    [Test]
    public async Task Without_a_merge_queue_the_queues_status_policy_is_a_normal_check()
    {
        using var fixtures = new DefaultFixtures(withMergeQueue: false);

        var list = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);

        var pr = list.Items.Single(p => p.Id == 4826);
        await Assert.That(pr.Checks.Select(c => (c.Name, c.State)))
            .IsEquivalentTo(
                [("orders-api CI", CheckState.Succeeded), ("release-train/position", CheckState.Waiting), ("Work item linking", CheckState.Failed),
                    ("API contract review", CheckState.Running), ("Documentation preview", CheckState.Waiting)],
                TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(pr.ChecksSummary).IsEqualTo(CheckState.Waiting);
    }

    [Test]
    public async Task A_waiting_queue_status_shows_as_posted()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);

        // !4817: the queue's waiting form, with no place.
        var pr = list.Items.Single(p => p.Id == 4817);
        var at = new DateTimeOffset(2026, 12, 14, 9, 10, 0, TimeSpan.Zero);
        await Assert.That(pr.MergeQueue).IsEqualTo(
            new MergeQueuePlace(null, "missing: Minimum number of reviewers, Comment requirements", false)
            {
                Sentence = "On the platform, missing: Minimum number of reviewers, Comment requirements",
                Since = at,
                RunUrl = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9211",
                HasPriorityLabel = false,
            });
        await Assert.That(PullRequestPresenter.DescribeQueue(pr, _now)).IsEqualTo("On the platform, missing: Minimum number of reviewers, Comment requirements");
    }

    [Test]
    public async Task Details_load_only_for_shown_rows_and_once_per_pull_request()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);

        var requests = fixtures.Requests;
        await Assert.That(requests.Count(r => r.Contains("/_apis/git/pullrequests?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(requests.Count(r => r.Contains("/4830/threads", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(requests.Count(r => r.Contains("/4830/statuses", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(requests.Count(r => r.Contains("policy/evaluations", StringComparison.Ordinal) && r.Contains("4830&", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(requests.Any(r => r.Contains("4824", StringComparison.Ordinal) || r.Contains("4819", StringComparison.Ordinal))).IsFalse();
        await Assert.That(requests).Count().IsEqualTo(1 + (3 * 3));
        var other = list.Items.Single(p => p.Id == 4824);
        await Assert.That(other.DetailsLoaded).IsFalse();
        await Assert.That(other.UnresolvedComments).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_lists_ask_for_active_pull_requests_by_me_and_for_me()
    {
        using var fixtures = new DefaultFixtures();

        await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);

        var lists = fixtures.Requests.Where(r => r.Contains("_apis/git/pullrequests?", StringComparison.Ordinal)).ToList();
        await Assert.That(lists[0]).Contains($"searchCriteria.creatorId={DefaultFixtures.Me}");
        await Assert.That(lists[1]).Contains($"searchCriteria.reviewerId={DefaultFixtures.Me}");
        await Assert.That(lists.All(r => r.Contains("searchCriteria.status=active", StringComparison.Ordinal))).IsTrue();
    }
}
