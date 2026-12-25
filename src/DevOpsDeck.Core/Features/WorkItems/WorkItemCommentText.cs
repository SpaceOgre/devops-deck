using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Reads one comment of a work item for an edit of it: whole, now, and only when it can be changed.</summary>
public static class WorkItemCommentText
{
    /// <summary>
    /// Why a comment that Azure DevOps does not mark as Markdown is not edited here: the text would have to be turned into Markdown first,
    /// and what that loses nobody could take back.
    /// </summary>
    public const string NotMarkdown = "This comment is kept as HTML, so it can only be edited in the browser.";

    /// <summary>The signed-in person's own comment, when it is Markdown. One request.</summary>
    public static Task<TextRead> ReadAsync(ActiveConnection connection, int workItem, int comment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return EditRules.ReadAsync("The comment", async () =>
        {
            var read = await connection.WorkItems.GetCommentAsync(connection.Project, workItem, comment, cancellationToken);
            return read.EffectiveId != comment ? new TextNotRead("Azure DevOps answered with another comment.")
                : read.IsDeleted ? new TextGone("The comment")
                : connection.UserId is not { } me || !PersonKey.IsSame(read.CreatedBy?.Id, me) ? new TextLocked("Only your own comments can be edited here.")
                : !string.Equals(read.Format, "markdown", StringComparison.OrdinalIgnoreCase) ? new TextLocked(NotMarkdown)
                : read.Text is { } text ? new TextFound(text)
                : new TextNotRead("Azure DevOps answered without the comment's text.");
        });
    }
}
