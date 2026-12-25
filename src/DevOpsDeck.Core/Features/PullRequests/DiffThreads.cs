using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Where a thread of a file shows in its diff.</summary>
public enum DiffThreadPlace
{
    /// <summary>Under the line it is anchored to (with a note when that line is another iteration's, not tracked here).</summary>
    Line,

    /// <summary>On the file as a whole (no line): above the first row.</summary>
    File,

    /// <summary>
    /// Not on this version's lines: on the file's old name, a left anchor against another base, or a line this version
    /// does not have. Above the first row, under "On an earlier version of this file", with the line it was written on.
    /// </summary>
    Earlier,
}

/// <summary>
/// The rules that put a file's threads in its diff (no Avalonia types). A thread is the file's when its
/// <c>threadContext.filePath</c> is the file's path (or, untracked, its path before a rename). Where it goes:
/// <list type="bullet">
/// <item>No line: on the file, above the first row.</item>
/// <item>
/// Tracked (<c>trackingCriteria</c> with an iteration above 0): its <c>threadContext</c> is the position Azure DevOps
/// tracked it to, placed under its last line on its side whatever iterations the criteria name; the <c>orig…</c> line
/// only gives "Moved from line N".
/// </item>
/// <item>
/// Untracked, right (changed side): under its last line. When it was written on another iteration than the latest, its
/// line number is that iteration's: it still goes there, with "written on iteration N, the line may have moved" (a line
/// near the right one beats a block at the top). Untracked, left (original side): only when its left iteration is the
/// base (1, or 0 when not sent, or the same as the right: "the common commit" as Microsoft Learn puts it), since the
/// diff's left side is the base.
/// </item>
/// <item>
/// "On an earlier version of this file", above the rows: another path (the file's old name), a left anchor against
/// another base, and a line this version does not have.
/// </item>
/// </list>
/// Lines under threads are kept out of gaps (<see cref="Pins"/>), so a thread in an unchanged run shows its line with
/// context.
/// </summary>
public static class DiffThreads
{
    /// <summary>The heading above the threads of an earlier version.</summary>
    public const string EarlierHeading = "On an earlier version of this file";

    /// <summary>Whether a thread belongs to the diff of <paramref name="file"/>.</summary>
    public static bool IsOn(PullRequestThread thread, ChangedFile file)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(file);
        return thread.FilePath is { } path && (string.Equals(path, file.Path, StringComparison.Ordinal)
            || (file.OriginalPath is { } original && string.Equals(path, original, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where a thread goes in a diff of the latest iteration, <paramref name="latestIteration"/> (0: unknown): on the file
    /// (no line), earlier (another path, or a left anchor against another base than the diff's), else on its line, also
    /// when it was written on another iteration and not tracked (<see cref="OtherIteration"/>).
    /// </summary>
    public static DiffThreadPlace Classify(PullRequestThread thread, ChangedFile file, int latestIteration, bool linesUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(file);
        if (thread.Anchor is not { } anchor)
        {
            return DiffThreadPlace.File;
        }

        // Tracked to an iteration newer than the content shown: its line numbers are not this diff's.
        if (linesUnknown)
        {
            return DiffThreadPlace.Earlier;
        }

        if (!string.Equals(thread.FilePath, file.Path, StringComparison.Ordinal))
        {
            return DiffThreadPlace.Earlier;
        }

        // Since my last review: the left side is the file as reviewed, while a left anchor (tracked or not) is on the
        // original of "All changes", so it is listed with the file rather than put on a wrong line.
        if (file.Since is not null && anchor.Side == DiffSide.Left)
        {
            return DiffThreadPlace.Earlier;
        }

        // Tracked (trackingCriteria): threadContext holds the position Azure DevOps tracked it to, which is the one to
        // place, whatever iterations the criteria carry (they may name an iteration that
        // is not the latest). The orig… values only say where it moved from (LineText).
        if (thread.Tracking is not null)
        {
            return DiffThreadPlace.Line;
        }

        // Untracked: a left (original side) anchor is on the base only when its left iteration is the base, as the diff's
        // left side is.
        if (anchor.Side == DiffSide.Left && anchor.FirstIteration > 1 && anchor.FirstIteration != anchor.SecondIteration)
        {
            return DiffThreadPlace.Earlier;
        }

        // A right anchor of another iteration (written there and not tracked, as Azure DevOps answered) still goes on
        // its line, with a note that the line may have moved (LineText); Place sends a line this version lacks to the top.
        return DiffThreadPlace.Line;
    }

    /// <summary>The lines that must show for the threads under a line (their last lines).</summary>
    public static IReadOnlyList<DiffPosition> Pins(IEnumerable<PullRequestThread> threads, ChangedFile file, int latestIteration, bool linesUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(threads);
        return [.. threads
            .Where(t => IsOn(t, file) && t.Anchor is not null && Classify(t, file, latestIteration, linesUnknown) == DiffThreadPlace.Line)
            .SelectMany(t => (DiffPosition[])[new(t.Anchor!.Side, t.Anchor.StartLine), new(t.Anchor.Side, t.Anchor.EndLine)])];
    }

    /// <summary>
    /// What a thread at <paramref name="place"/> says about where it is: <c>On the file</c>, <c>Line 12 in iteration 1</c>,
    /// <c>Line 80, past the end of this version</c>; on its line only what the line alone does not say, or null.
    /// </summary>
    public static string? PlaceText(DiffThreadPlace place, PullRequestThread thread, ChangedFile file, int latestIteration, bool linesUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(file);
        return place switch
        {
            DiffThreadPlace.File => "On the file",
            DiffThreadPlace.Earlier => linesUnknown && thread.Anchor is not null
                ? "Its line shows once the new changes are read"
                : EarlierText(thread, file, latestIteration),
            DiffThreadPlace.Line => LineText(thread, latestIteration),
        };
    }

    /// <summary>
    /// The iteration an untracked right-side thread's lines are of, when it is not <paramref name="latestIteration"/>:
    /// written on another iteration and returned with no tracked position (no <c>trackingCriteria</c>), so its line number
    /// is that iteration's and may have moved. 0 for a tracked thread (its <c>threadContext</c> is the tracked position),
    /// when its lines are the latest's, when it has no iteration, when the latest is unknown, and for the original side
    /// (the base, which iterations do not change).
    /// </summary>
    public static int OtherIteration(PullRequestThread thread, int latestIteration)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (thread.Tracking is not null || thread.Anchor is not { Side: DiffSide.Right } anchor || latestIteration <= 0)
        {
            return 0;
        }

        return anchor.SecondIteration > 0 && anchor.SecondIteration != latestIteration ? anchor.SecondIteration : 0;
    }

    /// <summary>
    /// What a thread on its line says that the line alone does not: a range of lines, the original side, or the line it was
    /// written on before Azure DevOps tracked it here; else null.
    /// </summary>
    public static string? LineText(PullRequestThread thread, int latestIteration = 0)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (thread.Anchor is not { } anchor)
        {
            return null;
        }

        var parts = new List<string>();
        if (anchor.EndLine > anchor.StartLine)
        {
            parts.Add($"Lines {anchor.StartLine.ToString(CultureInfo.InvariantCulture)}–{anchor.EndLine.ToString(CultureInfo.InvariantCulture)}");
        }

        if (anchor.Side == DiffSide.Left)
        {
            parts.Add("on the original");
        }

        if (thread.Tracking is { OriginalLine: { } original } && original != anchor.StartLine)
        {
            parts.Add($"moved from line {original.ToString(CultureInfo.InvariantCulture)}");
        }

        if (OtherIteration(thread, latestIteration) is > 0 and var other)
        {
            parts.Add($"written on iteration {other.ToString(CultureInfo.InvariantCulture)}, the line may have moved");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var text = string.Join(", ", parts);
        return string.Concat(text[..1].ToUpperInvariant(), text[1..]);
    }

    // Where a thread of an earlier version was: "Line 12 in iteration 1", "Line 80, past the end of this version", and the
    // file it was on when that is another path.
    private static string EarlierText(PullRequestThread thread, ChangedFile file, int latestIteration)
    {
        var anchor = thread.Anchor;
        if (file.Since is not null && anchor is { Side: DiffSide.Left })
        {
            return $"Line {anchor.EndLine.ToString(CultureInfo.InvariantCulture)} of the original, as All changes shows it";
        }

        var line = thread.Tracking?.OriginalLine ?? anchor?.EndLine;
        var lineText = line is { } l ? $"Line {l.ToString(CultureInfo.InvariantCulture)}" : "A line";
        var side = anchor?.Side == DiffSide.Left ? " of the original" : string.Empty;
        // An original-side line against another base names that base; any other line the iteration it is of.
        var (first, second) = thread.Tracking is { SecondIteration: > 0 } t ? (t.FirstIteration, t.SecondIteration) : (anchor?.FirstIteration ?? 0, anchor?.SecondIteration ?? 0);
        var iteration = anchor?.Side == DiffSide.Left ? (first > 1 && first != second ? first : 0) : second;
        var where = iteration > 0 && iteration != latestIteration
            ? $"{lineText}{side} in iteration {iteration.ToString(CultureInfo.InvariantCulture)}"
            : $"{lineText}{side}, past the end of this version";
        var path = thread.Tracking?.OriginalPath ?? thread.FilePath;
        return path is not null && !string.Equals(path, file.Path, StringComparison.Ordinal)
            ? $"{where}, on {path.TrimStart('/')}"
            : where;
    }
}
