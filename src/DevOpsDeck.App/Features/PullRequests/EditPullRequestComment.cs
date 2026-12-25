using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Changes the text of a comment the signed-in person wrote: <c>PATCH …/threads/{threadId}/comments/{commentId}</c> with
/// <c>{ "content": … }</c>, after it is read again and is still the one the edit began with (<see cref="MessageEdit"/>).
/// </summary>
public static class EditPullRequestComment
{
    public static ActionAvailability Check(CommentSubject subject, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return PullRequestTexts.Check(subject.PullRequest, subject.Comment, me);
    }

    /// <summary>Which text it is: of which organisation, project, person, pull request, thread and comment.</summary>
    public static string KeyOf(ActiveConnection connection, int pullRequest, int thread, int comment)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} !{pullRequest} {thread} {comment}");
    }

    /// <param name="connection">The connection.</param>
    /// <param name="subject">The comment.</param>
    /// <param name="began">Its whole text, as just read.</param>
    /// <param name="refresh">After it is saved.</param>
    /// <param name="people">Names the people it mentions.</param>
    /// <param name="mentions">What is suggested while typing.</param>
    /// <param name="names">Reads the names of people not known here.</param>
    public static ActionRequest Create(
        ActiveConnection connection, CommentSubject subject, string began, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null, Func<IReadOnlyList<Guid>, Task>? names = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, thread, comment) = (subject.PullRequest, subject.Thread.Id, subject.Comment.Id);
        var path = GitClient.CommentPath(connection.Project, pr.RepositoryId, pr.Id, thread, comment);
        var edit = new MessageEdit(
            KeyOf(connection, pr.Id, thread, comment),
            began,
            ct => PullRequestTexts.CommentAsync(connection, pr, thread, comment, ct),
            async (text, ct) => (await connection.Git.UpdateCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread, comment, text, ct)).Content)
        {
            Note = MessageEdit.CommentNote,
            ReadNames = names,

            // Completed or abandoned meanwhile: its comments are not edited here.
            AlsoRead = ct => PullRequestTexts.DescriptionAsync(connection, pr, ct),
        };
        return (edit.Request(
            $"Edit your comment on !{pr.Id}?",
            "Your text takes the place of the comment's.",
            text => WriteRequest.Json(connection.Http, "PATCH", path, GitClient.CommentUpdateBody(text), AdoJsonContext.Default.CommentUpdate),
            pr.About,
            "Comment (Ctrl+Enter saves)",
            $"Saved your comment on !{pr.Id}.") with
        {
            Name = PullRequestActions.EditComment.Name,
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions).WithImages(ImageTarget.ForPullRequest(connection, pr.RepositoryId, pr.Id));
    }
}
