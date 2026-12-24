using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Small builders for the Azure DevOps shapes the rules read (invented values).</summary>
internal static class Dto
{
    public static readonly string MeId = DefaultFixtures.Me.ToString();

    public static IdentityRefWithVote Reviewer(int vote, bool required = false, string? id = null, bool declined = false, bool group = false) =>
        new(id ?? Guid.NewGuid().ToString(), "Reviewer", null, vote, required, group, declined);

    public static PolicyEvaluationRecord Policy(Guid type, PolicyEvaluationStatus status, string? name = null, bool blocking = true, bool enabled = true,
        string? statusGenre = null, string? statusName = null) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(1, blocking, enabled, new PolicyTypeRef(type, "Type " + type.ToString()[..4]),
            new PolicySettings(name, statusGenre, statusName)), null, null);

    public static PolicyEvaluationRecord MergePolicy(PolicySettings? settings, bool enabled = true, PolicyEvaluationStatus status = PolicyEvaluationStatus.Approved, bool? blocking = true) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(9, blocking, enabled, new PolicyTypeRef(PolicyTypes.MergeStrategy, "Require a merge strategy"), settings), null, null);

    public static PolicyEvaluationRecord MinimumReviewers(bool? creatorVoteCounts, bool enabled = true, PolicyEvaluationStatus status = PolicyEvaluationStatus.Rejected) =>
        new(Guid.NewGuid(), status, new PolicyConfiguration(3, true, enabled, new PolicyTypeRef(PolicyTypes.MinimumReviewers, "Minimum number of reviewers"),
            new PolicySettings(null, null, null, CreatorVoteCounts: creatorVoteCounts)), null, null);

    public static PolicySettings Allow(bool squash = false, bool noFastForward = false, bool rebase = false, bool rebaseMerge = false) =>
        new(null, null, null, squash, noFastForward, rebase, rebaseMerge);

    public static GitPullRequestStatus Status(int id, string genre, string name, GitStatusState state, string? description = null) =>
        new(id, state, description, new GitStatusContext(genre, name), null, null);

    public static GitPullRequestCommentThread Thread(CommentThreadStatus status, bool deleted = false, CommentType type = CommentType.Text, string? threadType = null) =>
        new(1, status, deleted, [new GitPullRequestComment(1, type, false, null)],
            threadType is null ? null : new GitPullRequestThreadProperties(new ConnectionIdentityProperty(threadType)), null);
}
