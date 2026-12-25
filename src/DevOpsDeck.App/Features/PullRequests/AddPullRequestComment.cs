using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Starts a new thread on the pull request itself, not on a file: <c>POST …/pullRequests/{id}/threads</c> with one text
/// comment and status active. The comment is typed in the dialog (several paragraphs, Markdown) and required. Shortcut: N.
/// </summary>
public static class AddPullRequestComment
{
    /// <summary>Always: drafts take comments too.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (PullRequestRules.Closed(pr) is { } closed)
        {
            return closed;
        }

        return ActionAvailability.Available;
    }

    public static ActionRequest Create(ActiveConnection connection, PullRequestSnapshot pr, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var path = GitClient.ThreadsPath(connection.Project, pr.RepositoryId, pr.Id);
        return (ActionRequest.ForWriteWithMessage(
            $"Comment on !{pr.Id}?",
            "Starts a new active thread on the pull request (not on a file): it counts as an unresolved comment until someone "
                + "resolves it, and the author and reviewers are notified.",
            text => WriteRequest.Json(connection.Http, "POST", path, GitClient.NewThreadBody(text), AdoJsonContext.Default.ThreadCreate),
            pr.About,
            "Comment",
            "Comment (Ctrl+Enter sends)",
            "Write your comment. Markdown works; Enter starts a new line, Ctrl+Enter sends.",
            (text, ct) => connection.Git.CreateThreadAsync(connection.Project, pr.RepositoryId, pr.Id, text, ct)) with
        {
            SuccessMessage = $"Commented on !{pr.Id}.",
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions)
            .WithImages(ImageTarget.ForPullRequest(connection, pr.RepositoryId, pr.Id));
    }
}
