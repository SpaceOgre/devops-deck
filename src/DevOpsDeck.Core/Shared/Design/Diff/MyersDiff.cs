using System.Diagnostics;

namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>One run of a diff between two sequences: items equal on both sides, or only in the old or the new one.</summary>
/// <param name="Kind">What the run is.</param>
/// <param name="OldStart">Where it starts in the old sequence (for an insertion: where the new items go).</param>
/// <param name="NewStart">Where it starts in the new sequence (for a deletion: where the old items were).</param>
/// <param name="Length">How many items.</param>
public readonly record struct DiffSpan(DiffSpanKind Kind, int OldStart, int NewStart, int Length);

/// <summary>What a <see cref="DiffSpan"/> is.</summary>
public enum DiffSpanKind
{
    Equal,
    Deleted,
    Inserted,
}

/// <summary>
/// Eugene Myers' O(ND) difference algorithm with the linear-space refinement ("An O(ND) Difference Algorithm and Its
/// Variations", 1986): the shortest edit script between two sequences of integers (lines or words, interned). Written
/// here rather than taken from a package so it can stop: it checks <see cref="CancellationToken"/> as it goes, and a
/// part that takes longer than its time budget is given up as "all of it changed" (still a correct diff, only not the
/// shortest), so two unrelated 20,000-line files never keep a thread busy for long. It runs off the UI thread.
/// </summary>
public static class MyersDiff
{
    /// <summary>How long one comparison may search before what is left is shown as replaced.</summary>
    public static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(3);

    /// <summary>The runs that turn <paramref name="oldItems"/> into <paramref name="newItems"/>, in order, covering both.</summary>
    public static IReadOnlyList<DiffSpan> Compute(
        ReadOnlySpan<int> oldItems, ReadOnlySpan<int> newItems, TimeSpan? budget = null, CancellationToken cancellationToken = default)
    {
        var a = oldItems.ToArray();
        var b = newItems.ToArray();

        // matchOf[i] is the index in b that a[i] is matched with, or -1.
        var matchOf = new int[a.Length];
        Array.Fill(matchOf, -1);
        var watch = Stopwatch.StartNew();
        var limit = budget ?? TimeBudget;
        var work = new Stack<(int ALo, int AHi, int BLo, int BHi)>();
        work.Push((0, a.Length, 0, b.Length));
        while (work.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (aLo, aHi, bLo, bHi) = work.Pop();

            // Common prefix and suffix.
            while (aLo < aHi && bLo < bHi && a[aLo] == b[bLo])
            {
                matchOf[aLo++] = bLo++;
            }

            while (aLo < aHi && bLo < bHi && a[aHi - 1] == b[bHi - 1])
            {
                matchOf[--aHi] = --bHi;
            }

            if (aLo == aHi || bLo == bHi || watch.Elapsed > limit)
            {
                continue;
            }

            if (MiddleSnake(a, aLo, aHi, b, bLo, bHi, () => watch.Elapsed > limit, cancellationToken) is not var (x, y)
                || (x == aLo && y == bLo) || (x == aHi && y == bHi))
            {
                // Nothing in common, no split that makes progress, or no time left: all of it changed.
                continue;
            }

            work.Push((x, aHi, y, bHi));
            work.Push((aLo, x, bLo, y));
        }

        return Spans(matchOf, b.Length);
    }

    // The runs from the matches: equal where both advance together, else deleted then inserted.
    private static List<DiffSpan> Spans(int[] matchOf, int newLength)
    {
        var spans = new List<DiffSpan>();
        int i = 0, j = 0;
        while (i < matchOf.Length || j < newLength)
        {
            var deletedFrom = i;
            while (i < matchOf.Length && matchOf[i] < 0)
            {
                i++;
            }

            if (i > deletedFrom)
            {
                spans.Add(new DiffSpan(DiffSpanKind.Deleted, deletedFrom, j, i - deletedFrom));
            }

            var nextNew = i < matchOf.Length ? matchOf[i] : newLength;
            if (nextNew > j)
            {
                spans.Add(new DiffSpan(DiffSpanKind.Inserted, i, j, nextNew - j));
                j = nextNew;
            }

            var equalFrom = i;
            while (i < matchOf.Length && matchOf[i] == j)
            {
                i++;
                j++;
            }

            if (i > equalFrom)
            {
                spans.Add(new DiffSpan(DiffSpanKind.Equal, equalFrom, j - (i - equalFrom), i - equalFrom));
            }
        }

        return spans;
    }

    // Finds a point (x, y) that an optimal edit path from (aLo, bLo) to (aHi, bHi) passes through, searching forwards
    // and backwards at once until the two meet; null when the two parts have nothing in common, or the time is over.
    private static (int X, int Y)? MiddleSnake(int[] a, int aLo, int aHi, int[] b, int bLo, int bHi, Func<bool> isOver, CancellationToken cancellationToken)
    {
        var n = aHi - aLo;
        var m = bHi - bLo;
        var maxD = (n + m + 1) / 2;
        var offset = maxD;
        var length = 2 * maxD + 2;
        var forward = new int[length];
        var backward = new int[length];
        Array.Fill(forward, -1);
        Array.Fill(backward, -1);
        forward[offset + 1] = 0;
        backward[offset + 1] = 0;
        var delta = n - m;
        var odd = (delta & 1) != 0;
        int k1Start = 0, k1End = 0, k2Start = 0, k2End = 0;
        for (var d = 0; d < maxD; d++)
        {
            if ((d & 63) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isOver())
                {
                    return null;
                }
            }

            for (var k1 = -d + k1Start; k1 <= d - k1End; k1 += 2)
            {
                var k1Offset = offset + k1;
                var x1 = k1 == -d || (k1 != d && forward[k1Offset - 1] < forward[k1Offset + 1])
                    ? forward[k1Offset + 1]
                    : forward[k1Offset - 1] + 1;
                var y1 = x1 - k1;
                while (x1 < n && y1 < m && a[aLo + x1] == b[bLo + y1])
                {
                    x1++;
                    y1++;
                }

                forward[k1Offset] = x1;
                if (x1 > n)
                {
                    k1End += 2;
                }
                else if (y1 > m)
                {
                    k1Start += 2;
                }
                else if (odd)
                {
                    var k2Offset = offset + delta - k1;
                    if (k2Offset >= 0 && k2Offset < length && backward[k2Offset] != -1 && x1 >= n - backward[k2Offset])
                    {
                        return (aLo + x1, bLo + y1);
                    }
                }
            }

            for (var k2 = -d + k2Start; k2 <= d - k2End; k2 += 2)
            {
                var k2Offset = offset + k2;
                var x2 = k2 == -d || (k2 != d && backward[k2Offset - 1] < backward[k2Offset + 1])
                    ? backward[k2Offset + 1]
                    : backward[k2Offset - 1] + 1;
                var y2 = x2 - k2;
                while (x2 < n && y2 < m && a[aLo + n - x2 - 1] == b[bLo + m - y2 - 1])
                {
                    x2++;
                    y2++;
                }

                backward[k2Offset] = x2;
                if (x2 > n)
                {
                    k2End += 2;
                }
                else if (y2 > m)
                {
                    k2Start += 2;
                }
                else if (!odd)
                {
                    var k1Offset = offset + delta - k2;
                    if (k1Offset >= 0 && k1Offset < length && forward[k1Offset] != -1)
                    {
                        var x1 = forward[k1Offset];
                        var y1 = offset + x1 - k1Offset;
                        if (x1 >= n - x2)
                        {
                            return (aLo + x1, bLo + y1);
                        }
                    }
                }
            }
        }

        return null;
    }
}
