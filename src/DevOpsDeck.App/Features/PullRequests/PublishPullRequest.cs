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
    /// <summary>Whether it can be published (<see cref="PublishRules.Check"/>).</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr) => PublishRules.Check(pr);

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.PullRequestPath(connection.Project, pr.RepositoryId, pr.Id);
        return ActionRequest.ForWrite(
            PublishRules.Question(pr.Id),
            PublishRules.Effect(pr),
            WriteRequest.Json(connection.Http, "PATCH", path, GitClient.DraftBody(false), AdoJsonContext.Default.PullRequestDraftUpdate),
            pr.About,
            "Publish",
            ct => connection.Git.SetDraftAsync(connection.Project, pr.RepositoryId, pr.Id, isDraft: false, ct)) with
        {
            SuccessMessage = PublishRules.Done(pr.Id),
            Refresh = refresh,
        };
    }
}
