using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Replies in the selected thread: <c>POST …/pullRequests/{id}/threads/{threadId}/comments</c> with
/// <c>{ "parentCommentId": 1, "content": …, "commentType": 1 }</c>. The reply is typed in the dialog (several paragraphs,
/// Markdown) and required. Shortcut: R.
/// </summary>
public static class ReplyToThread
{
    /// <summary>Any thread shown takes a reply, resolved ones too (Azure DevOps keeps their status).</summary>
    public static ActionAvailability Check(ThreadSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (PullRequestRules.Closed(subject.PullRequest) is { } closed)
        {
            return closed;
        }

        return ActionAvailability.Available;
    }

    public static ActionRequest Create(ActiveConnection connection, ThreadSubject subject, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, thread) = (subject.PullRequest, subject.Thread);
        var path = GitClient.CommentsPath(connection.Project, pr.RepositoryId, pr.Id, thread.Id);
        var resolved = thread.IsUnresolved ? string.Empty : " Its status stays as it is; reactivate it if it needs another look.";
        return (ActionRequest.ForWriteWithMessage(
            $"Reply to {thread.Name} (!{pr.Id})?",
            $"Adds your reply at the end of the thread; everyone in it and the pull request's author are notified.{resolved}",
            text => WriteRequest.Json(connection.Http, "POST", path, GitClient.ReplyBody(text), AdoJsonContext.Default.CommentCreate),
            pr.About,
            "Reply",
            "Reply (Ctrl+Enter sends)",
            "Write your reply. Markdown works; Enter starts a new line, Ctrl+Enter sends.",
            (text, ct) => connection.Git.AddCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread.Id, text, ct)) with
        {
            SuccessMessage = $"Replied to {thread.Name} (!{pr.Id}).",
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions)
            .WithImages(ImageTarget.ForPullRequest(connection, pr.RepositoryId, pr.Id));
    }
}
