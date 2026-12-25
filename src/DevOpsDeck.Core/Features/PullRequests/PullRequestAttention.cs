using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What needs attention first on a pull request, in words: at most <see cref="MaxLines"/> lines, the most important first,
/// whose status gives the colour. Only what was read is said.
/// </summary>
/// <param name="Status">The first line's status.</param>
/// <param name="Lines">The lines.</param>
public sealed record PullRequestAttention(StatusKind Status, IReadOnlyList<string> Lines)
{
    public const int MaxLines = 3;

    private const int MaxNames = 2;

    /// <summary>The first line.</summary>
    public string Title => Lines[0];

    /// <summary>The lines under it, or null.</summary>
    public string? Detail => Lines.Count > 1 ? string.Join('\n', Lines.Skip(1)) : null;

    /// <summary>What <paramref name="pr"/> says, or null when nothing is known or needs attention.</summary>
    /// <param name="pr">The pull request.</param>
    /// <param name="checks">Its checks as the pane shows them (one queued again here is waiting).</param>
    /// <param name="now">What ages are counted to.</param>
    /// <param name="queue">The Merge queue page's own words for its place, which always show; null: the queue's standing.</param>
    public static PullRequestAttention? Of(PullRequestSnapshot pr, IReadOnlyList<CheckRow> checks, DateTimeOffset now, PullRequestQueueWords? queue = null)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(checks);

        // Nothing else matters once it is closed, or before it is published. The queue's page still says how it left.
        if (Alone(pr) is { } alone)
        {
            return new(alone.Status, queue is null ? [alone.Text] : [alone.Text, queue.InOneLine]);
        }

        var lines = new List<(StatusKind Status, string Text)>();
        if (pr.HasConflicts)
        {
            lines.Add((StatusKind.Failed, $"Merge conflicts with {pr.TargetBranch}"));
        }

        var required = checks.Where(c => c.IsBlocking).ToList();
        Add(lines, Stopped(required));
        Add(lines, Refused(pr));
        if (PullRequestPresenter.WaitingForText(pr) is { } waits)
        {
            lines.Add((StatusKind.Waiting, waits));
        }

        Add(lines, Running(required));
        var stops = lines.Count;
        if (queue is not null)
        {
            // Its place always shows: first when the queue is what it waits for, else after what stops it.
            var place = lines.Count <= MaxLines - queue.Lines.Count ? queue.Lines : [queue.InOneLine];
            lines = [.. lines.Take(MaxLines - 1), .. place.Select(line => (queue.Status, line))];
        }
        else if (MergeQueueState.Of(pr) is { } state)
        {
            lines.Add((ToStatus(state.Tone), state.Describe(now)));
        }

        if (stops == 0 && pr is { DetailsLoaded: true, ReviewState: ReviewState.Approved })
        {
            lines.Add((StatusKind.Succeeded, required.Count switch
            {
                0 => "Approved",
                1 => "Approved, and the required check passed",
                _ => $"Approved, and all {Text(required.Count)} required checks passed",
            }));
        }

        return lines.Count == 0 ? null : new(lines[0].Status, [.. lines.Take(MaxLines).Select(line => line.Text)]);
    }

    /// <summary>A badge's tone as a status.</summary>
    public static StatusKind ToStatus(BadgeTone tone) => tone switch
    {
        BadgeTone.Succeeded => StatusKind.Succeeded,
        BadgeTone.Failed => StatusKind.Failed,
        BadgeTone.Running => StatusKind.Running,
        BadgeTone.Waiting => StatusKind.Waiting,
        BadgeTone.Neutral or BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate or BadgeTone.Draft => StatusKind.Neutral,
    };

    private static void Add(List<(StatusKind, string)> lines, (StatusKind, string)? line)
    {
        if (line is { } value)
        {
            lines.Add(value);
        }
    }

    private static (StatusKind Status, string Text)? Alone(PullRequestSnapshot pr) => pr switch
    {
        { State: PullRequestState.Completed } => (StatusKind.Succeeded, "Completed" + On(pr.ClosedAt)),
        { State: PullRequestState.Abandoned } => (StatusKind.Neutral, "Abandoned" + On(pr.ClosedAt)),
        { IsDraft: true, CreatedByMe: true } => (StatusKind.Neutral, "Your draft, not published yet"),
        { IsDraft: true } => (StatusKind.Neutral, $"A draft that {pr.Author} has not published yet"),
        { State: PullRequestState.Active } => null,
    };

    private static string On(DateTimeOffset? at) =>
        at is { } time ? $" on {time.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" : string.Empty;

    // An expired build counts as expired whatever its old status, as in the line above the checks.
    private static (StatusKind, string)? Stopped(List<CheckRow> required)
    {
        var failed = required.Where(c => !c.IsExpired && c.Status == StatusKind.Failed).ToList();
        var expired = required.Where(c => c.IsExpired).ToList();
        return failed.Count == 0
            ? expired.Count == 0 ? null : (StatusKind.Waiting, Checks(expired, required.Count, "expired"))
            : (StatusKind.Failed, expired.Count == 0 ? Checks(failed, required.Count, "failed") : $"{Checks(failed, required.Count, "failed")} · {Text(expired.Count)} expired");
    }

    private static (StatusKind, string)? Running(List<CheckRow> required)
    {
        var running = required.Where(c => !c.IsExpired && c.Status == StatusKind.Running).ToList();
        var waiting = required.Where(c => !c.IsExpired && c.Status == StatusKind.Waiting).ToList();
        return running.Count == 0
            ? waiting.Count == 0 ? null : (StatusKind.Waiting, Checks(waiting, required.Count, "waiting"))
            : (StatusKind.Running, waiting.Count == 0 ? Checks(running, required.Count, "running") : $"{Checks(running, required.Count, "running")} · {Text(waiting.Count)} waiting");
    }

    // "Required check failed: orders-api CI", "2 of 5 required checks failed: orders-api CI, sonar".
    private static string Checks(List<CheckRow> which, int required, string what)
    {
        var names = string.Join(", ", which.Take(MaxNames).Select(c => c.Name));
        var more = which.Count > MaxNames ? $" and {Text(which.Count - MaxNames)} more" : string.Empty;
        return required == 1 ? $"Required check {what}: {names}" : $"{Text(which.Count)} of {Text(required)} required checks {what}: {names}{more}";
    }

    // Those who reject it, then those who wait for its author; a declined reviewer does not count (PullRequestRules.Review).
    private static (StatusKind, string)? Refused(PullRequestSnapshot pr)
    {
        var against = pr.Reviewers.Where(r => !r.HasDeclined && r.Vote < PullRequestRules.NoVote).ToList();
        var rejected = against.Where(r => r.Vote <= PullRequestRules.Rejected).ToList();
        var waiting = against.Except(rejected).ToList();
        var parts = new List<string>();
        if (rejected.Count > 0)
        {
            parts.Add($"Rejected by {Names(rejected)}");
        }

        if (waiting.Count > 0)
        {
            var one = waiting is [{ IsMe: false }];
            var mine = waiting.Any(r => r.IsMe);
            var author = !pr.CreatedByMe ? $"the author, {pr.Author}" : mine ? "the author" : "you, the author";
            parts.Add($"{(mine ? WordText.Capital(Names(waiting)) : Names(waiting))} {(one ? "waits" : "wait")} for {author}");
        }

        return parts.Count == 0 ? null : (rejected.Count > 0 ? StatusKind.Failed : StatusKind.Waiting, string.Join(" · ", parts));

        static string Names(List<ReviewerSnapshot> who) => WordText.Join([.. who.OrderByDescending(r => r.IsMe).Select(r => r.IsMe ? "you" : r.Name)]);
    }

    private static string Text(int count) => count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>How the Merge queue page names a pull request's place.</summary>
/// <param name="Status">The queue's status.</param>
/// <param name="Line">What the queue says of it.</param>
/// <param name="Note">Which queue, and since when; null when not known.</param>
/// <param name="IsPriority">The queue has priority on it.</param>
public sealed record PullRequestQueueWords(StatusKind Status, string Line, string? Note, bool IsPriority)
{
    internal IReadOnlyList<string> Lines => Note is null ? [Line] : [Line, Note];

    internal string InOneLine => string.Join(" · ", Lines);
}
