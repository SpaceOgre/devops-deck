using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The votes a reviewer can give, numbered as Azure DevOps numbers them.</summary>
public enum PullRequestVote
{
    Reject = PullRequestRules.Rejected,
    WaitForAuthor = PullRequestRules.WaitingForAuthor,
    Reset = PullRequestRules.NoVote,
    ApproveWithSuggestions = PullRequestRules.ApprovedWithSuggestions,
    Approve = PullRequestRules.Approved,
}

/// <summary>
/// Sets my vote on a pull request: <c>PUT …/pullRequests/{id}/reviewers/{me}</c> with <c>{ "vote": n }</c>.
/// Shortcuts and labels: <see cref="PullRequestActions.ForVote"/>.
/// </summary>
public static class VotePullRequest
{
    /// <summary>
    /// Whether I can give <paramref name="vote"/>: any vote but the one I already gave. My own pull request too: Azure
    /// DevOps lets the author vote; the minimum-reviewer policy decides whether that vote counts. Never on a draft:
    /// "Voting is disabled while in draft mode" (Microsoft Learn, "Create draft PRs").
    /// </summary>
    public static ActionAvailability Check(PullRequestSnapshot pr, PullRequestVote vote)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (pr.IsDraft)
        {
            return ActionAvailability.Unavailable(pr.CreatedByMe
                ? "Voting is off on a draft; publish it first."
                : $"Voting is off on a draft until {pr.Author} publishes it.");
        }

        var current = pr.MyVote ?? PullRequestRules.NoVote;
        if (vote == PullRequestVote.Reset)
        {
            return current == PullRequestRules.NoVote
                ? ActionAvailability.Unavailable("You have not voted on this pull request.")
                : ActionAvailability.Available;
        }

        return current == (int)vote
            ? ActionAvailability.Unavailable($"Your vote is already: {PullRequestRules.DescribeVote(current).ToLowerInvariant()}.")
            : ActionAvailability.Available;
    }

    /// <summary>The vote as an action: what the dialog shows and the request it sends.</summary>
    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Guid me, PullRequestVote vote, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var id = $"!{pr.Id}";
        var path = GitClient.VotePath(connection.Project, pr.RepositoryId, pr.Id, me);
        // On my own pull request nobody else is told about my vote, and an approval may not count.
        var notified = pr.CreatedByMe ? "." : $"; {pr.Author} is notified.";
        var (title, consequence, success) = vote switch
        {
            PullRequestVote.Approve => (
                $"Approve {id}?",
                $"Your approval is sent to Azure DevOps and shows on the pull request{notified}{OwnApprovalNote(pr)}",
                $"Approved {id}."),
            PullRequestVote.ApproveWithSuggestions => (
                $"Approve {id} with suggestions?",
                $"Your approval with suggestions is sent to Azure DevOps and shows on the pull request{notified}{OwnApprovalNote(pr)}",
                $"Approved {id} with suggestions."),
            PullRequestVote.WaitForAuthor => (
                $"Wait for the author on {id}?",
                pr.CreatedByMe
                    ? "Your vote \"waiting for author\" is sent to Azure DevOps; it holds the pull request until you change it."
                    : $"Your vote \"waiting for author\" is sent to Azure DevOps; it holds the pull request until {pr.Author} acts or you change it.",
                $"Voted \"waiting for author\" on {id}."),
            PullRequestVote.Reject => (
                $"Reject {id}?",
                pr.CreatedByMe
                    ? "Your rejection is sent to Azure DevOps; it blocks the pull request until you change your vote."
                    : $"Your rejection is sent to Azure DevOps; it blocks the pull request until you change your vote, and {pr.Author} is notified.",
                $"Rejected {id}."),
            _ => (
                $"Reset your vote on {id}?",
                "Your vote is removed from the pull request in Azure DevOps; you stay a reviewer.",
                $"Reset your vote on {id}."),
        };

        return ActionRequest.ForWrite(
            title,
            consequence,
            WriteRequest.Json(connection.Http, "PUT", path, GitClient.VoteBody((int)vote), AdoJsonContext.Default.ReviewerVoteUpdate),
            pr.About,
            PullRequestActions.ForVote(vote).Label,
            ct => connection.Git.SetVoteAsync(connection.Project, pr.RepositoryId, pr.Id, me, (int)vote, ct)) with
        {
            IsDestructive = vote == PullRequestVote.Reject,
            SuccessMessage = success,
            Refresh = refresh,
        };
    }

    /// <summary>The note on approving my own pull request when the branch's minimum-reviewer policy does not count it.</summary>
    public static string OwnApprovalNote(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr is { CreatedByMe: true, CreatorVoteCounts: false }
            ? $" Your vote is recorded but does not count toward the required reviewers on {pr.TargetBranch}."
            : string.Empty;
    }
}
