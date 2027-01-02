using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A line of the boxes: from one stage to one that waits for it, with the rows it passes the columns between at and the
/// corners it is drawn through (<see cref="StageRouting"/>).
/// </summary>
public sealed record StageLine(int From, int To, IReadOnlyList<double> Between, IReadOnlyList<StagePoint> Corners);

/// <summary>Where a stage's box stands: its column, and its row in box heights (with their gaps), which may be half.</summary>
public readonly record struct StageBox(int Column, double Row);

/// <summary>The stages as boxes in columns: a column per step of the longest way from a stage that waits for nothing.</summary>
/// <param name="Boxes">One per stage of the run, in the run's order.</param>
/// <param name="Lines">The lines that are drawn.</param>
/// <param name="Columns">How many columns.</param>
/// <param name="Rows">The height in rows, with what lines pass between boxes.</param>
/// <param name="Tallest">The most boxes in one column.</param>
public sealed record StageBoxes(IReadOnlyList<StageBox> Boxes, IReadOnlyList<StageLine> Lines, int Columns, double Rows, int Tallest);

/// <summary>A row of the narrow form: the stage, its lane, and the lanes of the lines at it.</summary>
/// <param name="Stage">The stage, as its place in the run's order.</param>
/// <param name="Lane">The lane its mark stands in.</param>
/// <param name="Through">Lines that pass the row.</param>
/// <param name="In">Lanes of the lines that come from above into the mark.</param>
/// <param name="Out">Lanes of the lines that leave the mark downwards.</param>
public sealed record StageLaneRow(int Stage, int Lane, IReadOnlyList<int> Through, IReadOnlyList<int> In, IReadOnlyList<int> Out)
{
    /// <summary>The lanes of the lines that go on below the row.</summary>
    public IReadOnlyList<int> Below => [.. Through.Concat(Out).Distinct().Order()];
}

/// <summary>The narrow form: the rows in order, and how many lanes they take.</summary>
public sealed record StageLanes(IReadOnlyList<StageLaneRow> Rows, int Count)
{
    /// <summary>More than this and the lines say nothing: only the words are shown.</summary>
    public const int Most = 4;

    public bool Fits => Count <= Most;
}

/// <summary>
/// Which stage of a run waits for which. Stages are named by their place in the run's order. A line that other lines
/// already say (A to C where A to B and B to C) is not drawn; the words name every direct one.
/// </summary>
public sealed class StageGraph
{
    private readonly int[] _fileOrder;
    private readonly IReadOnlyList<int>[] _waitsFor;
    private readonly IReadOnlyList<int>[] _drawn;

    private StageGraph(int[] fileOrder, IReadOnlyList<int>[] waitsFor)
    {
        _fileOrder = fileOrder;
        _waitsFor = waitsFor;
        var ancestors = new HashSet<int>?[waitsFor.Length];
        HashSet<int> AncestorsOf(int stage) => ancestors[stage] ??= [.. waitsFor[stage].SelectMany(w => AncestorsOf(w).Append(w))];
        _drawn = [.. waitsFor.Select(said => (IReadOnlyList<int>)[.. said.Where(w => !said.Any(other => other != w && AncestorsOf(other).Contains(w)))])];
    }

    public int Count => _waitsFor.Length;

    /// <summary>The stages <paramref name="stage"/> waits for directly, as declared, in the file's order.</summary>
    public IReadOnlyList<int> WaitsFor(int stage) => _waitsFor[stage];

    /// <summary>Of them, the ones a line is drawn from.</summary>
    public IReadOnlyList<int> LinesInto(int stage) => _drawn[stage];

    /// <summary>The stages that wait for <paramref name="stage"/>, directly or through others, in the run's order.</summary>
    public IReadOnlyList<int> Followers(int stage)
    {
        HashSet<int> found = [stage];
        while (Enumerable.Range(0, Count).Where(s => !found.Contains(s) && _waitsFor[s].Any(found.Contains)).ToList() is { Count: > 0 } more)
        {
            found.UnionWith(more);
        }

        found.Remove(stage);
        return [.. found.Order()];
    }

    /// <summary>
    /// The graph of the run's stages, matched by reference name ignoring case. Null, no picture, when the sets differ or
    /// there are not at least two real stages.
    /// </summary>
    public static StageGraph? Match(DeclaredStages declared, IReadOnlyList<StageSnapshot> stages)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(stages);
        if (declared.Stages.Count != stages.Count || !CanHave(stages))
        {
            return null;
        }

        var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < stages.Count; i++)
        {
            if (!places.TryAdd(stages[i].RefName, i))
            {
                return null;
            }
        }

        var fileOrder = new int[stages.Count];
        var waitsFor = new IReadOnlyList<int>[stages.Count];
        for (var i = 0; i < declared.Stages.Count; i++)
        {
            if (!places.TryGetValue(declared.Stages[i].Name, out var place))
            {
                return null;
            }

            fileOrder[place] = i;
            waitsFor[place] = [.. declared.Stages[i].WaitsFor.Select(name => places.GetValueOrDefault(name, -1))];
            if (waitsFor[place].Contains(-1))
            {
                return null;
            }
        }

        return waitsFor.Any(w => w is null) ? null : new StageGraph(fileOrder, waitsFor);
    }

    /// <summary>Whether a run with these stages can have a picture: at least two, none the implicit one.</summary>
    public static bool CanHave(IReadOnlyList<StageSnapshot>? stages) => stages is { Count: >= 2 } && !stages.Any(s => s.IsImplicit);

    /// <summary>
    /// What the stage waits for, in words, naming every direct one: <c>after Smoke tests and Deploy to Demo</c>; null for
    /// one that waits for nothing.
    /// </summary>
    public string? After(int stage, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return _waitsFor[stage].Count == 0 ? null : $"after {WordText.Join([.. _waitsFor[stage].Select(w => names[w])])}";
    }

    /// <summary>The words of a row of the narrow form: none when it simply waits for just the row above.</summary>
    public string? After(int stage, int? above, IReadOnlyList<string> names) =>
        _waitsFor[stage] is [var only] && only == above ? null : After(stage, names);

    /// <summary>
    /// The boxes, ordered within each column so that lines cross little and the file's order is otherwise kept; null when
    /// their lines cannot be drawn without saying more than is so (<see cref="StageRouting"/>).
    /// </summary>
    public StageBoxes? Boxes()
    {
        var columns = new int[Count];
        foreach (var stage in Order())
        {
            columns[stage] = _waitsFor[stage].Count == 0 ? 0 : _waitsFor[stage].Max(w => columns[w]) + 1;
        }

        var last = columns.Max();

        // A line over several columns holds a place of its own in each column between, shared by the lines of one stage.
        var passing = new Dictionary<(int From, int Column), Place>();
        var places = Enumerable.Range(0, Count).Select(i => new Place(columns[i], _fileOrder[i], i)).ToArray();
        for (var to = 0; to < Count; to++)
        {
            foreach (var from in _drawn[to])
            {
                var previous = places[from];
                for (var column = columns[from] + 1; column < columns[to]; column++)
                {
                    if (!passing.TryGetValue((from, column), out var place))
                    {
                        passing[(from, column)] = place = new Place(column, _fileOrder[from], null);
                        place.Before.Add(previous);
                    }

                    previous = place;
                }

                places[to].Before.Add(previous);
            }
        }

        var all = places.Concat(passing.Values).ToList();
        for (var column = 0; column <= last; column++)
        {
            Stack([.. all.Where(p => p.Column == column)]);
        }

        var ways = Enumerable.Range(0, Count)
            .SelectMany(to => _drawn[to].Select(from => (From: from, To: to,
                Between: (IReadOnlyList<double>)[.. Enumerable.Range(columns[from] + 1, columns[to] - columns[from] - 1).Select(c => passing[(from, c)].Row)])))
            .ToList();
        if (StageRouting.Route([.. ways.Select(w => (columns[w.From], (IReadOnlyList<double>)[places[w.From].Row, .. w.Between, places[w.To].Row]))]) is not { } corners)
        {
            return null;
        }

        var lines = ways.Select((w, i) => new StageLine(w.From, w.To, w.Between, corners[i])).ToList();
        return new StageBoxes(
            [.. places.Select(p => new StageBox(p.Column, p.Row))],
            lines,
            last + 1,
            all.Max(p => p.Row) + 1,
            columns.GroupBy(c => c).Max(g => g.Count()));
    }

    /// <summary>
    /// The narrow form: each stage after those it waits for (else in the list's order), a lane per branch, the main lane
    /// first.
    /// </summary>
    public StageLanes Lanes()
    {
        var order = Order();
        var rowOf = new int[Count];
        for (var row = 0; row < order.Count; row++)
        {
            rowOf[order[row]] = row;
        }

        var children = Enumerable.Range(0, Count).Select(s => Enumerable.Range(0, Count).Where(c => _drawn[c].Contains(s)).OrderBy(c => rowOf[c]).ToList()).ToArray();
        var lanes = new List<(int From, int To)?>();
        var rows = new List<StageLaneRow>();
        var width = 0;
        foreach (var stage in order)
        {
            var into = Enumerable.Range(0, lanes.Count).Where(l => lanes[l]?.To == stage).ToList();
            var through = Enumerable.Range(0, lanes.Count).Where(l => lanes[l] is { } edge && edge.To != stage).ToList();
            var lane = into.Count > 0 ? into[0] : Free(lanes, through);
            foreach (var l in into)
            {
                lanes[l] = null;
            }

            var outs = new List<int>();
            foreach (var child in children[stage])
            {
                var next = outs.Count == 0 ? lane : Free(lanes, through);
                Set(lanes, next, (stage, child));
                outs.Add(next);
            }

            rows.Add(new StageLaneRow(stage, lane, through, into, outs));
            width = Math.Max(width, into.Concat(through).Concat(outs).Append(lane).Max() + 1);
        }

        return new StageLanes(rows, width);

        static int Free(List<(int From, int To)?> lanes, List<int> through)
        {
            var lane = 0;
            while (lane < lanes.Count && (lanes[lane] is not null || through.Contains(lane)))
            {
                lane++;
            }

            return lane;
        }

        static void Set(List<(int From, int To)?> lanes, int lane, (int, int) edge)
        {
            while (lanes.Count <= lane)
            {
                lanes.Add(null);
            }

            lanes[lane] = edge;
        }
    }

    // Each after those it waits for, else in the list's order.
    private List<int> Order()
    {
        var done = new bool[Count];
        var order = new List<int>(Count);
        while (order.Count < Count)
        {
            var next = Enumerable.Range(0, Count).First(s => !done[s] && _waitsFor[s].All(w => done[w]));
            done[next] = true;
            order.Add(next);
        }

        return order;
    }

    // Each near the middle of those before it, at least one row apart, none above the first row.
    private static void Stack(IReadOnlyList<Place> column)
    {
        var wanted = column
            .Select((p, i) => (Place: p, Row: p.Before.Count > 0 ? p.Before.Average(b => b.Row) : i))
            .OrderBy(w => w.Row)
            .ThenBy(w => w.Place.FileOrder)
            .ToList();

        // Places that would overlap are moved together, centred on what they want.
        var groups = new List<(double Start, int Count, double Sum)>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var group = (Start: Math.Max(0, wanted[i].Row), Count: 1, Sum: wanted[i].Row);
            while (groups.Count > 0 && groups[^1].Start + groups[^1].Count > group.Start)
            {
                var before = groups[^1];
                groups.RemoveAt(groups.Count - 1);
                var count = before.Count + group.Count;
                var sum = before.Sum + group.Sum - (group.Count * before.Count);
                group = (Math.Max(0, sum / count), count, sum);
            }

            groups.Add(group);
        }

        var at = 0;
        foreach (var group in groups)
        {
            for (var i = 0; i < group.Count; i++)
            {
                wanted[at++].Place.Row = group.Start + i;
            }
        }
    }

    private sealed class Place(int column, int fileOrder, int? stage)
    {
        public int Column { get; } = column;

        public int FileOrder { get; } = fileOrder;

        public int? Stage { get; } = stage;

        public double Row { get; set; }

        public List<Place> Before { get; } = [];
    }
}
