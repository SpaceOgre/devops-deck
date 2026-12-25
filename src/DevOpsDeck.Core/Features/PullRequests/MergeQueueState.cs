using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Where a pull request stands with the merge queue.</summary>
public enum MergeQueueStanding
{
    /// <summary>In the queue with a place: it holds up the ones behind it.</summary>
    Placed,

    /// <summary>In the queue without a place: waiting for something, or with a text the profile does not describe.</summary>
    Waiting,

    /// <summary>
    /// Auto-complete set and published, but the queue's latest status does not say where it is now: there is none, it says
    /// left or removed (it may have been put back since), or it is older than when it joined. That status is still shown.
    /// </summary>
    NotPickedUp,

    /// <summary>In the queue, but its statuses could not be read: where it stands is not known.</summary>
    NotKnown,

    /// <summary>The queue removed it (the profile says so of its status), and auto-complete is not known to be set again since.</summary>
    Removed,

    /// <summary>
    /// Out of the queue as far as auto-complete goes, and the queue's latest status is a failure the profile does not
    /// describe: shown as posted, since the queue's own check is left out of the checks.
    /// </summary>
    Failed,
}

/// <summary>
/// A pull request's merge queue standing, as rows, panes and the Merge queue page show it. A pull request is in the queue
/// when it is active, published and has auto-complete set (what a merge queue commonly goes by), even
/// before the queue posts on it; the queue's status says where. A place on a pull request whose auto-complete was
/// cancelled is not shown (it left the queue); a removal is, and stays in the line until the queue posts again.
/// </summary>
/// <param name="Standing">Where it stands.</param>
/// <param name="Place">Its place, when placed.</param>
/// <param name="Activity">What the queue says it is doing, or the app's own words without a status that counts.</param>
/// <param name="Tone">The badge's tone, from the status's state and what the profile says it means.</param>
/// <param name="IsPriority">The queue's text says priority, or it carries the profile's priority label.</param>
/// <param name="Status">The queue's latest status.</param>
public sealed record MergeQueueState(MergeQueueStanding Standing, int? Place, string Activity, BadgeTone Tone, bool IsPriority, MergeQueuePlace Status)
{
    /// <summary>What a pull request in the queue without a status that counts says.</summary>
    public const string NotPickedUpText = "Not yet picked up by the queue";

    /// <summary>The same where the profile does not say what puts one in the queue, so it may not be in it.</summary>
    public const string NoStatusText = "No status from the queue yet";

    /// <summary>As <see cref="NoStatusText"/>, when the queue's latest status says left or removed.</summary>
    public const string NoNewerStatusText = "No newer status from the queue";

    /// <summary>What a pull request in the queue whose statuses could not be read says.</summary>
    public const string NotKnownText = "Where it stands is not known: its statuses could not be read";

    /// <summary>In the queue (any standing but removed and failed).</summary>
    public bool IsInQueue => Standing is not (MergeQueueStanding.Removed or MergeQueueStanding.Failed);

    /// <summary>The standing; null when the queue's status was not read, or the pull request is not in the queue.</summary>
    public static MergeQueueState? Of(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        if (pr.MergeQueue is not { } status)
        {
            return null;
        }

        // Left or removed after auto-complete was last set, where both times are known (the Merge queue page reads the
        // latter): it is out of the queue, as without auto-complete.
        var isOut = status.Kind is MergeQueueStatusKind.Removed or MergeQueueStatusKind.NotInQueue && status.Since > status.Joined;
        if (!IsQueuedByAutoComplete(pr) || isOut)
        {
            // Only while it is still active (a completed or abandoned one keeps its last status but is done).
            MergeQueueStanding? ended = pr.State != PullRequestState.Active ? null
                : status.Kind == MergeQueueStatusKind.Removed ? MergeQueueStanding.Removed
                : status is { Kind: MergeQueueStatusKind.InQueue, IsFailed: true } ? MergeQueueStanding.Failed
                : null;
            return ended is { } standing ? new MergeQueueState(standing, null, status.Activity, BadgeTone.Failed, false, status) : null;
        }

        if (status.Kind == MergeQueueStatusKind.NotRead)
        {
            return new MergeQueueState(MergeQueueStanding.NotKnown, null, NotKnownText, BadgeTone.Neutral, status.HasPriority, status);
        }

        // A status posted before it last joined (auto-complete cancelled and set again since) is from its earlier stay:
        // it waits for the queue's next run. Only where that time is known, and is when it joined.
        var stale = !status.IsJoiningUnsaid && status.Since < status.Joined;
        if (status.Kind != MergeQueueStatusKind.InQueue || stale)
        {
            // No status yet, or one that says left or removed: with auto-complete set it may have been put back since, so
            // it is not called removed before the queue posts again. Describe says that last word beside this text.
            var text = !status.IsJoiningUnsaid ? NotPickedUpText : status.Sentence is null ? NoStatusText : NoNewerStatusText;
            return new MergeQueueState(MergeQueueStanding.NotPickedUp, null, text, BadgeTone.Neutral, status.HasPriority, status);
        }

        return status.Place is { } place
            ? new MergeQueueState(MergeQueueStanding.Placed, place, status.Activity, PlacedTone(status), status.HasPriority, status)
            : new MergeQueueState(MergeQueueStanding.Waiting, null, status.Activity, WaitingTone(status), status.HasPriority, status);
    }

    /// <summary>Active, published and auto-complete set: what puts a pull request in the queue.</summary>
    public static bool IsQueuedByAutoComplete(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return pr.State == PullRequestState.Active && !pr.IsDraft && pr.AutoCompleteSetBy is not null;
    }

    /// <summary>
    /// The text rows and panes show: the queue's own sentence as posted, named as the merge queue's when the profile does
    /// not describe it; the app's own only while there is none that counts, followed by the queue's last word and its age at
    /// <paramref name="now"/> (<c>Not yet picked up by the queue. Its last word, 2h ago: No ticket</c>).
    /// </summary>
    public string Describe(DateTimeOffset now) => Standing switch
    {
        MergeQueueStanding.NotPickedUp when Status.Sentence is { } last =>
            $"{Activity}. Its last word{(Status.Since is { } since ? $", {TimeText.Ago(since, now)}" : string.Empty)}: {last}",
        MergeQueueStanding.NotPickedUp or MergeQueueStanding.NotKnown => Activity,
        MergeQueueStanding.Failed => $"Merge queue: {Status.Sentence ?? Activity}",
        MergeQueueStanding.Waiting when Status.IsAsWritten => $"Merge queue: {Status.Sentence ?? Activity}",
        MergeQueueStanding.Placed or MergeQueueStanding.Waiting or MergeQueueStanding.Removed => Status.Sentence ?? Activity,
    };

    /// <summary>The row badge's text: "Queue 2nd", "Queue", "Removed from queue", "Queue failed".</summary>
    public string BadgeText => Standing switch
    {
        MergeQueueStanding.Placed => $"Queue {MergeQueueStatus.Ordinal(Place!.Value)}",
        MergeQueueStanding.Removed => "Removed from queue",
        MergeQueueStanding.Failed => "Queue failed",
        MergeQueueStanding.Waiting or MergeQueueStanding.NotPickedUp or MergeQueueStanding.NotKnown => "Queue",
    };

    /// <summary>The badge's compact text: "2nd", "Q".</summary>
    public string CompactText => Place is { } place ? MergeQueueStatus.Ordinal(place) : "Q";

    /// <summary>The tone of a status by itself, whatever the pull request's auto-complete says.</summary>
    internal static BadgeTone ToneOf(MergeQueuePlace status) => status.Kind switch
    {
        MergeQueueStatusKind.Removed => BadgeTone.Failed,
        MergeQueueStatusKind.InQueue => status.Place is not null ? PlacedTone(status) : WaitingTone(status),
        MergeQueueStatusKind.NotInQueue or MergeQueueStatusKind.NoStatus or MergeQueueStatusKind.NotRead => BadgeTone.Neutral,
    };

    /// <summary>The dot of a tone, where a list shows one beside the words.</summary>
    internal static StatusKind StatusOf(BadgeTone tone) => tone switch
    {
        BadgeTone.Succeeded => StatusKind.Succeeded,
        BadgeTone.Running => StatusKind.Running,
        BadgeTone.Failed => StatusKind.Failed,
        BadgeTone.Waiting => StatusKind.Waiting,
        BadgeTone.Neutral or BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate or BadgeTone.Draft => StatusKind.Neutral,
    };

    private static BadgeTone PlacedTone(MergeQueuePlace status) =>
        status.IsFailed ? BadgeTone.Failed
        : status.IsSucceeded ? BadgeTone.Succeeded
        : status.IsWaitingItsTurn ? BadgeTone.Waiting
        : BadgeTone.Running;

    private static BadgeTone WaitingTone(MergeQueuePlace status) =>
        status.IsFailed ? BadgeTone.Failed
        : status.IsAsWritten ? BadgeTone.Neutral
        : BadgeTone.Waiting;
}
