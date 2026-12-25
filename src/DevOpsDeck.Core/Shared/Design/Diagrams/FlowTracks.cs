namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The lines between two rows. One that does not go straight on goes aside on a track of its own, so no two run along each
/// other; those that leave a part at one place go aside together. Where the end of one is above the start of another, the
/// tracks are in the order that keeps the two apart; when several wait for each other in a circle, one goes aside in two steps.
/// </summary>
internal sealed class FlowTracks
{
    // Lines this near would look like one, and pieces on one track are at least this far apart.
    private const int Near = 7;
    private const int Apart = 14;

    private readonly Dictionary<FlowPiece, List<(int At, int Track)>> _bends = [];

    private FlowTracks()
    {
    }

    /// <summary>How many tracks there are.</summary>
    public int Count { get; private set; }

    /// <summary>Where a piece turns on its way down: at a track to a place, two for each time it goes aside. None for a straight one.</summary>
    public IReadOnlyList<(int At, int Track)> Bends(FlowPiece piece) => _bends.GetValueOrDefault(piece) ?? [];

    /// <param name="bundles">The pieces between two rows, those together that share their start.</param>
    /// <param name="edges">Where the sides of groups are that go on from one row to the next.</param>
    public static FlowTracks Of(IReadOnlyList<List<FlowPiece>> bundles, IEnumerable<int> edges, CancellationToken cancellationToken)
    {
        var tracks = new FlowTracks();
        var pins = bundles.SelectMany(b => b).SelectMany(p => (int[])[p.From, p.To]).Concat(edges).ToHashSet();
        var lines = bundles.Where(b => b.Exists(p => p.From != p.To)).Select(b => new Line([.. b.Select(p => p.From).Distinct()], [.. b.Select(p => p.To).Distinct()])).ToList();
        var parts = lines.Select(l => new List<Line> { l }).ToList();
        var order = Order(lines, line =>
        {
            var (first, second) = line.Split(pins);
            parts.Find(p => p[0] == line)!.Clear();
            parts.Find(p => p.Count == 0)!.AddRange([first, second]);
            return (first, second);
        }, cancellationToken);
        foreach (var (i, line) in order.Index())
        {
            line.Track = order.Take(i).Where(o => o.Start < line.End + Apart && line.Start < o.End + Apart).Select(o => o.Track + 1).DefaultIfEmpty(0).Max();
            tracks.Count = Math.Max(tracks.Count, line.Track + 1);
        }

        foreach (var (bundle, own) in bundles.Where(b => b.Exists(p => p.From != p.To)).Zip(parts))
        {
            foreach (var piece in bundle)
            {
                tracks._bends[piece] = own is [var only]
                    ? piece.From == piece.To ? [] : [(piece.From, only.Track), (piece.To, only.Track)]
                    : [(piece.From, own[0].Track), (own[0].To[0], own[0].Track), (own[0].To[0], own[1].Track), (piece.To, own[1].Track)];
            }
        }

        return tracks;
    }

    // From the top. Of those that may come next, the one that crosses the fewest of the rest.
    private static List<Line> Order(List<Line> lines, Func<Line, (Line, Line)> split, CancellationToken cancellationToken)
    {
        var rest = lines.ToList();
        var order = new List<Line>();
        while (rest.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var free = rest.Where(l => !rest.Exists(o => o != l && o.MustBeAbove(l))).ToList();
            if (free.Count == 0)
            {
                // One that others wait for as well: in two steps, the first of which waits for none and the second holds up none.
                var line = rest.First(l => rest.Exists(o => o != l && l.MustBeAbove(o)));
                var (first, second) = split(line);
                rest.Remove(line);
                rest.AddRange([first, second]);
                continue;
            }

            var next = free.MinBy(l => rest.Where(o => o != l).Sum(o => l.CrossesBelow(o) - o.CrossesBelow(l)))!;
            rest.Remove(next);
            order.Add(next);
        }

        return order;
    }

    /// <param name="from">Where it comes from the row above.</param>
    /// <param name="to">Where it goes on to the row below.</param>
    private sealed class Line(int[] from, int[] to)
    {
        public int[] From => from;

        public int[] To => to;

        public int Start { get; } = Math.Min(from.Min(), to.Min());

        public int End { get; } = Math.Max(from.Max(), to.Max());

        public int Track { get; set; }

        /// <summary>The first step of a line in two, when this is the second.</summary>
        private Line? Step { get; init; }

        /// <summary>Whether it goes down from its track where the other comes down to its own, or so near that it looks like it.</summary>
        public bool MustBeAbove(Line other) => other.Step == this || (Step != other && from.Any(f => other.To.Any(t => Math.Abs(f - t) < Near)));

        /// <summary>How often the two cross when the other is on a track below.</summary>
        public int CrossesBelow(Line other) => to.Count(t => other.Start < t && t < other.End) + other.From.Count(f => Start < f && f < End);

        /// <summary>The same in two steps, with a way down between them that is near no other line.</summary>
        public (Line First, Line Second) Split(HashSet<int> pins)
        {
            var middle = (Start + End) / 2;
            var at = Enumerable.Range(0, 2 * (pins.Count + 1) * Near * 2).Select(i => middle + (i % 2 == 0 ? i / 2 : -(i / 2) - 1)).First(IsFree);
            pins.Add(at);
            var first = new Line(from, [at]);
            return (first, new([at], to) { Step = first });

            bool IsFree(int place) => pins.All(p => Math.Abs(p - place) >= Near);
        }
    }
}
