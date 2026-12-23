using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Publishes a draft of mine: <c>PATCH …/pullRequests/{id}</c> with <c>{ "isDraft": false }</c>. Publishing assigns
/// the required reviewers, evaluates the branch policies and starts voting (Microsoft Learn, "Create draft PRs").
/// Shortcut: P.
/// </summary>
public static class PublishPullRequest
{
    /// <summary>Only on a draft, and only on my own: the author publishes.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        if (!pr.IsDraft)
        {
            return ActionAvailability.Unavailable("It is already published.");
        }

        return pr.CreatedByMe
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"Only the author publishes a draft; {pr.Author} opened this one.");
    }

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            $"Publish !{pr.Id}?",
            $"It is no longer a draft: the required reviewers of {pr.TargetBranch} are added and notified, reviewers can vote, "
                + "and the branch's required checks and policies start to apply (build validation runs).",
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.DraftBody(false), AdoJsonContext.Default.PullRequestDraftUpdate),
            pr.About,
            "Publish",
            ct => connection.Git.SetDraftAsync(connection.Project, pr.RepositoryId, pr.Id, isDraft: false, ct)) with
        {
            SuccessMessage = $"Published !{pr.Id}.",
            Refresh = refresh,
        };
    }
}
