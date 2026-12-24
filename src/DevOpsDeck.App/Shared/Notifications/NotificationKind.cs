namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// What a notification is about. Each kind is owned by the slice whose list it reads (see <see cref="NotificationFeed"/>);
/// the names are the memory's and the log's, so never rename one (the memory of what was notified is kept by name).
/// </summary>
public enum NotificationKind
{
    /// <summary>A pull request newly needs my review (Pull requests slice, "I review" list).</summary>
    ReviewRequested,

    /// <summary>A new comment or vote by someone else on my pull request (Pull requests slice, "created by me" list).</summary>
    MyPullRequestActivity,

    /// <summary>A run of mine failed (Pipelines slice, my runs).</summary>
    MyRunFailed,

    /// <summary>A deploy approval newly waits for me (Pipelines slice, my approvals).</summary>
    ApprovalWaiting,

    /// <summary>A work item newly assigned to me, in the relevant sprints (Work items slice, my items).</summary>
    WorkItemAssigned,
}

/// <summary>The kinds in words: what Settings, the log and the summaries say.</summary>
public static class NotificationKinds
{
    /// <summary>Every kind, in the order Settings lists them.</summary>
    public static IReadOnlyList<NotificationKind> All { get; } =
    [
        NotificationKind.ReviewRequested,
        NotificationKind.MyPullRequestActivity,
        NotificationKind.MyRunFailed,
        NotificationKind.ApprovalWaiting,
        NotificationKind.WorkItemAssigned,
    ];

    /// <summary>The kind's stable name: the memory's key and the log's word (<c>review-requested</c>).</summary>
    public static string Name(NotificationKind kind) => kind switch
    {
        NotificationKind.ReviewRequested => "review-requested",
        NotificationKind.MyPullRequestActivity => "my-pull-request-activity",
        NotificationKind.MyRunFailed => "my-run-failed",
        NotificationKind.ApprovalWaiting => "approval-waiting",
        NotificationKind.WorkItemAssigned => "work-item-assigned",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Reads a kind's stable name (<see cref="Name"/>), exactly as written; false for anything else.</summary>
    public static bool TryParse(string? name, out NotificationKind kind)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), name, StringComparison.Ordinal))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    /// <summary>The switch's label in Settings.</summary>
    public static string Title(NotificationKind kind) => kind switch
    {
        NotificationKind.ReviewRequested => "A pull request needs my review",
        NotificationKind.MyPullRequestActivity => "Someone comments or votes on mine",
        NotificationKind.MyRunFailed => "My pipeline run fails",
        NotificationKind.ApprovalWaiting => "A deploy waits for my approval",
        NotificationKind.WorkItemAssigned => "A work item is assigned to me",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>When the kind fires, in one short line under its switch; <see cref="WhenItFires"/> has it exactly.</summary>
    public static string InShort(NotificationKind kind) => kind switch
    {
        NotificationKind.ReviewRequested => "Once per pull request, and again when your vote is cleared",
        NotificationKind.MyPullRequestActivity => "At most one per pull request each time the app checks",
        NotificationKind.MyRunFailed => "Not when it was cancelled, or already fixed by a later run",
        NotificationKind.ApprovalWaiting => "When it starts to wait for you",
        NotificationKind.WorkItemAssigned => "By someone else, in a sprint that home shows",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Exactly when the kind fires: Help's Notifications topic has the same words (a test compares them).</summary>
    public static string WhenItFires(NotificationKind kind) => kind switch
    {
        NotificationKind.ReviewRequested =>
            "When a pull request enters Needs my review: I am a reviewer by name, have not voted, and it is not a draft. Once per pull request, and once more each time my vote on it is cleared (a new push that resets votes, or by hand).",
        NotificationKind.MyPullRequestActivity =>
            "When someone else comments on, replies to or votes on a pull request I created. One notification per pull request per check.",
        NotificationKind.MyRunFailed =>
            "When a run requested for me fails, as home's Failed group shows it: not cancelled, partly succeeded, rejected by an approver, or already fixed by a later run. A retried run that fails again notifies again.",
        NotificationKind.ApprovalWaiting =>
            "When a deploy approval starts waiting for me (home's Waiting for my approval).",
        NotificationKind.WorkItemAssigned =>
            "When a work item in a sprint that home shows (one that is running, or still releasing by the release rhythm in the team profile) is newly assigned to me by someone else.",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The summary's title when one check finds more than <c>NotificationService.MaxSeparate</c> of a kind.</summary>
    public static string Summary(NotificationKind kind, int count) => kind switch
    {
        NotificationKind.ReviewRequested => $"{count} pull requests need your review",
        NotificationKind.MyPullRequestActivity => $"New comments or votes on {count} of your pull requests",
        NotificationKind.MyRunFailed => $"{count} of your runs failed",
        NotificationKind.ApprovalWaiting => $"{count} deploy approvals wait for you",
        NotificationKind.WorkItemAssigned => $"{count} work items were assigned to you",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
