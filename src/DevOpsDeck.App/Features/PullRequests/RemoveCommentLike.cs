using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Removes the signed-in user's like from a comment: <c>DELETE …/threads/{threadId}/comments/{commentId}/likes</c>
/// (Pull Request Comment Likes - Delete, 7.1). A direct action: sent at once, the toast says "Removed your like …" with
/// Undo, which likes it again (<see cref="LikeComment"/>). Started from a click on a marked thumb or the palette; no key.
/// </summary>
public static class RemoveCommentLike
{
    /// <summary>Offered only when the signed-in user is known and the threads read say they like it.</summary>
    public static ActionAvailability Check(CommentSubject subject, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return PullRequestRules.Closed(subject.PullRequest) is { } closed ? closed
            : me is null ? ActionAvailability.Unavailable(LikeComment.UnknownUser)
            : PullRequestRules.IsLikedBy(subject.Comment.Likes, me)
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable("You have not liked it.");
    }

    /// <inheritdoc cref="LikeComment.Create"/>
    public static ActionRequest Create(ActiveConnection connection, CommentSubject subject, Action<bool>? applied, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, thread, comment) = (subject.PullRequest, subject.Thread, subject.Comment);
        var path = GitClient.LikesPath(connection.Project, pr.RepositoryId, pr.Id, thread.Id, comment.Id);
        return ActionRequest.ForDirectWrite(
            PullRequestActions.RemoveLike.Name,
            $"Removed your like from {subject.Name}.",
            WriteRequest.WithoutBody(connection.Http, "DELETE", path),
            pr.About,
            async ct =>
            {
                await CommentLikes.SendAsync(
                    () => connection.Git.UnlikeCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread.Id, comment.Id, ct),
                    "like removal",
                    $"You had not liked {subject.Name}, so there was no like to remove.",
                    () => applied?.Invoke(false));
                applied?.Invoke(false);
            },
            () => LikeComment.Create(connection, subject, applied, refresh)) with
        {
            Refresh = refresh,
        };
    }
}
