using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Turns a published pull request of mine back into a draft: <c>PATCH …/pullRequests/{id}</c> with
/// <c>{ "isDraft": true }</c>. Azure DevOps removes every vote (Microsoft Learn, "Mark as draft"). Shortcut: D.
/// </summary>
public static class MarkPullRequestAsDraft
{
    /// <summary>Only on a published pull request of mine.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (pr.IsDraft)
        {
            return ActionAvailability.Unavailable("It is already a draft.");
        }

        return pr.CreatedByMe
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"Only the author marks a pull request as a draft; {pr.Author} opened this one.");
    }

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            $"Mark !{pr.Id} as a draft?",
            Consequence(pr),
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.DraftBody(true), AdoJsonContext.Default.PullRequestDraftUpdate),
            pr.About,
            "Mark as draft",
            ct => connection.Git.SetDraftAsync(connection.Project, pr.RepositoryId, pr.Id, isDraft: true, ct)) with
        {
            SuccessMessage = $"Marked !{pr.Id} as a draft.",
            Refresh = refresh,
        };
    }

    /// <summary>What marking it as a draft does: votes go, reviewers stop being asked, and what is known of a set auto-complete.</summary>
    public static string Consequence(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        var text = "Every vote on it is removed and reviewers are no longer asked to review until you publish it again; "
            + "build validation stops running on its own.";
        return pr.AutoCompleteSetBy is { } setBy
            ? $"{text} Auto-complete is set (by {setBy}) but cannot complete a draft; whether Azure DevOps keeps it for "
                + "when you publish again is not documented, so check it then."
            : text;
    }
}
