using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;

namespace DevOpsDeck.Phone.Lists;

/// <summary>A list of My work that can be opened whole.</summary>
public enum MyList
{
    ToReview,
    Mine,
    WorkItems,
    FailedRuns,
    Approvals,
}

/// <summary>Which of my work items a page shows.</summary>
public enum WorkFilter
{
    All,
    Working,
    NotStarted,
}

/// <summary>One list as My work knows it.</summary>
/// <param name="Rows">What is known, or null: not read, or it may not be read.</param>
/// <param name="IsNow">Read in this run of the app, and the last read did not fail.</param>
/// <param name="IsReading">A read is under way.</param>
/// <param name="IsFailed">The last read failed.</param>
public readonly record struct Known<T>(IReadOnlyList<T>? Rows, bool IsNow = false, bool IsReading = false, bool IsFailed = false);

/// <summary>One of the four numbers at the top.</summary>
/// <param name="List">The list a tap opens.</param>
/// <param name="Name">What is under the number.</param>
/// <param name="Count">The number, or null when it is not known: never 0 then.</param>
/// <param name="OrMore">Only so many are read, so there may be more.</param>
public sealed record MyNumber(MyList List, string Name, int? Count, bool OrMore = false);

/// <summary>A line of "Needs you".</summary>
public abstract record NeedLine;

public sealed record NeedApproval(ApprovalRow Approval) : NeedLine;

public sealed record NeedRun(RunRow Run) : NeedLine;

/// <summary>A pull request of mine that is stuck or ready.</summary>
/// <param name="Pull">The pull request.</param>
/// <param name="Reason">Why it is here, in words.</param>
/// <param name="Status">The colour and icon of the reason.</param>
public sealed record NeedMine(PullRequestRow Pull, string Reason, StatusKind Status) : NeedLine;

public sealed record NeedReview(PullRequestRow Pull) : NeedLine;

/// <summary>What a kind did not show: a tap opens the whole list.</summary>
public sealed record NeedMore(MyList List, string Words) : NeedLine;

/// <summary>
/// The My work page: the four numbers, what needs me and in which order, and what I work on. All from what the lists hold,
/// with no request of its own.
/// </summary>
/// <param name="Numbers">The four numbers.</param>
/// <param name="Lines">"Needs you", in its order, with the lines that stand for what is not shown.</param>
/// <param name="Count">How much needs me, also what is not shown.</param>
/// <param name="Nothing">What to say when there is no line: one calm sentence only when all was read; else null.</param>
/// <param name="Working">What I work on, at most <see cref="MaxWorking"/>.</param>
/// <param name="WorkingCount">How many there are in all; null when not known.</param>
/// <param name="WorkingSays">What to say when there is no row; else null.</param>
public sealed record MyWork(
    IReadOnlyList<MyNumber> Numbers,
    IReadOnlyList<NeedLine> Lines,
    int Count,
    string? Nothing,
    IReadOnlyList<WorkItemRow> Working,
    int? WorkingCount,
    string? WorkingSays)
{
    public const int MaxOfAKind = 3;
    public const int MaxReviews = 2;
    public const int MaxWorking = 5;

    public static MyWork Of(PhoneSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var (lists, runs) = (session.Lists, session.MyRuns);
        return Of(
            KnownOf(lists.ToReview), KnownOf(lists.Created), KnownOf(lists.WorkItems),
            KnownOf(runs.Approvals, runs.ShownApprovals), KnownOf(runs.Failed, runs.ShownFailed),
            runs.ApprovalsCut is not null);
    }

    internal static MyWork Of(
        Known<PullRequestRow> toReview,
        Known<PullRequestRow> mine,
        Known<WorkItemRow> workItems,
        Known<ApprovalRow> approvals,
        Known<RunRow> failed,
        bool approvalsCut = false)
    {
        List<MyNumber> numbers =
        [
            new(MyList.ToReview, "To review", toReview.Rows?.Count),
            new(MyList.Mine, "My PRs", mine.Rows?.Count),
            new(MyList.WorkItems, "Work items", workItems.Rows?.Count),
            new(MyList.FailedRuns, "Failed runs", failed.Rows?.Count, failed.Rows?.Count >= MyRuns.MaxFailed),
        ];

        var lines = new List<NeedLine>();
        var count = 0;
        Add(approvals.Rows ?? [], MaxOfAKind, a => new NeedApproval(a), MyList.Approvals, n => n == 1 ? "1 more approval" : $"{Text(n)} more approvals");
        Add(failed.Rows ?? [], MaxOfAKind, r => new NeedRun(r), MyList.FailedRuns, n => n == 1 ? "1 more failed run" : $"{Text(n)} more failed runs");

        var own = mine.Rows ?? [];
        Add(
            [.. own.Where(p => p.Stop is not null).OrderBy(p => p.Stop)],
            MaxOfAKind, p => new NeedMine(p, ReasonOf(p.Stop!.Value), p.Stop == PullRequestStop.WaitsForAuthor ? StatusKind.Waiting : StatusKind.Failed),
            MyList.Mine, n => n == 1 ? "1 more of yours is stuck" : $"{Text(n)} more of yours are stuck");

        // Ready is said of a read of now alone: a row kept after a failed refresh may no longer be.
        Add<PullRequestRow>(
            mine.IsNow ? [.. own.Where(p => p is { IsReady: true, Stop: null })] : [],
            MaxOfAKind, p => new NeedMine(p, "Approved, ready to complete", StatusKind.Succeeded),
            MyList.Mine, n => $"{Text(n)} more ready to complete");

        Add(
            [.. (toReview.Rows ?? []).OrderBy(p => p.CreatedAt ?? DateTimeOffset.MaxValue).ThenBy(p => p.Id)],
            MaxReviews, p => new NeedReview(p), MyList.ToReview, n => $"{Text(n)} more to review");

        var parts = new[]
        {
            (toReview.IsNow, toReview.IsReading, toReview.IsFailed),
            (mine.IsNow, mine.IsReading, mine.IsFailed),
            (approvals.IsNow, approvals.IsReading, approvals.IsFailed),
            (failed.IsNow, failed.IsReading, failed.IsFailed),
        };
        var allRead = parts.All(p => p.IsNow) && own.All(p => p.IsDetailed) && !approvalsCut;
        var nothing = lines.Count > 0 ? null
            : allRead ? "Nothing needs you."
            : parts.Any(p => p.IsReading) ? "Reading"
            : parts.Any(p => p.IsFailed) || approvalsCut || mine.IsNow ? "Not everything could be read, so something may still need you."
            : "Pull down to see whether something needs you.";

        var started = workItems.Rows?.Where(w => w.IsStarted == true).ToList() ?? [];
        var unknown = workItems.Rows?.Any(w => w.IsStarted is null) == true;
        var says = started.Count > 0 ? null
            : workItems.Rows is null ? workItems.IsReading ? "Reading" : workItems.IsFailed ? "Could not be read." : "Not read yet"
            : unknown ? "Pull down to read what you are working on."
            : workItems.Rows.Count == 0 ? "You have no open work items in the current sprints."
            : "You are not working on anything.";
        return new(
            numbers, lines, count, nothing, [.. started.Take(MaxWorking)],
            workItems.Rows is null || unknown ? null : started.Count, says);

        void Add<T>(IReadOnlyList<T> all, int max, Func<T, NeedLine> line, MyList list, Func<int, string> more)
        {
            count += all.Count;
            lines.AddRange(all.Take(max).Select(line));
            if (all.Count > max)
            {
                lines.Add(new NeedMore(list, more(all.Count - max)));
            }
        }
    }

    private static string ReasonOf(PullRequestStop stop) => stop switch
    {
        PullRequestStop.Conflicts => "Merge conflicts",
        PullRequestStop.ChecksFailed => "Checks failed",
        PullRequestStop.Rejected => "Rejected",
        _ => "Waiting for you as author",
    };

    private static Known<T> KnownOf<T>(Load<IReadOnlyList<T>> list) =>
        new(list.Value, IsNow(list), list.IsReading, list.Trouble is not null);

    // The runs show nothing of what may not be read any more, so nothing of it is counted either.
    private static Known<T> KnownOf<T>(Load<IReadOnlyList<T>> list, IReadOnlyList<T> shown) =>
        new(list.Value is null || list.Trouble?.Kind == TroubleKind.MissingScope ? null : shown, IsNow(list), list.IsReading, list.Trouble is not null);

    private static bool IsNow<T>(Load<T> list)
        where T : class => list is { Value: not null, Trouble: null, IsStored: false };

    private static string Text(int count) => count.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
