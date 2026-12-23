using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Reactivates the selected resolved thread: <c>PATCH …/threads/{threadId}</c> with <c>{ "status": 1 }</c> (active).
/// Shortcut: Shift+E. Direct: sent at once, Undo sets the resolved status it had before (resolved, won't fix, closed or by
/// design) (<see cref="ThreadStatusChange"/>).
/// </summary>
public static class ReactivateThread
{
    /// <summary>Only on a thread that is not active or pending.</summary>
    public static ActionAvailability Check(ThreadSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (PullRequestRules.Closed(subject.PullRequest) is { } closed)
        {
            return closed;
        }

        return subject.Thread.IsUnresolved
            ? ActionAvailability.Unavailable($"It is {PullRequestRules.DescribeStatus(subject.Thread.Status).ToLowerInvariant()}, not resolved.")
            : ActionAvailability.Available;
    }

    /// <param name="connection">The active connection.</param>
    /// <param name="subject">The pull request and the thread.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    /// <param name="current">The thread's status as last read, by thread id, for Undo's check; null when not known.</param>
    public static ActionRequest Create(ActiveConnection connection, ThreadSubject subject, Action? refresh, Func<int, ThreadStatus?>? current = null) =>
        ThreadStatusChange.Create(connection, subject, ThreadStatus.Active, refresh, current);
}
