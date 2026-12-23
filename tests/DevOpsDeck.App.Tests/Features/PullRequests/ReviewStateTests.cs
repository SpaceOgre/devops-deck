using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using static DevOpsDeck.App.Tests.Features.PullRequests.Dto;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Only blocking reviewer policies make the review wait; every reviewer policy is shown in words.</summary>
public class ReviewStateTests
{
    private static readonly string _author = DefaultFixtures.Me.ToString();

    private static PolicyEvaluationRecord Minimum(PolicyEvaluationStatus status, bool? creatorVoteCounts, int count = 1, bool blocking = true, bool enabled = true) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(2, blocking, enabled, new PolicyTypeRef(PolicyTypes.MinimumReviewers, "Minimum number of reviewers"),
            new PolicySettings(null, null, null, CreatorVoteCounts: creatorVoteCounts, MinimumApproverCount: count)), null, null);

    private static PolicyEvaluationRecord Included(PolicyEvaluationStatus status, bool blocking, string[]? reviewerIds = null, string[]? paths = null) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(6, blocking, true, new PolicyTypeRef(PolicyTypes.RequiredReviewers, "Required reviewers"),
            new PolicySettings(null, null, null, RequiredReviewerIds: reviewerIds, FilenamePatterns: paths)), null, null);

    private const string NoorId = "5a3c1e00-0000-4000-8000-000000000011";
    private const string TeamId = "5a3c1e00-0000-4000-8000-000000000901";

    private static IdentityRefWithVote Named(string id, string name, int vote, bool required = false, bool group = false) =>
        new(id, name, null, vote, required, group, HasDeclined: false);

    // The author approved their own pull request; three optional reviewers, added automatically, have not voted.
    private static IdentityRefWithVote[] AuthorApprovedWithOptionalReviewers() =>
        [Reviewer(10, id: _author), Reviewer(0), Reviewer(0), Reviewer(0)];

    [Test]
    public async Task The_author_s_approval_that_counts_with_optional_reviewers_added_automatically_is_approved()
    {
        var evaluations = new[] { Minimum(PolicyEvaluationStatus.Approved, creatorVoteCounts: true), Included(PolicyEvaluationStatus.Queued, blocking: false) };

        var (state, waitingFor) = PullRequestRules.ReviewWait(AuthorApprovedWithOptionalReviewers(), evaluations);

        await Assert.That(state).IsEqualTo(ReviewState.Approved);
        await Assert.That(waitingFor).IsNull();
    }

    [Test]
    public async Task The_same_where_the_author_s_vote_does_not_count_waits_for_the_minimum_reviewer_policy()
    {
        // The minimum-reviewer policy has not passed: the author's own approval does not count toward it.
        var evaluations = new[] { Minimum(PolicyEvaluationStatus.Rejected, creatorVoteCounts: false), Included(PolicyEvaluationStatus.Queued, blocking: false) };

        var (state, waitingFor) = PullRequestRules.ReviewWait(AuthorApprovedWithOptionalReviewers(), evaluations);

        await Assert.That(state).IsEqualTo(ReviewState.Waiting);
        await Assert.That(waitingFor).IsEqualTo("at least 1 approval (the author's own does not count)");
    }

    [Test]
    public async Task A_blocking_reviewer_policy_that_has_not_passed_waits_and_is_named()
    {
        var evaluations = new[] { Minimum(PolicyEvaluationStatus.Approved, true), Included(PolicyEvaluationStatus.Queued, blocking: true) };

        var (state, waitingFor) = PullRequestRules.ReviewWait([Reviewer(10)], evaluations);

        await Assert.That(state).IsEqualTo(ReviewState.Waiting);
        await Assert.That(waitingFor).IsEqualTo("required reviewers added automatically");
    }

    [Test]
    public async Task A_non_blocking_minimum_reviewer_policy_never_makes_it_wait()
    {
        var evaluations = new[] { Minimum(PolicyEvaluationStatus.Rejected, true, count: 2, blocking: false) };

        await Assert.That(PullRequestRules.Review([Reviewer(10)], evaluations)).IsEqualTo(ReviewState.Approved);
    }

    [Test]
    public async Task Only_non_blocking_policies_and_no_approval_waits_for_an_approval()
    {
        var (state, waitingFor) = PullRequestRules.ReviewWait([Reviewer(0), Reviewer(0)], [Included(PolicyEvaluationStatus.Queued, blocking: false)]);

        await Assert.That(state).IsEqualTo(ReviewState.Waiting);
        await Assert.That(waitingFor).IsEqualTo("an approval");
    }

    [Test]
    public async Task With_no_reviewer_policy_any_approval_the_author_s_too_is_approved()
    {
        await Assert.That(PullRequestRules.Review([Reviewer(10, id: _author), Reviewer(0)], [])).IsEqualTo(ReviewState.Approved);
        await Assert.That(PullRequestRules.Review([Reviewer(5)], null)).IsEqualTo(ReviewState.Approved);
    }

    [Test]
    public async Task A_required_reviewer_without_a_vote_waits_and_is_named()
    {
        var noor = new IdentityRefWithVote(null, "Noor Sample", null, 0, IsRequired: true, IsContainer: false, HasDeclined: false);

        var (state, waitingFor) = PullRequestRules.ReviewWait([Reviewer(10), noor], [Minimum(PolicyEvaluationStatus.Approved, true)]);
        var (_, withPolicy) = PullRequestRules.ReviewWait([Reviewer(0), noor], [Minimum(PolicyEvaluationStatus.Rejected, true)]);
        var (_, three) = PullRequestRules.ReviewWait(
            [Reviewer(0), noor, Named(TeamId, "Orders team", 0, required: true, group: true)], [Minimum(PolicyEvaluationStatus.Rejected, true, count: 2)]);

        await Assert.That(state).IsEqualTo(ReviewState.Waiting);
        await Assert.That(waitingFor).IsEqualTo("Noor Sample (required reviewer)");

        // Lower case inside the sentence, "and" before the last part; a person's name keeps its capitals.
        await Assert.That(withPolicy).IsEqualTo("Noor Sample (required reviewer) and at least 1 approval");
        await Assert.That(three).IsEqualTo("Noor Sample (required reviewer), Orders team (required reviewer) and at least 2 approvals");
    }

    [Test]
    [Arguments(-10)]
    [Arguments(-5)]
    public async Task A_rejection_or_wait_for_author_is_changes_requested_whatever_the_policies(int vote)
    {
        var evaluations = new[] { Minimum(PolicyEvaluationStatus.Approved, true), Included(PolicyEvaluationStatus.Approved, blocking: true) };

        await Assert.That(PullRequestRules.Review([Reviewer(10), Reviewer(vote)], evaluations)).IsEqualTo(ReviewState.ChangesRequested);
    }

    [Test]
    public async Task Every_reviewer_policy_that_applies_is_a_line_in_words()
    {
        var evaluations = new[]
        {
            Minimum(PolicyEvaluationStatus.Approved, true),
            Minimum(PolicyEvaluationStatus.Rejected, false, count: 2),
            Included(PolicyEvaluationStatus.Queued, blocking: false),
            Included(PolicyEvaluationStatus.Approved, blocking: true),
            Included(PolicyEvaluationStatus.NotApplicable, blocking: true),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved, "CI"),
        };
        var pr = Snapshot.Sample() with { ReviewerPolicies = PullRequestRules.ReviewerPolicies(evaluations, []) };

        await Assert.That(PullRequestPresenter.ReviewerPolicies(pr).Select(r => (r.Name, r.Status, r.Metadata))).IsEquivalentTo(
            [
                ("At least 1 approval", StatusKind.Succeeded, "passed · required"),
                ("At least 2 approvals (the author's own does not count)", StatusKind.Waiting, "waiting · required"),
                ("Optional reviewers added automatically", StatusKind.Waiting, "waiting · optional"),
                ("Required reviewers added automatically", StatusKind.Succeeded, "passed · required"),
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_waiting_badge_says_what_it_waits_for()
    {
        var waiting = Snapshot.Sample() with { ReviewState = ReviewState.Waiting, ReviewWaitingFor = "at least 2 approvals" };

        await Assert.That(PullRequestPresenter.SummaryBadges(waiting).Single(b => b.Text == "Waiting for reviews").ToolTip)
            .IsEqualTo("Waiting for at least 2 approvals");
        await Assert.That(PullRequestPresenter.WaitingForText(waiting with { ReviewState = ReviewState.Approved })).IsNull();
    }

    [Test]
    public async Task The_fixture_s_own_pull_request_approved_by_its_author_with_optional_reviewers_reads_approved()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var pr = list.Items.Single(p => p.Id == 4817);

        // !4817: Alex Example (the author) approved, Ivo, Sam and Noor were added automatically as optional reviewers and
        // have not voted; the minimum-reviewer policy counts the author's vote.
        await Assert.That(pr.ReviewState).IsEqualTo(ReviewState.Approved);
        await Assert.That(pr.ReviewWaitingFor).IsNull();
        await Assert.That(pr.ReviewerPolicies!.Select(p => (p.Name, p.State, p.IsBlocking))).IsEquivalentTo(
            [("Optional reviewers added automatically: Ivo Sample, Sam Sample, Noor Sample", CheckState.Waiting, false), ("At least 1 approval", CheckState.Succeeded, true)],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(pr.Checks.Select(c => c.Name).Any(n => n.StartsWith("Optional reviewers", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Without_the_policies_read_a_row_says_nothing_of_what_it_waits_for()
    {
        // A row whose details were not read: the state rests on the votes, and "an approval" could turn into approved.
        var (noVotes, noVotesFor) = PullRequestRules.ReviewWait([Reviewer(0), Reviewer(0)], null);
        var (required, requiredFor) = PullRequestRules.ReviewWait([Reviewer(10), Named(NoorId, "Noor Sample", 0, required: true)], null);

        await Assert.That(noVotes).IsEqualTo(ReviewState.Waiting);
        await Assert.That(noVotesFor).IsNull();
        await Assert.That(required).IsEqualTo(ReviewState.Waiting);
        await Assert.That(requiredFor).IsNull();

        // Read, with no policies at all: now it is known.
        await Assert.That(PullRequestRules.ReviewWait([Reviewer(0)], []).WaitingFor).IsEqualTo("an approval");
    }

    [Test]
    public async Task Two_policies_of_one_type_are_told_apart_by_who_they_add_or_a_number()
    {
        var reviewers = new[] { Named(NoorId, "Noor Sample", 0), Named(TeamId, "Orders team", 0, group: true) };
        var byPeople = new[]
        {
            Included(PolicyEvaluationStatus.Queued, blocking: true, reviewerIds: [NoorId]),
            Included(PolicyEvaluationStatus.Queued, blocking: true, reviewerIds: [TeamId], paths: ["/src/Orders/*"]),
        };
        var alike = new[]
        {
            Included(PolicyEvaluationStatus.Queued, blocking: true, reviewerIds: ["5a3c1e00-0000-4000-8000-000000000777", "not-a-guid"]),
            Included(PolicyEvaluationStatus.Approved, blocking: true, reviewerIds: ["5a3c1e00-0000-4000-8000-000000000778"]),
            Minimum(PolicyEvaluationStatus.Rejected, true, count: 2),
            Minimum(PolicyEvaluationStatus.Approved, true, count: 2),
        };

        var named = PullRequestRules.ReviewerPolicies(byPeople, reviewers).Select(p => p.Name);
        var numbered = PullRequestRules.ReviewerPolicies(alike, reviewers).Select(p => p.Name);
        var (_, waitingFor) = PullRequestRules.ReviewWait(reviewers, byPeople);

        await Assert.That(named).IsEquivalentTo(
            ["Required reviewers added automatically: Noor Sample", "Required reviewers added automatically for /src/Orders/*: Orders team"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(numbered).IsEquivalentTo(
            [
                "Required reviewers added automatically (1 reviewer) (1 of 2)",
                "Required reviewers added automatically (1 reviewer) (2 of 2)",
                "At least 2 approvals (1 of 2)",
                "At least 2 approvals (2 of 2)",
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(waitingFor).IsEqualTo(
            "required reviewers added automatically: Noor Sample and required reviewers added automatically for /src/Orders/*: Orders team");
    }

    [Test]
    public async Task Not_applicable_and_disabled_policies_count_for_nothing_whatever_the_votes()
    {
        var ignored = new[]
        {
            Minimum(PolicyEvaluationStatus.NotApplicable, true, count: 3),
            Minimum(PolicyEvaluationStatus.Rejected, true, count: 2, enabled: false),
            Included(PolicyEvaluationStatus.NotApplicable, blocking: true, reviewerIds: [NoorId]),
        };

        await Assert.That(PullRequestRules.ReviewWait([Reviewer(10)], ignored)).IsEqualTo((ReviewState.Approved, (string?)null));
        await Assert.That(PullRequestRules.ReviewWait([Reviewer(0)], ignored)).IsEqualTo((ReviewState.Waiting, (string?)"an approval"));
        await Assert.That(PullRequestRules.ReviewWait([Reviewer(-10)], ignored).State).IsEqualTo(ReviewState.ChangesRequested);
        await Assert.That(PullRequestRules.ReviewerPolicies(ignored, [])).IsEmpty();
    }

    [Test]
    public async Task A_group_as_reviewer_counts_its_vote_and_waits_by_name_when_required()
    {
        var team = Named(TeamId, "Orders team", 0, required: true, group: true);

        await Assert.That(PullRequestRules.ReviewWait([Reviewer(10), team], [])).IsEqualTo((ReviewState.Waiting, (string?)"Orders team (required reviewer)"));
        await Assert.That(PullRequestRules.ReviewWait([team with { Vote = 10 }], []).State).IsEqualTo(ReviewState.Approved);
        await Assert.That(PullRequestRules.ReviewWait([Reviewer(10), team with { Vote = -5 }], []).State).IsEqualTo(ReviewState.ChangesRequested);

        // A required-reviewers policy adding the group names it, beside the person's own vote.
        var policy = Included(PolicyEvaluationStatus.Queued, blocking: true, reviewerIds: [TeamId]);
        await Assert.That(PullRequestRules.ReviewWait([Reviewer(10), team with { IsRequired = false }], [policy]).WaitingFor)
            .IsEqualTo("required reviewers added automatically: Orders team");
    }
}
