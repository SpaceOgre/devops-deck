using System.Net;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What a like acts on: one comment of a thread of the selected pull request.</summary>
/// <param name="PullRequest">The pull request.</param>
/// <param name="Thread">The thread.</param>
/// <param name="Comment">The comment.</param>
public sealed record CommentSubject(PullRequestSnapshot PullRequest, PullRequestThread Thread, ThreadComment Comment)
{
    /// <summary>How the toast names it: <c>Ivo Sample's comment (!4821)</c>.</summary>
    public string Name => $"{Comment.Author}'s comment (!{PullRequest.Id})";
}

/// <summary>
/// Likes a comment as the signed-in user: <c>POST …/threads/{threadId}/comments/{commentId}/likes</c>, no body (Pull
/// Request Comment Likes - Create, 7.1). A direct action (<see cref="ActionKind.Direct"/>): sent at once, the toast says
/// "Liked …" with Undo, which removes the like (<see cref="RemoveCommentLike"/>). Started from a click on the comment's
/// thumb or the palette; no key. Deleted and system comments are never shown, so never offered. Your own comment can be
/// liked: the documentation does not forbid it, so the app leaves the answer to Azure DevOps.
/// </summary>
public static class LikeComment
{
    /// <summary>What Like and Remove like say while the signed-in user's id is not known.</summary>
    public const string UnknownUser = "Could not tell who you are signed in as, so likes cannot be given or removed yet.";

    /// <summary>
    /// Offered while the signed-in user is known and has not liked it (as far as the threads read say). Without the user's
    /// id the app cannot tell whether a like is yours, so neither Like nor Remove like is offered.
    /// </summary>
    public static ActionAvailability Check(CommentSubject subject, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return PullRequestRules.Closed(subject.PullRequest) is { } closed ? closed
            : me is null ? ActionAvailability.Unavailable(UnknownUser)
            : PullRequestRules.IsLikedBy(subject.Comment.Likes, me) ? ActionAvailability.Unavailable("You already like it.")
            : ActionAvailability.Available;
    }

    /// <param name="connection">The connection.</param>
    /// <param name="subject">The comment.</param>
    /// <param name="applied">
    /// Shows the state Azure DevOps now holds at once (true: liked, false: not liked) before the thread is read again;
    /// called after it accepted, and after "already done".
    /// </param>
    /// <param name="refresh">Reads the threads again.</param>
    public static ActionRequest Create(ActiveConnection connection, CommentSubject subject, Action<bool>? applied, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, thread, comment) = (subject.PullRequest, subject.Thread, subject.Comment);
        var path = GitClient.LikesPath(connection.Project, pr.RepositoryId, pr.Id, thread.Id, comment.Id);
        return ActionRequest.ForDirectWrite(
            PullRequestActions.Like.Name,
            $"Liked {subject.Name}.",
            WriteRequest.WithoutBody(connection.Http, "POST", path),
            pr.About,
            async ct =>
            {
                await CommentLikes.SendAsync(
                    () => connection.Git.LikeCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread.Id, comment.Id, ct),
                    "like",
                    $"You already like {subject.Name}.",
                    () => applied?.Invoke(true));
                applied?.Invoke(true);
            },
            () => RemoveCommentLike.Create(connection, subject, applied, refresh)) with
        {
            Refresh = refresh,
        };
    }
}

/// <summary>What Like and Remove like say when Azure DevOps refuses: always in the app's own words, never a server's text.</summary>
internal static class CommentLikes
{
    /// <summary>
    /// Sends one like call. A conflict (already liked, or not liked) is said as already done, with no Undo
    /// (<see cref="ActionAlreadyDoneException"/>), after <paramref name="alreadyDone"/> shows that state; every other
    /// refusal is said in words, and the comment is left as it was shown.
    /// </summary>
    public static async Task SendAsync(Func<Task> send, string what, string alreadyMessage, Action alreadyDone)
    {
        try
        {
            await send();
        }
        catch (AdoApiException ex) when (ex.WriteWasAccepted)
        {
            // A success whose answer could not be read: Azure DevOps did it.
        }
        catch (AdoApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            alreadyDone();
            throw new ActionAlreadyDoneException(alreadyMessage, ex);
        }
        catch (AdoApiException ex)
        {
            throw new ActionFailedException(Words(ex, what), ex);
        }
    }

    // In words, by kind: the server's own message is never shown (the log keeps only the facts, LogText.Failure).
    private static string Words(AdoApiException ex, string what) => ex.Kind switch
    {
        AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized => $"You do not have permission to {what} comments on this pull request.",
        AdoErrorKind.SignInRequired => $"Azure DevOps asks to sign in again, so the {what} was not sent.",
        AdoErrorKind.NotFound => $"The comment was not found (it may have been deleted), so the {what} was not sent.",
        AdoErrorKind.Network => $"Not known whether the {what} was sent: Azure DevOps did not answer. The comment shows as it is at the next refresh.",
        AdoErrorKind.Server => $"Azure DevOps had a problem with the {what}. The comment shows as it is at the next refresh.",
        // A 503 with Retry-After is throttling too, but may have been processed.
        AdoErrorKind.RateLimited => ex.WriteMayHaveArrived
            ? $"Not known whether the {what} was sent: Azure DevOps asked to slow down. The comment shows as it is at the next refresh."
            : $"Azure DevOps asked to slow down, so the {what} was not sent. Try again in a moment.",
        AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => ex.WriteMayHaveArrived
            ? $"Not known whether the {what} was sent. The comment shows as it is at the next refresh."
            : $"Azure DevOps refused the {what} ({(ex.StatusCode is { } code ? $"HTTP {(int)code}" : "an unexpected answer")}).",
    };
}
