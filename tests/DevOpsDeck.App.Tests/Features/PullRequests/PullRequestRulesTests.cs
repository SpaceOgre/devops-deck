using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using static DevOpsDeck.App.Tests.Features.PullRequests.Dto;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class PullRequestRulesTests
{
    private static readonly Guid _me = DefaultFixtures.Me;

    [Test]
    public async Task No_votes_and_no_policies_wait_for_reviews()
    {
        await Assert.That(PullRequestRules.Review([Reviewer(0)], null)).IsEqualTo(ReviewState.Waiting);
    }

    [Test]
    public async Task Any_rejection_or_wait_for_author_requests_changes_even_with_approvals()
    {
        await Assert.That(PullRequestRules.Review([Reviewer(10), Reviewer(-10)], null)).IsEqualTo(ReviewState.ChangesRequested);
        await Assert.That(PullRequestRules.Review([Reviewer(10), Reviewer(-5)], null)).IsEqualTo(ReviewState.ChangesRequested);
    }

    [Test]
    public async Task A_declined_reviewer_does_not_count()
    {
        await Assert.That(PullRequestRules.Review([Reviewer(10), Reviewer(-10, declined: true)], null)).IsEqualTo(ReviewState.Approved);
    }

    [Test]
    public async Task A_required_reviewer_without_a_vote_keeps_it_waiting()
    {
        await Assert.That(PullRequestRules.Review([Reviewer(10), Reviewer(0, required: true)], null)).IsEqualTo(ReviewState.Waiting);
    }

    [Test]
    public async Task A_reviewer_policy_that_has_not_passed_keeps_it_waiting()
    {
        var evaluations = new[] { Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.Rejected) };

        await Assert.That(PullRequestRules.Review([Reviewer(5)], evaluations)).IsEqualTo(ReviewState.Waiting);
    }

    [Test]
    public async Task A_passed_reviewer_policy_approves_and_a_disabled_or_inapplicable_one_is_ignored()
    {
        await Assert.That(PullRequestRules.Review([], [Policy(PolicyTypes.RequiredReviewers, PolicyEvaluationStatus.Approved)]))
            .IsEqualTo(ReviewState.Approved);
        await Assert.That(PullRequestRules.Review([Reviewer(10)], [Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.Rejected, enabled: false)]))
            .IsEqualTo(ReviewState.Approved);
        await Assert.That(PullRequestRules.Review([Reviewer(10)], [Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.NotApplicable)]))
            .IsEqualTo(ReviewState.Approved);
    }

    [Test]
    public async Task Checks_list_build_and_other_policies_but_not_review_or_comment_policies()
    {
        var evaluations = new[]
        {
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Running, "orders-api CI"),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved, blocking: false),
            Policy(PolicyTypes.MinimumReviewers, PolicyEvaluationStatus.Rejected),
            Policy(PolicyTypes.CommentRequirements, PolicyEvaluationStatus.Rejected),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Rejected, "not applicable", enabled: false),
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.NotApplicable, "skipped"),
        };

        var checks = PullRequestRules.Checks(evaluations, [], null);

        await Assert.That(checks.Select(c => (c.Name, c.State, c.Detail))).IsEquivalentTo(
            [("orders-api CI", CheckState.Running, (string?)"required"), ("Type 0609", CheckState.Succeeded, (string?)"optional")],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(PolicyEvaluationStatus.Queued, CheckState.Waiting)]
    [Arguments(PolicyEvaluationStatus.Running, CheckState.Running)]
    [Arguments(PolicyEvaluationStatus.Approved, CheckState.Succeeded)]
    [Arguments(PolicyEvaluationStatus.Rejected, CheckState.Failed)]
    [Arguments(PolicyEvaluationStatus.Broken, CheckState.Failed)]
    public async Task Policy_states_map_to_check_states(PolicyEvaluationStatus status, CheckState expected)
    {
        var checks = PullRequestRules.Checks([Policy(PolicyTypes.Build, status, "CI")], [], null);

        await Assert.That(checks.Single().State).IsEqualTo(expected);
    }

    [Test]
    public async Task Statuses_count_once_per_context_by_their_latest_post()
    {
        var statuses = new[]
        {
            Status(1, "security", "scan", GitStatusState.Pending),
            Status(4, "security", "scan", GitStatusState.Failed, "2 findings"),
            Status(2, "docs", "lint", GitStatusState.Succeeded),
            Status(3, "docs", "preview", GitStatusState.NotApplicable),
            Status(5, "docs", "spell", GitStatusState.NotSet),
        };

        var checks = PullRequestRules.Checks([], statuses, null);

        await Assert.That(checks.Select(c => (c.Name, c.State, c.Detail))).IsEquivalentTo(
            [("docs/lint", CheckState.Succeeded, (string?)"optional"), ("security/scan", CheckState.Failed, (string?)"optional · 2 findings")],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(checks.All(c => !c.IsBlocking)).IsTrue();
    }

    [Test]
    public async Task A_policy_is_blocking_as_configured()
    {
        var checks = PullRequestRules.Checks(
            [Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved, "CI"), Policy(PolicyTypes.Build, PolicyEvaluationStatus.Rejected, "Linking", blocking: false)], [], null);

        await Assert.That(checks.Select(c => (c.Name, c.IsBlocking, c.Detail))).IsEquivalentTo(
            [("CI", true, (string?)"required"), ("Linking", false, (string?)"optional")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task An_optional_failure_with_required_checks_passed_is_succeeded()
    {
        CheckSnapshot[] checks = [Check("CI", CheckState.Succeeded), Check("Work item linking", CheckState.Failed, blocking: false)];

        await Assert.That(PullRequestRules.ChecksSummary(checks)).IsEqualTo(CheckState.Succeeded);
        await Assert.That(PullRequestRules.OptionalFailed(checks).Select(c => c.Name)).IsEquivalentTo(["Work item linking"]);
    }

    [Test]
    public async Task A_required_failure_is_failed()
    {
        await Assert.That(PullRequestRules.ChecksSummary([Check("CI", CheckState.Failed), Check("Lint", CheckState.Succeeded, blocking: false)]))
            .IsEqualTo(CheckState.Failed);
    }

    [Test]
    public async Task An_optional_check_running_does_not_make_it_running()
    {
        await Assert.That(PullRequestRules.ChecksSummary([Check("CI", CheckState.Succeeded), Check("Lint", CheckState.Running, blocking: false)]))
            .IsEqualTo(CheckState.Succeeded);
    }

    [Test]
    public async Task With_only_optional_checks_a_failure_is_a_warning()
    {
        await Assert.That(PullRequestRules.ChecksSummary([Check("Lint", CheckState.Failed, blocking: false), Check("Docs", CheckState.Succeeded, blocking: false)]))
            .IsEqualTo(CheckState.Waiting);
        await Assert.That(PullRequestRules.ChecksSummary([Check("Lint", CheckState.Running, blocking: false)])).IsEqualTo(CheckState.Running);
        await Assert.That(PullRequestRules.ChecksSummary([])).IsEqualTo(CheckState.None);
    }

    [Test]
    public async Task A_failed_merge_queue_status_makes_the_row_dot_failed()
    {
        var removed = new MergeQueuePlace(null, "Taken off the train: the reason is in its thread", false, IsAsWritten: true, IsFailed: true)
        {
            Kind = MergeQueueStatusKind.Removed,
        };
        var pr = Snapshot.Sample() with { ChecksSummary = CheckState.Succeeded, MergeQueue = removed };

        await Assert.That(PullRequestRules.RowStatus(pr)).IsEqualTo(StatusKind.Failed);

        // Auto-complete set again after a removal: it is back in the queue, not yet picked up, not failed.
        await Assert.That(PullRequestRules.RowStatus(pr with { AutoCompleteSetBy = "Noor Sample" })).IsEqualTo(StatusKind.Succeeded);
    }

    private static CheckSnapshot Check(string name, CheckState state, bool blocking = true) =>
        new(name, state, blocking ? "required" : "optional", blocking);

    [Test]
    public async Task A_status_policy_covers_its_context_and_the_merge_queue_status_is_not_a_check()
    {
        var evaluations = new[] { Policy(PolicyTypes.Status, PolicyEvaluationStatus.Queued, "Security scan", statusGenre: "security", statusName: "scan") };
        var statuses = new[]
        {
            Status(1, "security", "scan", GitStatusState.Pending),
            Status(2, "release-train", "position", GitStatusState.Pending, "Car 2: validating"),
        };

        var checks = PullRequestRules.Checks(evaluations, statuses, "release-train/position");

        await Assert.That(checks.Select(c => c.Name)).IsEquivalentTo(["Security scan"]);
    }

    [Test]
    public async Task A_status_policy_is_named_by_its_display_name_else_its_genre_and_name()
    {
        var evaluations = new[]
        {
            Policy(PolicyTypes.Status, PolicyEvaluationStatus.Approved, statusGenre: "sonar", statusName: "quality-gate"),
            Policy(PolicyTypes.Status, PolicyEvaluationStatus.Queued, statusName: "license-check"),
            Policy(PolicyTypes.Status, PolicyEvaluationStatus.Queued, "Security scan", statusGenre: "security", statusName: "scan"),
            Policy(PolicyTypes.Status, PolicyEvaluationStatus.Queued),
        };

        var checks = PullRequestRules.Checks(evaluations, [], null);

        await Assert.That(checks.Select(c => c.Name)).IsEquivalentTo(
            ["sonar/quality-gate", "license-check", "Security scan", "Type cbdc"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_merge_queues_status_policy_is_left_out_only_with_a_merge_queue_context()
    {
        var evaluations = new[]
        {
            Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved, "CI"),
            Policy(PolicyTypes.Status, PolicyEvaluationStatus.Queued, statusGenre: "Release-Train", statusName: "Position"),
        };

        var withQueue = PullRequestRules.Checks(evaluations, [], "release-train/position");
        var withoutQueue = PullRequestRules.Checks(evaluations, [], null);

        await Assert.That(withQueue.Select(c => c.Name)).IsEquivalentTo(["CI"]);
        await Assert.That(PullRequestRules.Summarize(withQueue.Select(c => c.State))).IsEqualTo(CheckState.Succeeded);
        await Assert.That(withoutQueue.Select(c => (c.Name, c.State))).IsEquivalentTo(
            [("CI", CheckState.Succeeded), ("Release-Train/Position", CheckState.Waiting)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_summary_is_the_worst_check()
    {
        await Assert.That(PullRequestRules.Summarize([])).IsEqualTo(CheckState.None);
        await Assert.That(PullRequestRules.Summarize([CheckState.Succeeded, CheckState.Waiting])).IsEqualTo(CheckState.Waiting);
        await Assert.That(PullRequestRules.Summarize([CheckState.Succeeded, CheckState.Running, CheckState.Waiting])).IsEqualTo(CheckState.Running);
        await Assert.That(PullRequestRules.Summarize([CheckState.Failed, CheckState.Running])).IsEqualTo(CheckState.Failed);
    }

    [Test]
    public async Task Unresolved_comments_are_active_or_pending_threads_written_by_people()
    {
        var threads = new[]
        {
            Thread(CommentThreadStatus.Active),
            Thread(CommentThreadStatus.Pending),
            Thread(CommentThreadStatus.Fixed),
            Thread(CommentThreadStatus.Closed),
            Thread(CommentThreadStatus.Active, deleted: true),
            Thread(CommentThreadStatus.Active, type: CommentType.System),
            Thread(CommentThreadStatus.Active, threadType: "VoteUpdate"),
            Thread(CommentThreadStatus.Unknown),
        };

        await Assert.That(PullRequestRules.UnresolvedComments(threads)).IsEqualTo(2);
    }

    [Test]
    public async Task A_pull_request_I_review_needs_my_review_until_I_vote_and_drafts_go_to_other()
    {
        await Assert.That(PullRequestRules.ReviewGroup(false, [Reviewer(0, id: MeId)], _me)).IsEqualTo(PullRequestGroup.NeedsMyReview);
        await Assert.That(PullRequestRules.ReviewGroup(false, [Reviewer(10, group: true)], _me)).IsEqualTo(PullRequestGroup.NeedsMyReview);
        await Assert.That(PullRequestRules.ReviewGroup(false, [Reviewer(-5, id: MeId)], _me)).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(PullRequestRules.ReviewGroup(false, [Reviewer(0, id: MeId, declined: true)], _me)).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(PullRequestRules.ReviewGroup(true, [Reviewer(0, id: MeId)], _me)).IsEqualTo(PullRequestGroup.Other);
    }

    [Test]
    public async Task My_vote_is_read_by_id_and_null_when_I_am_not_named()
    {
        await Assert.That(PullRequestRules.MyVote([Reviewer(5, id: MeId.ToUpperInvariant()), Reviewer(10)], _me)).IsEqualTo(5);
        await Assert.That(PullRequestRules.MyVote([Reviewer(10)], _me)).IsNull();
    }

    [Test]
    [Arguments(10, "Approved")]
    [Arguments(5, "Approved with suggestions")]
    [Arguments(0, "No vote")]
    [Arguments(-5, "Waiting for author")]
    [Arguments(-10, "Rejected")]
    public async Task Votes_have_words(int vote, string expected)
    {
        await Assert.That(PullRequestRules.DescribeVote(vote)).IsEqualTo(expected);
    }

    [Test]
    public async Task Branch_names_drop_refs_heads()
    {
        await Assert.That(PullRequestRules.BranchName("refs/heads/feature/x")).IsEqualTo("feature/x");
        await Assert.That(PullRequestRules.BranchName("refs/tags/v1")).IsEqualTo("refs/tags/v1");
        await Assert.That(PullRequestRules.BranchName(null)).IsEmpty();
    }

    [Test]
    public async Task The_row_dot_is_neutral_for_a_draft_failed_for_a_conflict_else_the_checks()
    {
        var pr = Snapshot.Sample();

        await Assert.That(PullRequestRules.RowStatus(pr with { ChecksSummary = CheckState.Running })).IsEqualTo(StatusKind.Running);
        await Assert.That(PullRequestRules.RowStatus(pr with { ChecksSummary = CheckState.Running, HasConflicts = true })).IsEqualTo(StatusKind.Failed);
        await Assert.That(PullRequestRules.RowStatus(pr with { ChecksSummary = CheckState.Failed, IsDraft = true })).IsEqualTo(StatusKind.Neutral);
        await Assert.That(PullRequestRules.RowStatus(pr with { ChecksSummary = CheckState.None })).IsEqualTo(StatusKind.Neutral);
    }

    [Test]
    public async Task The_creators_vote_counts_as_the_minimum_reviewer_policy_says()
    {
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(false)])).IsFalse();
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(true)])).IsTrue();
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(true), MinimumReviewers(false)])).IsFalse();
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(null)])).IsNull();
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(false, enabled: false)])).IsNull();
        await Assert.That(PullRequestRules.CreatorVoteCounts([MinimumReviewers(false, status: PolicyEvaluationStatus.NotApplicable)])).IsNull();
        await Assert.That(PullRequestRules.CreatorVoteCounts([Policy(PolicyTypes.Build, PolicyEvaluationStatus.Approved)])).IsNull();
    }
}
