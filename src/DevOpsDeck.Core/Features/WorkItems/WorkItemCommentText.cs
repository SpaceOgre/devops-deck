using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Reads one comment of a work item for an edit of it: whole, now, and only when it can be changed.</summary>
public static class WorkItemCommentText
{
    /// <summary>
    /// Why a comment that Azure DevOps does not mark as Markdown is not edited here: the text would have to be turned into Markdown first,
    /// and what that loses nobody could take back.
    /// </summary>
    public const string NotMarkdown = "This comment is kept as HTML, so it can only be edited in the browser.";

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
        return comment.Text is { Format: WorkItemTextFormat.Markdown, IsGuessed: false } ? ActionAvailability.Available : ActionAvailability.Unavailable(NotMarkdown);
    }

    /// <summary>
    /// The check every write to a work item passes, as a read that comes before the comment's own: that one is then the last thing
    /// before the send. What says no is an answer like the others.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="workItem">The work item.</param>
    /// <param name="passed">Told the work item once it is found to be in the connected project.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static async Task<TextRead> CheckProjectAsync(ActiveConnection connection, int workItem, Action<CheckedWorkItem> passed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(passed);
        try
        {
            passed(await connection.WorkItems.CheckProjectAsync(workItem, cancellationToken));
            return new TextFound(string.Empty);
        }
        catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.OtherProject)
        {
            return new TextLocked(Reason(ex));
        }
        catch (AdoApiException ex)
        {
            return new TextNotRead(Reason(ex)) { Cause = ex };
        }

        // That nothing was sent is said by the edit.
        static string Reason(AdoApiException ex) => WordText.Capital(ex.Message.Replace("Nothing was sent: ", string.Empty, StringComparison.Ordinal));
    }

    /// <summary>The signed-in person's own comment, when it is Markdown. One request.</summary>
    public static Task<TextRead> ReadAsync(ActiveConnection connection, int workItem, int comment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return EditRules.ReadAsync("The comment", async () =>
        {
            var read = await connection.WorkItems.GetCommentAsync(connection.Project, workItem, comment, cancellationToken);
            return read.EffectiveId != comment ? new TextNotRead("Azure DevOps answered with another comment.")
                : read.IsDeleted ? new TextGone("The comment")
                : connection.UserId is not { } me || !PersonKey.IsSame(read.CreatedBy?.Id, me) ? new TextLocked(EditRules.NotYours)
                : !string.Equals(read.Format, "markdown", StringComparison.OrdinalIgnoreCase) ? new TextLocked(NotMarkdown)
                : read.Text is { } text ? new TextFound(text)
                : new TextNotRead("Azure DevOps answered without the comment's text.");
        });
    }
}
