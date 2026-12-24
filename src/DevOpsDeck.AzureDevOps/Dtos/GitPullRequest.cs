using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A pull request, as <c>git/pullrequests</c> lists it and <c>git/pullrequests/{id}</c> returns it.</summary>
/// <param name="PullRequestId">The pull request id (<c>!4821</c>).</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The description; the list endpoint cuts it to about 400 characters.</param>
/// <param name="Status">Active, abandoned or completed.</param>
/// <param name="IsDraft">Whether it is a draft.</param>
/// <param name="CreatedBy">The author.</param>
/// <param name="CreationDate">When it was opened.</param>
/// <param name="SourceRefName">The source branch, <c>refs/heads/feature/x</c>.</param>
/// <param name="TargetRefName">The target branch, <c>refs/heads/main</c>.</param>
/// <param name="MergeStatus">The result of the last merge attempt (<see cref="PullRequestMergeStatus.Conflicts"/> for a conflict).</param>
/// <param name="Repository">The repository it belongs to.</param>
/// <param name="Reviewers">The reviewers and their votes.</param>
/// <param name="AutoCompleteSetBy">Who set auto-complete; absent when it is not set.</param>
/// <param name="CompletionOptions">How it completes (merge strategy, delete the source branch).</param>
/// <param name="Labels">The labels (tags); null when the answer left them out (not documented as always sent).</param>
/// <param name="Url">The REST URL of the pull request.</param>
public sealed record GitPullRequest(
    int PullRequestId,
    string? Title,
    string? Description,
    PullRequestStatus Status,
    bool IsDraft,
    IdentityRef? CreatedBy,
    DateTimeOffset? CreationDate,
    string? SourceRefName,
    string? TargetRefName,
    PullRequestMergeStatus MergeStatus,
    GitRepositoryRef? Repository,
    IReadOnlyList<IdentityRefWithVote>? Reviewers,
    IdentityRef? AutoCompleteSetBy,
    GitPullRequestCompletionOptions? CompletionOptions,
    string? Url,
    IReadOnlyList<WebApiTagDefinition>? Labels = null)
{
    /// <summary>
    /// The merge commit: for a completed pull request, the commit its completion put on the target branch (assumed, see
    /// "Quirks found"); for an active one, the latest trial merge. Null when not sent.
    /// </summary>
    public GitCommitRef? LastMergeCommit { get; init; }

    /// <summary>The source branch's head at the latest merge attempt; null when not sent.</summary>
    public GitCommitRef? LastMergeSourceCommit { get; init; }

    /// <summary>When it was completed or abandoned; null while active or when not sent.</summary>
    public DateTimeOffset? ClosedDate { get; init; }

    /// <summary>Present when the source branch is in a fork of the repository.</summary>
    public GitForkRef? ForkSource { get; init; }
}

/// <summary>A branch of a fork (<c>forkSource</c>).</summary>
public sealed record GitForkRef(string? Name);

/// <summary>
/// A pull request's label (tag), as <c>labels</c> on a pull request or <c>…/pullRequests/{id}/labels</c> gives it.
/// </summary>
/// <param name="Id">The tag definition's id.</param>
/// <param name="Name">The tag's name.</param>
/// <param name="Active">Whether the tag definition is active; an inactive one is not shown.</param>
public sealed record WebApiTagDefinition(string? Id, string? Name, bool Active);

/// <summary>
/// A repository: the one a pull request belongs to, or one of a project's (<c>{project}/_apis/git/repositories</c>).
/// </summary>
/// <param name="Id">The repository id.</param>
/// <param name="Name">The repository name.</param>
/// <param name="WebUrl">The repository's page in the browser.</param>
/// <param name="Project">The project of the repository.</param>
/// <param name="DefaultBranch">
/// The default branch as a full ref (<c>refs/heads/main</c>); null when the answer left it out (the pull request list's
/// documented sample does) or the repository is empty.
/// </param>
/// <param name="IsDisabled">True if the repository is disabled; null when the answer does not say.</param>
public sealed record GitRepositoryRef(Guid Id, string? Name, string? WebUrl, GitProjectRef? Project, string? DefaultBranch = null, bool? IsDisabled = null);

/// <summary>A folder or file of a repository (Items - List, <c>GitItem</c>): only what a folder's list shows. The answer has no size.</summary>
/// <param name="Path">Its path from the root, with a slash first.</param>
/// <param name="IsFolder">Whether it is a folder; left out for a file.</param>
/// <param name="GitObjectType">A tree, a blob, or the commit of a submodule.</param>
/// <param name="ObjectId">Its SHA-1.</param>
public sealed record GitItem(string? Path, bool? IsFolder, GitObjectType? GitObjectType, string? ObjectId);

/// <summary>The project a repository belongs to.</summary>
/// <param name="Id">The project id.</param>
/// <param name="Name">The project name.</param>
public sealed record GitProjectRef(Guid Id, string? Name);

/// <summary>A reviewer and their vote.</summary>
/// <param name="Id">The identity id (a GUID as text).</param>
/// <param name="DisplayName">The name to show.</param>
/// <param name="UniqueName">The sign-in name.</param>
/// <param name="Vote">10 approved, 5 approved with suggestions, 0 no vote, -5 waiting for author, -10 rejected.</param>
/// <param name="IsRequired">Whether the reviewer is required.</param>
/// <param name="IsContainer">Whether the reviewer is a group or team.</param>
/// <param name="HasDeclined">Whether the reviewer declined to review.</param>
public sealed record IdentityRefWithVote(
    string? Id,
    string? DisplayName,
    string? UniqueName,
    int Vote,
    bool IsRequired,
    bool IsContainer,
    bool HasDeclined) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => IdentitiesSeen.Report(Id, Descriptor, UniqueName, IsContainer);

    /// <summary>The subject descriptor (<c>aad.…</c>, <c>vssgp.…</c>), what a profile picture is read by; null when not sent.</summary>
    public string? Descriptor { get; init; }

    /// <summary>
    /// Whether the reviewer flagged the pull request ("flagged for attention", the reviewer menu's Flag): documented on
    /// <c>IdentityRefWithVote</c>. Null when not sent or sent as null: unknown (a list reads it as not flagged; an answer
    /// to a flag's PATCH as "not said", never as "not set").
    /// </summary>
    public bool? IsFlagged { get; init; }
}

/// <summary>How a pull request completes.</summary>
/// <param name="MergeStrategy">The merge strategy; left out to let Azure DevOps use its default.</param>
/// <param name="DeleteSourceBranch">Delete the source branch after completing.</param>
/// <param name="TransitionWorkItems">Move linked work items to their next state.</param>
/// <param name="MergeCommitMessage">The merge commit message.</param>
public sealed record GitPullRequestCompletionOptions(
    PullRequestMergeStrategy? MergeStrategy = null,
    bool? DeleteSourceBranch = null,
    bool? TransitionWorkItems = null,
    string? MergeCommitMessage = null)
{
    public IReadOnlyList<int>? AutoCompleteIgnoreConfigIds { get; init; }

    public bool? SquashMerge { get; init; }

    public bool? BypassPolicy { get; init; }

    public string? BypassReason { get; init; }
}

/// <summary>A pull request's status. Numbers as in Azure DevOps's <c>PullRequestStatus</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<PullRequestStatus>))]
public enum PullRequestStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>No status set.</summary>
    NotSet = 0,

    /// <summary>Open.</summary>
    Active = 1,

    /// <summary>Closed without merging.</summary>
    Abandoned = 2,

    /// <summary>Merged.</summary>
    Completed = 3,
}

/// <summary>The result of a pull request's merge attempt. Numbers as in Azure DevOps's <c>PullRequestAsyncStatus</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<PullRequestMergeStatus>))]
public enum PullRequestMergeStatus
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>Not tried yet.</summary>
    NotSet = 0,

    /// <summary>Queued.</summary>
    Queued = 1,

    /// <summary>The merge has conflicts.</summary>
    Conflicts = 2,

    /// <summary>Merges cleanly.</summary>
    Succeeded = 3,

    /// <summary>Rejected by a policy.</summary>
    RejectedByPolicy = 4,

    /// <summary>The merge failed.</summary>
    Failure = 5,
}

/// <summary>How a pull request is merged. Numbers as in Azure DevOps's <c>GitPullRequestMergeStrategy</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<PullRequestMergeStrategy>))]
public enum PullRequestMergeStrategy
{
    /// <summary>A value this client does not know; never sent.</summary>
    Unknown = -1,

    /// <summary>A merge commit.</summary>
    NoFastForward = 1,

    /// <summary>One squashed commit.</summary>
    Squash = 2,

    /// <summary>Rebase and fast-forward.</summary>
    Rebase = 3,

    /// <summary>Rebase, then a merge commit.</summary>
    RebaseMerge = 4,
}
