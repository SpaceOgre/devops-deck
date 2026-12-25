using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A thread's status set to another: <c>PATCH …/threads/{threadId}</c> with <c>{ "status": n }</c>, the request Resolve,
/// Reactivate and their Undo all send. Direct (undone in one step by the same person):
/// sent at once, the toast offers Undo, which sets the status the thread had before. A thread whose status Azure DevOps
/// did not say (<see cref="ThreadStatus.Unknown"/>) has no status to go back to, so that change is asked first instead.
/// The PATCH cannot test what the server holds (threads have no revision), so Undo is narrowed where the app can tell: no
/// Undo when the answer says another status than the one sent, and Undo refused when a read since shows the thread with
/// a third status, neither the one this action left nor the one Undo sets (someone changed it). A change made by someone else after the last read is not
/// seen: Undo then sets the earlier status over it.
/// </summary>
internal static class ThreadStatusChange
{
    /// <summary>The request that sets <paramref name="subject"/>'s thread to <paramref name="to"/>, with the way back.</summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="subject">The pull request and the thread as last read.</param>
    /// <param name="to">The status to set.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    /// <param name="current">The thread's status as last read when Undo is pressed (by thread id), or null when not read.</param>
    public static ActionRequest Create(ActiveConnection connection, ThreadSubject subject, ThreadStatus to, Action? refresh, Func<int, ThreadStatus?>? current = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var (pr, thread) = (subject.PullRequest, subject.Thread);
        var from = thread.Status;
        var status = Dto(to);
        var request = WriteRequest.Json(connection.Http, "PATCH", GitClient.ThreadPath(connection.Project, pr.RepositoryId, pr.Id, thread.Id), GitClient.ThreadStatusBody(status), AdoJsonContext.Default.ThreadStatusUpdate);
        var about = pr.About;
        var name = to is ThreadStatus.Active or ThreadStatus.Pending ? PullRequestActions.ReactivateThread.Name : PullRequestActions.ResolveThread.Name;
        async Task Send(CancellationToken ct)
        {
            var answer = await connection.Git.SetThreadStatusAsync(connection.Project, pr.RepositoryId, pr.Id, thread.Id, status, ct);
            if (answer.Status != CommentThreadStatus.Unknown && answer.Status != status)
            {
                throw new ActionDoneWithoutUndoException(
                    $"Sent, but Azure DevOps answered that {thread.Name} (!{pr.Id}) is {PullRequestRules.DescribeStatus(PullRequestRules.StatusOf(answer.Status))}, "
                        + "not what was sent; so Undo is not offered.");
            }
        }

        var done = to switch
        {
            ThreadStatus.Fixed => $"Resolved {thread.Name} (!{pr.Id}).",
            ThreadStatus.Active => $"Reactivated {thread.Name} (!{pr.Id}).",
            ThreadStatus.Unknown or ThreadStatus.Pending or ThreadStatus.WontFix or ThreadStatus.Closed or ThreadStatus.ByDesign => $"Set {thread.Name} (!{pr.Id}) back to {PullRequestRules.DescribeStatus(to)}.",
        };

        if (from == ThreadStatus.Unknown)
        {
            // No status to go back to: asked first, as before.
            return ActionRequest.ForWrite(
                $"Set {thread.Name} (!{pr.Id}) to {PullRequestRules.DescribeStatus(to)}?",
                $"Azure DevOps did not say its status, so the app could not set it back afterwards. It becomes {PullRequestRules.DescribeStatus(to)}.",
                request,
                about,
                to == ThreadStatus.Fixed ? "Resolve" : "Reactivate",
                Send) with
            {
                Name = name,
                SuccessMessage = done,
                Refresh = refresh,
            };
        }

        return ActionRequest.ForDirectWrite(
            name,
            done,
            request,
            about,
            Send,
            // A read since that shows a third status: someone changed it after this action. One that shows the earlier
            // status again needs nothing refused (Undo sets what is there; the fixtures, which never change, read so).
            () => current?.Invoke(thread.Id) is { } now && now != to && now != from && now != ThreadStatus.Unknown
                ? Refused(connection, subject, name, request, now, to)
                : Create(connection, subject with { Thread = thread with { Status = to } }, from, refresh, current)) with
        {
            Refresh = refresh,
        };
    }

    // Undo when a read since shows the thread changed after this action: a direct request whose send refuses before
    // anything goes out, so the toast says why and offers no further Undo.
    private static ActionRequest Refused(ActiveConnection connection, ThreadSubject subject, string name, WriteRequest request, ThreadStatus now, ThreadStatus left)
    {
        var (pr, thread) = (subject.PullRequest, subject.Thread);
        var why = $"Undo was not sent: {thread.Name} (!{pr.Id}) is {PullRequestRules.DescribeStatus(now)} now, not "
            + $"{PullRequestRules.DescribeStatus(left)} as you left it, so someone changed it since.";
        return ActionRequest.ForDirectWrite(
            name,
            why,
            request,
            pr.About,
            _ => throw new ActionFailedException(why),
            () => Create(connection, subject, left, null));
    }

    private static CommentThreadStatus Dto(ThreadStatus status) => status switch
    {
        ThreadStatus.Active => CommentThreadStatus.Active,
        ThreadStatus.Pending => CommentThreadStatus.Pending,
        ThreadStatus.Fixed => CommentThreadStatus.Fixed,
        ThreadStatus.WontFix => CommentThreadStatus.WontFix,
        ThreadStatus.Closed => CommentThreadStatus.Closed,
        ThreadStatus.ByDesign => CommentThreadStatus.ByDesign,
        ThreadStatus.Unknown => throw new ArgumentOutOfRangeException(nameof(status), status, "A thread is never set to no status."),
    };
}
