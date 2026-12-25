using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Sets my vote on a pull request: <c>PUT …/pullRequests/{id}/reviewers/{me}</c> with <c>{ "vote": n }</c>.
/// Shortcuts and labels: <see cref="PullRequestActions.ForVote"/>.
/// </summary>
public static class VotePullRequest
{
    /// <summary>Whether I can give <paramref name="vote"/> (<see cref="VoteRules.Check"/>).</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr, PullRequestVote vote) => VoteRules.Check(pr, vote);

    /// <summary>The vote as an action, with what the policies it was read with say on their own of whether an approval counts.</summary>
    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Guid me, PullRequestVote vote, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return Create(connection, pr, me, vote, ApprovalCountRules.Of(pr.VotePolicies, pr.CreatedByMe, new Pushes.NotRead()), refresh);
    }

    /// <summary>The vote as an action: what the dialog shows and the request it sends.</summary>
    /// <param name="count">Whether an approval counts, as read for this dialog (<see cref="FreshPolicies"/>).</param>
    internal static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Guid me, PullRequestVote vote, ApprovalCount count, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.VotePath(connection.Project, pr.RepositoryId, pr.Id, me);
        var consequence = vote switch
        {
            PullRequestVote.Approve => $"Your approval is sent to Azure DevOps and {VoteRules.EffectOfApproval(pr, count)}{NoteOf(pr, count)}",
            PullRequestVote.ApproveWithSuggestions => $"Your approval with suggestions is sent to Azure DevOps and {VoteRules.EffectOfApproval(pr, count)}{NoteOf(pr, count)}",
            PullRequestVote.WaitForAuthor or PullRequestVote.Reject or PullRequestVote.Reset => VoteRules.EffectOfOther(pr, vote),
        };

        return ActionRequest.ForWrite(
            VoteRules.Question(pr, vote),
            consequence,
            WriteRequest.Json(connection.Http, "PUT", path, GitClient.VoteBody((int)vote), AdoJsonContext.Default.ReviewerVoteUpdate),
            pr.About,
            PullRequestActions.ForVote(vote).Label,
            ct => connection.Git.SetVoteAsync(connection.Project, pr.RepositoryId, pr.Id, me, (int)vote, ct)) with
        {
            IsDestructive = vote == PullRequestVote.Reject,
            SuccessMessage = VoteRules.Done(pr.Id, vote),
            Refresh = refresh,
        };
    }

    private static string? NoteOf(PullRequestSnapshot pr, ApprovalCount count) => VoteRules.Note(pr, count) is { } note ? $" {note.Title}. {note.Text}" : null;
}
