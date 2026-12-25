using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Adds a comment to the work item's discussion: <c>POST {project}/_apis/wit/workItems/{id}/comments?format=markdown</c>
/// (Add Work Item Comment, api-version 7.2-preview.4) with the typed text as Markdown. The text is required and may be
/// several paragraphs. Shortcut: N.
/// </summary>
public static class AddWorkItemComment
{
    /// <summary>Always: any work item takes comments.</summary>
    public static ActionAvailability Check(WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ActionAvailability.Available;
    }

    public static ActionRequest Create(ActiveConnection connection, WorkItemSnapshot item, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(item);
        return (ActionRequest.ForWriteWithMessage(
            $"Comment on {item.Name}?",
            "Adds your comment to the work item's discussion as Markdown; people who follow the work item are notified.",
            text => WriteRequest.Json(
                connection.Http,
                "POST",
                WorkItemsClient.CommentsPath(connection.Project, item.Id),
                WorkItemsClient.CommentBody(text),
                AdoJsonContext.Default.WorkItemCommentCreate,
                WorkItemsClient.AddCommentQuery,
                WorkItemsClient.CommentsApiVersion),
            item.About,
            "Comment",
            "Comment (Ctrl+Enter sends)",
            "Write your comment. Markdown works; Enter starts a new line, Ctrl+Enter sends.",
            async (text, ct) => await connection.WorkItems.AddCommentAsync(connection.Project, item.Id, text, ct)) with
        {
            // Not the button's "new-comment", which a pull request's comment has too: the name says which scope it needs.
            Name = "work-item-comment",
            SuccessMessage = $"Commented on {item.Name}.",
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions).WithImages(ImageTarget.ForWorkItem(connection, item.Id, item.Name));
    }
}
