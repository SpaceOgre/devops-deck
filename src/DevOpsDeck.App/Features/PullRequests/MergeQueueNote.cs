using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What setting or cancelling auto-complete does to the merge queue, for their confirm texts: said only when the profile
/// states that auto-complete is what puts a pull request in it (<c>mergeQueue.joinedBy</c>), with the profile's own
/// <c>joinNote</c>. The requests stay as they are.
/// </summary>
public static class MergeQueueNote
{
    /// <summary>Set auto-complete: it joins the queue (a draft joins once published).</summary>
    public static string OnSet(ActiveConnection connection, PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        if (connection.Profile.MergeQueue is not { IsJoinedByAutoComplete: true } queue)
        {
            return string.Empty;
        }

        return pr.IsDraft
            ? " It joins the merge queue once it is published."
            : $" It joins the merge queue of {pr.Repository} → {pr.TargetBranch}.{Note(queue)}";
    }

    /// <summary>Cancel auto-complete: it leaves the queue and loses its place; nothing when the queue's last word is that it is out already.</summary>
    public static string OnCancel(ActiveConnection connection, PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        if (connection.Profile.MergeQueue is not { IsJoinedByAutoComplete: true } queue || pr.IsDraft
            || pr.MergeQueue is { Kind: MergeQueueStatusKind.Removed or MergeQueueStatusKind.NotInQueue })
        {
            return string.Empty;
        }

        return MergeQueueState.Of(pr) is { Standing: MergeQueueStanding.Placed, Place: { } place }
            ? $" It leaves the merge queue and loses its place ({MergeQueueStatus.Ordinal(place)}).{Note(queue)}"
            : $" It leaves the merge queue.{Note(queue)}";
    }

    private static string Note(MergeQueueSettings queue) => string.IsNullOrWhiteSpace(queue.JoinNote) ? string.Empty : $" {queue.JoinNote.Trim()}";
}
