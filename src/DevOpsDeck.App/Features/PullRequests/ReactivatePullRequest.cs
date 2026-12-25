using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Reactivates an abandoned pull request: <c>PATCH …/pullRequests/{id}</c> with <c>{ "status": "active" }</c> (Microsoft
/// Learn, "Pull Requests - Update" and "Complete, abandon, or revert pull requests"). Always asks first, and reads the
/// pull request again just before sending. No key.
/// </summary>
public static class ReactivatePullRequest
{
    /// <summary>Only on an abandoned one; who may do it is Azure DevOps' answer.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State switch
        {
            PullRequestState.Abandoned => ActionAvailability.Available,
            PullRequestState.Completed => PullRequestRules.Closed(pr)!,
            PullRequestState.Active => ActionAvailability.Unavailable("It is not abandoned."),
        };
    }

    /// <param name="connection">The connection.</param>
    /// <param name="pr">The abandoned pull request, as shown.</param>
    /// <param name="applied">Run once Azure DevOps accepted it, before <paramref name="refresh"/>.</param>
    /// <param name="refresh">Reads the lists again (also when it turned out not to be abandoned any more).</param>
    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action applied, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(applied);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            $"Reactivate !{pr.Id}?",
            Consequence(pr),
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.ReactivateBody, AdoJsonContext.Default.PullRequestStatusUpdate),
            $"{pr.About}\n{pr.SourceBranch} into {pr.TargetBranch}",
            "Reactivate",
            async ct =>
            {
                var latest = await connection.Git.GetPullRequestAsync(connection.Project, pr.Id, ct);
                if (latest.Status != PullRequestStatus.Abandoned)
                {
                    var now = latest.Status switch
                    {
                        PullRequestStatus.Active => "active",
                        PullRequestStatus.Completed => "completed",
                        _ => "no longer abandoned",
                    };
                    throw new ActionNotSentException($"!{pr.Id} is {now} now, so nothing was sent.");
                }

                await connection.Git.ReactivateAsync(connection.Project, pr.RepositoryId, pr.Id, ct);
                applied();
            }) with
        {
            SuccessMessage = $"Reactivated !{pr.Id}.",
            Refresh = refresh,
        };
    }

    /// <summary>What reactivating does, no more than is documented: what else happens is Azure DevOps' doing.</summary>
    public static string Consequence(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var text = $"!{pr.Id} becomes active again. Azure DevOps may notify its reviewers, and may evaluate the earlier "
            + "votes and the branch policies again.";
        if (pr.IsDraft)
        {
            text += " It was a draft; only its status is sent.";
        }

        return pr.AutoCompleteSetBy is { } setBy
            ? $"{text} Auto-complete is set (by {setBy}); whether Azure DevOps keeps it is not documented, and if it does, "
                + "the pull request can complete on its own."
            : text;
    }
}
