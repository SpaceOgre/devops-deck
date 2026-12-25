using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Reads one text of a pull request for an edit of it: whole, now, and only when it can be changed.</summary>
public static class PullRequestTexts
{
    /// <summary>Whether <paramref name="comment"/> is offered for an edit at all: written by <paramref name="me"/>, by id, never by name.</summary>
    public static bool IsMine(ThreadComment comment, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return me is { } id && PersonKey.IsSame(comment.AuthorId, id);
    }

    /// <summary>Whether <paramref name="me"/> can edit <paramref name="comment"/>, as far as was read last.</summary>
    public static ActionAvailability Check(PullRequestSnapshot pr, ThreadComment comment, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return PullRequestRules.Closed(pr) ?? (IsMine(comment, me) ? ActionAvailability.Available : ActionAvailability.Unavailable(EditRules.NotYours));
    }

    /// <summary>The signed-in person's own comment <paramref name="comment"/>. One request.</summary>
    /// <param name="connection">The connection, which knows who is signed in.</param>
    /// <param name="pr">The pull request.</param>
    /// <param name="thread">The thread.</param>
    /// <param name="comment">The comment.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static Task<TextRead> CommentAsync(ActiveConnection connection, PullRequestSnapshot pr, int thread, int comment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        return EditRules.ReadAsync(Comment, async () =>
        {
            var read = await connection.Git.GetCommentAsync(connection.Project, pr.RepositoryId, pr.Id, thread, comment, cancellationToken);
            return read.Id != comment ? new TextNotRead("Azure DevOps answered with another comment.")
                : read.IsDeleted ? new TextGone(Comment)
                : read.CommentType is not CommentType.Text ? new TextLocked("This comment is not one a person wrote as text, so it cannot be edited here.")
                : connection.UserId is not { } me || !PersonKey.IsSame(read.Author?.Id, me) ? new TextLocked(EditRules.NotYours)
                : read.Content is { } text ? new TextFound(text)
                : new TextNotRead("Azure DevOps answered without the comment's text.");
        });
    }

    /// <summary>The description, which a list cuts at <see cref="LoadPullRequests.ListDescriptionLimit"/> characters. One request.</summary>
    public static Task<TextRead> DescriptionAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        return EditRules.ReadAsync($"!{pr.Id}", async () =>
        {
            var read = await connection.Git.GetPullRequestAsync(connection.Project, pr.Id, cancellationToken);
            return read.PullRequestId != pr.Id ? new TextNotRead("Azure DevOps answered with another pull request.")
                : read.Status is PullRequestStatus.Active ? new TextFound(read.Description ?? string.Empty) // none is left out of the answer
                : new TextLocked($"!{pr.Id} is not open any more.");
        });
    }

    private const string Comment = "The comment";
}
