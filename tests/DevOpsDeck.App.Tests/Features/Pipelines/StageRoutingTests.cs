using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The lines as they are drawn, read as a person reads them: no line may suggest that a stage waits for one it does not.
/// </summary>
public class StageRoutingTests
{
    // Pixels as the app's sizes give them, with boxes of 100.
    private const double Box = 100;
    private const double Gap = 38;
    private const double Row = 58;
    private const double BoxHeight = 46;

    private readonly record struct Stretch(int From, int To, double X1, double Y1, double X2, double Y2)
    {
        public bool IsAcross => Math.Abs(Y1 - Y2) < 0.01;
    }

    private static (StageGraph Graph, IReadOnlyList<string> Names) Of(string said) => Of([.. said.Split(", ").Select(part =>
    {
        var at = part.IndexOf('<', StringComparison.Ordinal);
        return at < 0 ? new DeclaredStage(part, []) : new DeclaredStage(part[..at], part[(at + 1)..].Split(' '));
    })]);

    private static (StageGraph Graph, IReadOnlyList<string> Names) Of(IReadOnlyList<DeclaredStage> declared)
    {
        var stages = declared.Select(s => new StageSnapshot(s.Name, s.Name, 0, StageState.Pending, StageResult.None, [])).ToList();
        return (StageGraph.Match(new DeclaredStages(declared), stages)!, [.. declared.Select(s => s.Name)]);
    }

    private static List<Stretch> Drawn(StageBoxes boxes) => [.. boxes.Lines.SelectMany(line =>
    {
        var points = line.Corners.Select(p => (X: (p.Column * (Box + Gap)) + Box + (p.Gap * Gap), Y: (p.Row * Row) + (BoxHeight / 2))).ToList();
        return points.Zip(points.Skip(1), (a, b) => new Stretch(line.From, line.To, a.X, a.Y, b.X, b.Y))
            .Where(s => Math.Abs(s.X1 - s.X2) > 0.01 || Math.Abs(s.Y1 - s.Y2) > 0.01);
    })];

    // Every way the drawing is wrong, in words; empty when it says only what is so.
    private static List<string> Lies(StageGraph graph, StageBoxes boxes)
    {
        var drawn = Drawn(boxes);
        var lies = new List<string>();

        // Two stretches on top of each other belong to lines that share a stage, or to two that wait for the same two
        // (each line of them then crosswise too, so whichever way it is followed, the line is there).
        bool Crosswise(Stretch a, Stretch b) => graph.LinesInto(a.To).Contains(b.From) && graph.LinesInto(b.To).Contains(a.From);
        foreach (var (a, i) in drawn.Select((s, i) => (s, i)))
        {
            foreach (var b in drawn.Skip(i + 1).Where(b => a.From != b.From && a.To != b.To && !Crosswise(a, b)))
            {
                var together = a.IsAcross && b.IsAcross && Math.Abs(a.Y1 - b.Y1) < 3 && Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1) > 0.01
                    || !a.IsAcross && !b.IsAcross && Math.Abs(a.X1 - b.X1) < 3
                        && Math.Min(Math.Max(a.Y1, a.Y2), Math.Max(b.Y1, b.Y2)) - Math.Max(Math.Min(a.Y1, a.Y2), Math.Min(b.Y1, b.Y2)) > -3;
                if (together)
                {
                    lies.Add($"{a.From}>{a.To} and {b.From}>{b.To} lie on each other");
                }
            }
        }

        // Followed from a box, rightwards and up or down, turning wherever a corner stands on a stretch: only the
        // boxes it has a line to are reached.
        var corners = drawn.SelectMany(s => new[] { (X: s.X1, Y: s.Y1), (X: s.X2, Y: s.Y2) }).Distinct().ToList();
        var steps = new Dictionary<(double X, double Y), List<(double X, double Y)>>();
        foreach (var s in drawn)
        {
            var on = corners
                .Where(c => s.IsAcross
                    ? Math.Abs(c.Y - s.Y1) < 0.01 && c.X >= s.X1 - 0.01 && c.X <= s.X2 + 0.01
                    : Math.Abs(c.X - s.X1) < 0.01 && c.Y >= Math.Min(s.Y1, s.Y2) - 0.01 && c.Y <= Math.Max(s.Y1, s.Y2) + 0.01)
                .OrderBy(c => s.IsAcross ? c.X : c.Y).ToList();
            foreach (var (a, b) in on.Zip(on.Skip(1)))
            {
                Add(a, b);
                if (!s.IsAcross)
                {
                    Add(b, a);
                }
            }
        }

        (double X, double Y) Port(int stage, double side) =>
            (Math.Round((boxes.Boxes[stage].Column * (Box + Gap)) + side, 6), Math.Round((boxes.Boxes[stage].Row * Row) + (BoxHeight / 2), 6));

        static (double, double) Key((double X, double Y) p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));

        void Add((double X, double Y) a, (double X, double Y) b)
        {
            if (!steps.TryGetValue(Key(a), out var to))
            {
                steps[Key(a)] = to = [];
            }

            to.Add(Key(b));
        }

        var lefts = Enumerable.Range(0, graph.Count).ToDictionary(s => Port(s, 0), s => s);
        for (var from = 0; from < graph.Count; from++)
        {
            var reached = new HashSet<int>();
            var seen = new HashSet<(double, double)>();
            var next = new Stack<(double X, double Y)>([Port(from, Box)]);
            while (next.TryPop(out var at))
            {
                if (!seen.Add(at))
                {
                    continue;
                }

                if (lefts.TryGetValue(at, out var box))
                {
                    reached.Add(box);
                    continue;
                }

                foreach (var to in steps.GetValueOrDefault(at) ?? [])
                {
                    next.Push(to);
                }
            }

            var said = Enumerable.Range(0, graph.Count).Where(to => graph.LinesInto(to).Contains(from)).ToHashSet();
            if (!reached.SetEquals(said))
            {
                lies.Add($"from {from}: drawn to {string.Join(",", reached.Order())}, waited for by {string.Join(",", said.Order())}");
            }
        }

        // No line through a box.
        foreach (var s in drawn)
        {
            for (var stage = 0; stage < graph.Count; stage++)
            {
                var (left, top) = (boxes.Boxes[stage].Column * (Box + Gap), boxes.Boxes[stage].Row * Row);
                if (Math.Max(s.X1, s.X2) > left + 0.01 && Math.Min(s.X1, s.X2) < left + Box - 0.01
                    && Math.Max(s.Y1, s.Y2) > top + 0.01 && Math.Min(s.Y1, s.Y2) < top + BoxHeight - 0.01)
                {
                    lies.Add($"{s.From}>{s.To} crosses the box of {stage}");
                }
            }
        }

        return lies;
    }

    [Test]
    public async Task Two_lines_that_would_run_along_one_row_turn_off_one_after_the_other_or_there_are_no_boxes()
    {
        var (graph, _) = Of("s0, s1<s0, s2, s3<s0, s4<s2");

        await Assert.That(graph.Boxes() is { } boxes ? Lies(graph, boxes) : []).IsEmpty();
    }

    [Test]
    public async Task Two_lines_that_would_share_a_way_down_turn_at_places_of_their_own_or_there_are_no_boxes()
    {
        var (graph, _) = Of("s0, s1, s2, s3<s0 s2, s4<s1 s3");

        await Assert.That(graph.Boxes() is { } boxes ? Lies(graph, boxes) : []).IsEmpty();
    }

    [Test]
    public async Task A_stage_that_waits_for_one_of_two_that_another_waits_for_both_of_has_no_boxes()
    {
        // b to d has a line of its own, and a's to c passes where d's comes down.
        var (graph, _) = Of("a, b, c<a, d<a b");
        var boxes = graph.Boxes();

        await Assert.That(boxes is null ? [] : Lies(graph, boxes)).IsEmpty();
        await Assert.That(graph.Lanes()).IsNotNull();
    }

    [Test]
    public async Task Fanning_out_and_in_turns_in_the_middle_of_each_gap()
    {
        var (graph, _) = Of("tag, api, web, test<api web, smoke<test, demo<test, prod<smoke demo");
        var boxes = graph.Boxes()!;

        await Assert.That(Lies(graph, boxes)).IsEmpty();
        await Assert.That(boxes.Lines.SelectMany(l => l.Corners).Select(p => p.Gap).Distinct().Order()).IsEquivalentTo([0, 0.5, 1]);
    }

    [Test]
    public async Task Of_thousands_of_graphs_none_is_drawn_saying_more_than_is_so()
    {
#pragma warning disable CA5394 // a fixed seed, so that every run draws the same graphs
        var random = new Random(235);
        var (drawn, wrong) = (0, new List<string>());
        for (var n = 0; n < 4000; n++)
        {
            var count = random.Next(3, 11);
            var chance = random.Next(10, 60) / 100.0;
            var declared = new List<DeclaredStage>();
            for (var i = 0; i < count; i++)
            {
                declared.Add(new($"s{i}", [.. Enumerable.Range(0, i).Where(_ => random.NextDouble() < chance).Select(w => $"s{w}")]));
            }

            var (graph, _) = Of(declared);
            if (graph.Boxes() is { } boxes)
            {
                drawn++;
                if (Lies(graph, boxes) is { Count: > 0 } lies)
                {
                    wrong.Add($"{string.Join(", ", declared.Select(s => $"{s.Name}<{string.Join(' ', s.WaitsFor)}"))}: {lies[0]}");
                }
            }

            wrong.AddRange(LaneLies(graph));
        }
#pragma warning restore CA5394

        Console.WriteLine($"Boxes for {drawn} of 4000.");
        await Assert.That(wrong.Take(5)).IsEmpty();
        await Assert.That(drawn).IsGreaterThan(1000);
    }

    // The narrow form: a lane goes on from row to row without a break or a join, and from the mark a line leaves,
    // it arrives only at marks of stages that wait for it, one line for each.
    private static IEnumerable<string> LaneLies(StageGraph graph)
    {
        var rows = graph.Lanes().Rows;
        IReadOnlyList<int> below = [];
        var open = new Dictionary<int, int>();
        var lines = new HashSet<(int, int)>();
        foreach (var row in rows)
        {
            if (!row.Through.Concat(row.In).Order().SequenceEqual(below.Order()))
            {
                yield return "a lane starts or ends between two rows";
            }

            foreach (var lane in row.In)
            {
                lines.Add((open[lane], row.Stage));
                open.Remove(lane);
            }

            foreach (var lane in row.Out)
            {
                if (!open.TryAdd(lane, row.Stage))
                {
                    yield return "two lines in one lane";
                }
            }

            below = row.Below;
        }

        var said = Enumerable.Range(0, graph.Count).SelectMany(to => graph.LinesInto(to).Select(from => (from, to)));
        if (below.Count > 0 || !lines.SetEquals(said))
        {
            yield return "the lanes join other stages than the lines say";
        }
    }
}
