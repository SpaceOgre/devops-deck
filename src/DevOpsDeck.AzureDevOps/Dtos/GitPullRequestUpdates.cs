namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The body of <c>PUT pullRequests/{id}/reviewers/{reviewerId}</c> that sets a vote.</summary>
/// <param name="Vote">10 approve, 5 approve with suggestions, 0 reset, -5 wait for author, -10 reject.</param>
public sealed record ReviewerVoteUpdate(int Vote);

/// <summary>
/// The body of <c>PATCH pullRequests/{id}/reviewers/{reviewerId}</c> that sets or clears a reviewer's flag (documented:
/// "These fields are patchable: isFlagged, hasDeclined"); nothing else of the reviewer entry is sent.
/// </summary>
/// <param name="IsFlagged">Whether the reviewer is flagged afterwards.</param>
public sealed record ReviewerFlagUpdate(bool IsFlagged);

/// <summary>
/// The body of <c>PUT pullRequests/{id}/reviewers/{reviewerId}</c> that adds a reviewer who is not one yet, flagged:
/// <c>{ "vote": 0, "isFlagged": true }</c> (no vote; <c>isRequired</c> left out, so optional).
/// </summary>
/// <param name="Vote">0: no vote.</param>
/// <param name="IsFlagged">True.</param>
public sealed record ReviewerFlaggedAdd(int Vote, bool IsFlagged);

/// <summary>
/// The body of <c>PATCH pullRequests/{id}</c> that sets or cancels auto-complete. Null members are left out,
/// so only these fields change.
/// </summary>
/// <param name="AutoCompleteSetBy">Who sets auto-complete; the empty id cancels it.</param>
/// <param name="CompletionOptions">How to complete; left out when cancelling.</param>
public sealed record PullRequestAutoCompleteUpdate(IdentityId AutoCompleteSetBy, GitPullRequestCompletionOptions? CompletionOptions);

/// <summary>Updates completion preferences on an existing pull request.</summary>
public sealed record PullRequestCompletionUpdate(GitPullRequestCompletionOptions CompletionOptions);

/// <summary>
/// The body of <c>PATCH pullRequests/{id}</c> that publishes a draft (<c>false</c>) or marks a pull request as a draft
/// (<c>true</c>).
/// </summary>
/// <param name="IsDraft">Whether the pull request is a draft afterwards.</param>
public sealed record PullRequestDraftUpdate(bool IsDraft);

/// <summary>What the answer to it says of that: a <see cref="GitPullRequest"/> cannot tell "no draft" from "not said".</summary>
/// <param name="PullRequestId">The pull request.</param>
/// <param name="IsDraft">Whether it is a draft now; null when the answer does not say it.</param>
public sealed record PullRequestDraftAnswer(int PullRequestId, bool? IsDraft);

/// <summary>
/// The body of <c>PATCH pullRequests/{id}</c> that changes only the status (<c>"active"</c> reactivates an abandoned one).
/// </summary>
/// <param name="Status">The status afterwards.</param>
public sealed record PullRequestStatusUpdate(string Status);

/// <summary>The body of <c>PATCH pullRequests/{id}</c> that changes only the description.</summary>
/// <param name="Description">The whole new description, Markdown, at most 4,000 characters.</param>
public sealed record PullRequestDescriptionUpdate(string Description);

/// <summary>An identity sent by id only.</summary>
/// <param name="Id">The identity id.</param>
public sealed record IdentityId(Guid Id);

/// <summary>The body of <c>POST pullRequests/{id}/labels</c> that adds a label (Azure DevOps's <c>WebApiCreateTagRequestData</c>).</summary>
/// <param name="Name">The label's name.</param>
public sealed record PullRequestLabelCreate(string Name);
