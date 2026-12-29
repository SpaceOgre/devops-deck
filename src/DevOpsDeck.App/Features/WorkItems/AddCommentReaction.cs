using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What a reaction acts on: one comment of a work item, and the kind.</summary>
/// <param name="Item">The work item.</param>
/// <param name="CommentId">The comment.</param>
/// <param name="Author">Who wrote it, for the toast.</param>
/// <param name="Kind">The kind.</param>
public sealed record ReactionSubject(WorkItemSnapshot Item, int CommentId, string Author, ReactionKind Kind)
{
    /// <summary>How the toast names the comment: <c>Noor Sample's comment (Task 4114)</c>.</summary>
    public string Name => $"{Author}'s comment ({Item.Name})";
}

/// <summary>
/// Gives the signed-in user's reaction to a work item comment: <c>PUT …/comments/{commentId}/reactions/{type}</c>, no body
/// (Comments Reactions - Create, 7.1-preview.1). A direct action: sent at once, the toast says "Added …" with Undo, which
/// takes it back (<see cref="RemoveCommentReaction"/>). Started from a chip or the face's box under the pointer.
/// </summary>
public static class AddCommentReaction
{
    /// <param name="connection">The connection.</param>
    /// <param name="subject">The comment and the kind.</param>
    /// <param name="applied">Shows the state Azure DevOps now holds (true: given) before the discussion is read again.</param>
    /// <param name="refresh">Reads the discussion again.</param>
    public static ActionRequest Create(ActiveConnection connection, ReactionSubject subject, Action<bool>? applied, Action? refresh) =>
        CommentReactionRequest.Create(connection, subject, give: true, applied, refresh);
}

/// <summary>The one request of the two reaction actions, which are each other's undo.</summary>
internal static class CommentReactionRequest
{
    public static ActionRequest Create(ActiveConnection connection, ReactionSubject subject, bool give, Action<bool>? applied, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (item, comment, kind) = (subject.Item, subject.CommentId, subject.Kind);
        var type = CommentReactions.ApiType(kind);
        var path = WorkItemsClient.ReactionPath(connection.Project, item.Id, comment, type);
        var request = WriteRequest.WithoutBody(connection.Http, give ? "PUT" : "DELETE", path, WorkItemsClient.ReactionsApiVersion);
        var name = CommentReactions.Name(kind);
        return ActionRequest.ForDirectWrite(
            give ? WorkItemActions.AddReaction.Name : WorkItemActions.RemoveReaction.Name,
            give ? $"Added {name} to {subject.Name}." : $"Took back your {name} from {subject.Name}.",
            request,
            item.About,
            async ct =>
            {
                try
                {
                    await (give
                        ? connection.WorkItems.AddCommentReactionAsync(connection.Project, item.Id, comment, type, ct)
                        : connection.WorkItems.RemoveCommentReactionAsync(connection.Project, item.Id, comment, type, ct));
                }
                catch (AdoApiException ex) when (ex.WriteWasAccepted)
                {
                    // A success whose answer could not be read: Azure DevOps did it.
                }
                catch (AdoApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
                {
                    applied?.Invoke(give);
                    throw new ActionAlreadyDoneException(
                        give ? $"Your {name} is already on {subject.Name}." : $"Your {name} was not on {subject.Name}, so there was nothing to take back.",
                        ex);
                }
                catch (AdoApiException ex)
                {
                    // Named: several reactions share one notice.
                    throw new ActionFailedException($"{name} on {subject.Name}: {CommentReactions.Refusal(ex, give)}", ex);
                }

                applied?.Invoke(give);
            },
            () => Create(connection, subject, !give, applied, refresh)) with
        {
            Refresh = refresh,
        };
    }
}
