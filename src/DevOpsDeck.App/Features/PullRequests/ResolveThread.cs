using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Resolves the selected thread: <c>PATCH …/threads/{threadId}</c> with <c>{ "status": 2 }</c> (fixed), the status the
/// web's Resolve button sets. Won't fix, Closed and By design are not offered: they count as resolved too, and the
/// browser has them. Shortcut: E. Direct: sent at once, Undo sets the status it had before (active or pending)
/// (<see cref="ThreadStatusChange"/>).
/// </summary>
public static class ResolveThread
{
    /// <summary>Only on an active or pending thread.</summary>
    public static ActionAvailability Check(ThreadSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (PullRequestRules.Closed(subject.PullRequest) is { } closed)
        {
            return closed;
        }

        return subject.Thread.IsUnresolved
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"It is already {PullRequestRules.DescribeStatus(subject.Thread.Status).ToLowerInvariant()}.");
    }

    /// <param name="connection">The active connection.</param>
    /// <param name="subject">The pull request and the thread.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    /// <param name="current">The thread's status as last read, by thread id, for Undo's check; null when not known.</param>
    public static ActionRequest Create(ActiveConnection connection, ThreadSubject subject, Action? refresh, Func<int, ThreadStatus?>? current = null) =>
        ThreadStatusChange.Create(connection, subject, ThreadStatus.Fixed, refresh, current);
}
