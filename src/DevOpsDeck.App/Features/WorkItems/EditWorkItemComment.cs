using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Changes the text of a comment the signed-in person wrote in a work item's discussion:
/// <c>PATCH {project}/_apis/wit/workItems/{id}/comments/{commentId}?format=markdown</c> (api-version 7.2-preview.4), after it
/// is read again and is still the one the edit began with (<see cref="MessageEdit"/>). Only a comment Azure DevOps marks as Markdown.
/// </summary>
public static class EditWorkItemComment
{
    /// <summary>The name it is logged under and its scope is known by: a pull request's edit has the shorter one.</summary>
    public const string Name = "edit-work-item-comment";

    /// <summary>Whether it was written by <paramref name="me"/>: by id, never by name.</summary>
    public static bool IsMine(WorkItemCommentSnapshot comment, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return me is { } id && PersonKey.IsSame(comment.Author.Id, id);
    }

    /// <summary>Whether an own comment can be edited: only when Azure DevOps said that it is Markdown.</summary>
    public static ActionAvailability Check(WorkItemCommentSnapshot comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return comment.Text is { Format: WorkItemTextFormat.Markdown, IsGuessed: false }
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable(WorkItemCommentText.NotMarkdown);
    }

    /// <summary>Which text it is: of which organisation, project, person, work item and comment.</summary>
    public static string KeyOf(ActiveConnection connection, int workItem, int comment)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return FormattableString.Invariant($"{connection.ProjectUrl} {connection.UserId} #{workItem} {comment}");
    }

    public static ActionRequest Create(
        ActiveConnection connection, WorkItemSnapshot item, int comment, string began, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null,
        Func<IReadOnlyList<Guid>, Task>? names = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(item);
        CheckedWorkItem? passed = null;
        var edit = new MessageEdit(
            KeyOf(connection, item.Id, comment),
            began,
            ct => WorkItemCommentText.ReadAsync(connection, item.Id, comment, ct),
            async (text, ct) => (await connection.WorkItems.UpdateCommentAsync(connection.Project, passed!, comment, text, ct)).Text)
        {
            Note = MessageEdit.CommentNote,
            ReadNames = names,

            // Before the comment's own read, which is the last thing before the send.
            AlsoRead = ct => WorkItemCommentText.CheckProjectAsync(connection, item.Id, own => passed = own, ct),
        };
        return (edit.Request(
            $"Edit your comment on {item.Name}?",
            "Your text takes the place of the comment's.",
            text => WriteRequest.Json(
                connection.Http,
                "PATCH",
                WorkItemsClient.CommentPath(connection.Project, item.Id, comment),
                WorkItemsClient.CommentBody(text),
                AdoJsonContext.Default.WorkItemCommentCreate,
                WorkItemsClient.AddCommentQuery,
                WorkItemsClient.CommentsApiVersion),
            item.About,
            "Comment (Ctrl+Enter saves)",
            $"Saved your comment on {item.Name}.") with
        {
            Name = Name,
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions).WithImages(ImageTarget.ForWorkItem(connection, item.Id, item.Name));
    }
}
