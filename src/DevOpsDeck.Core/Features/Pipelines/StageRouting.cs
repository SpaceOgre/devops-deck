namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A corner of a line of the boxes: in the gap after <paramref name="Column"/>, <paramref name="Gap"/> of the way across it
/// (0 at the column's right edge, 1 at the next column's left), at <paramref name="Row"/> box rows down.
/// </summary>
public readonly record struct StagePoint(int Column, double Gap, double Row);

/// <summary>
/// Where the lines between the boxes turn, so that what is drawn never reads as a dependency that is not there. In each
/// gap between two columns the pieces of line are bundled where every one of its stages on the left leads to every one on
/// the right; a bundle turns at a place of its own wherever it could be taken for another.
/// </summary>
public static class StageRouting
{
    /// <summary>The most places to turn at in one gap: closer than that and two lines look like one.</summary>
    public const int MostTurns = 5;

    // Rows nearer than this look like one row.
    private const double Touch = 0.1;

    private sealed class Bundle
    {
        public required List<double> Left { get; init; }

        public List<double> Right { get; } = [];

        public double Top => Math.Min(Left.Min(), Right.Min());

        public double Bottom => Math.Max(Left.Max(), Right.Max());

        // One row in and the same row out: a line straight across the whole gap, which turns nowhere.
        public bool IsStraight => Top == Bottom;

        public HashSet<Bundle> After { get; } = [];

        public int Turn { get; set; } = -1;
    }

    /// <summary>
    /// The corners of each line, or null when some gap cannot be drawn without saying more than is so, or has more turns
    /// than it holds.
    /// </summary>
    /// <param name="lines">
    /// Each line's first column and its row in that column and every one after it, to the stage it leads to. Lines of one
    /// stage pass a column at one row; two places of a column are never at one row.
    /// </param>
    public static IReadOnlyList<IReadOnlyList<StagePoint>>? Route(IReadOnlyList<(int Column, IReadOnlyList<double> Rows)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var turns = new Dictionary<(int Gap, double From, double To), double>();
        foreach (var gap in lines.SelectMany(l => Enumerable.Range(0, l.Rows.Count - 1).Select(i => (Gap: l.Column + i, From: l.Rows[i], To: l.Rows[i + 1])))
            .Distinct()
            .GroupBy(p => p.Gap))
        {
            var bundles = Bundles([.. gap.Select(p => (p.From, p.To))]);
            if (!Order(bundles) || Place(bundles) is not { } count)
            {
                return null;
            }

            foreach (var (_, from, to) in gap)
            {
                var bundle = bundles.First(b => b.Left.Contains(from) && b.Right.Contains(to));
                turns[(gap.Key, from, to)] = (bundle.Turn + 1.0) / (count + 1);
            }
        }

        return [.. lines.Select(line => Corners(line.Column, line.Rows, turns))];
    }

    private static List<StagePoint> Corners(int column, IReadOnlyList<double> rows, Dictionary<(int Gap, double From, double To), double> turns)
    {
        var points = new List<StagePoint>();
        for (var i = 0; i + 1 < rows.Count; i++)
        {
            var (gap, from, to) = (column + i, rows[i], rows[i + 1]);
            points.Add(new StagePoint(gap, 0, from));
            if (from != to)
            {
                var turn = turns[(gap, from, to)];
                points.Add(new StagePoint(gap, turn, from));
                points.Add(new StagePoint(gap, turn, to));
            }

            points.Add(new StagePoint(gap, 1, to));
        }

        return points;
    }

    // The places on the right that have the same places on the left are one bundle: whichever way it is followed, the
    // line it leads to is there.
    private static List<Bundle> Bundles(IReadOnlyList<(double From, double To)> pieces)
    {
        var bundles = new List<Bundle>();
        foreach (var right in pieces.GroupBy(p => p.To).OrderBy(g => g.Key))
        {
            var left = right.Select(p => p.From).Order().ToList();
            var bundle = bundles.FirstOrDefault(b => b.Left.SequenceEqual(left));
            if (bundle is null)
            {
                bundles.Add(bundle = new Bundle { Left = left });
            }

            bundle.Right.Add(right.Key);
        }

        return [.. bundles.OrderBy(b => b.Left[0]).ThenBy(b => b.Right[0])];
    }

    // Which bundle has to turn before which; false when no order says only what is so.
    private static bool Order(List<Bundle> bundles)
    {
        foreach (var first in bundles)
        {
            foreach (var second in bundles.Where(b => b != first))
            {
                // Two that share a stage on the left: the one with fewer of them turns off before the other's line passes.
                if (first.Left.Intersect(second.Left).Any())
                {
                    if (first.Left.All(second.Left.Contains))
                    {
                        first.After.Add(second);
                    }
                    else if (!second.Left.All(first.Left.Contains))
                    {
                        return false;
                    }
                }

                // One leaves a row that another enters: it turns off first, or they share a stretch.
                if (first.Left.Any(l => second.Right.Any(r => Math.Abs(l - r) < Touch)))
                {
                    first.After.Add(second);
                }
            }
        }

        // A straight one reaches to the end of the gap, so nothing can turn after it.
        return !bundles.Any(b => b.IsStraight && b.After.Count > 0);
    }

    // A place to turn at for each, in that order, and another one for two whose way up or down would meet. The count of
    // places, or null for a circle or too many.
    private static int? Place(List<Bundle> bundles)
    {
        var waiting = bundles.ToList();
        var placed = new List<Bundle>();
        while (waiting.Count > 0)
        {
            var next = waiting.FirstOrDefault(b => !waiting.Any(o => o.After.Contains(b)));
            if (next is null)
            {
                return null;
            }

            waiting.Remove(next);
            if (next.IsStraight)
            {
                continue;
            }

            var turn = placed.Where(p => p.After.Contains(next)).Select(p => p.Turn + 1).DefaultIfEmpty(0).Max();
            while (placed.Any(p => p.Turn == turn && p.Top <= next.Bottom + Touch && next.Top <= p.Bottom + Touch))
            {
                turn++;
            }

            next.Turn = turn;
            placed.Add(next);
        }

        var count = placed.Select(p => p.Turn + 1).DefaultIfEmpty(0).Max();
        return count <= MostTurns ? count : null;
    }
}
