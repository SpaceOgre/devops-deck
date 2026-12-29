using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Takes back the signed-in user's reaction from a work item comment: <c>DELETE …/comments/{commentId}/reactions/{type}</c>
/// (Comments Reactions - Delete, 7.1-preview.1). A direct action: sent at once, the toast says "Took back …" with Undo, which
/// gives it again (<see cref="AddCommentReaction"/>). Started from a marked chip or choice.
/// </summary>
public static class RemoveCommentReaction
{
    /// <inheritdoc cref="AddCommentReaction.Create"/>
    public static ActionRequest Create(ActiveConnection connection, ReactionSubject subject, Action<bool>? applied, Action? refresh) =>
        CommentReactionRequest.Create(connection, subject, give: false, applied, refresh);
}
