using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>The graph of a run's stages: what is matched, and how its boxes and lanes stand.</summary>
public class StageGraphTests
{
    // "a, b, c<a b" declares three stages, the last waiting for the other two.
    private static (StageGraph? Graph, IReadOnlyList<string> Names) Of(string said, IReadOnlyList<string>? run = null)
    {
        var declared = new DeclaredStages([.. said.Split(", ").Select(part =>
        {
            var at = part.IndexOf('<', StringComparison.Ordinal);
            return at < 0 ? new DeclaredStage(part, []) : new DeclaredStage(part[..at], part[(at + 1)..].Split(' '));
        })]);
        var names = run ?? [.. declared.Stages.Select(s => s.Name)];
        return (StageGraph.Match(declared, [.. names.Select(Stage)]), names);
    }

    private static StageSnapshot Stage(string name) => new(name, name, 0, StageState.Pending, StageResult.None, []);

    private static string Boxes(StageGraph graph, IReadOnlyList<string> names) =>
        string.Join(" ", graph.Boxes()!.Boxes.Select((b, i) => FormattableString.Invariant($"{names[i]}{b.Column}:{b.Row}")));

    private static string Lanes(StageGraph graph, IReadOnlyList<string> names) => string.Join(" ", graph.Lanes().Rows.Select(r => $"{names[r.Stage]}{r.Lane}"));

    [Test]
    public async Task A_boxs_second_line_is_the_time_and_the_states_words_where_there_is_none_or_they_say_more()
    {
        var now = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        static StageSnapshot Ran(StageState state, StageResult result, int seconds, DateTimeOffset now) => Stage("a") with
        {
            State = state,
            Result = result,
            Jobs = [new JobSnapshot(Guid.Empty, "job", 0, state, result, now.AddSeconds(-seconds), state == StageState.Completed ? now : null, null, null, [])],
        };

        await Assert.That(StageTimes.StageBoxLine(Ran(StageState.Completed, StageResult.Succeeded, 204, now), now)).IsEqualTo("3m 24s");
        await Assert.That(StageTimes.StageBoxLine(Ran(StageState.Running, StageResult.None, 60, now), now)).IsEqualTo("1m 0s so far");
        await Assert.That(StageTimes.StageBoxLine(Ran(StageState.Completed, StageResult.Failed, 123, now), now)).IsEqualTo("failed · 2m 3s");
        await Assert.That(StageTimes.StageBoxLine(Ran(StageState.Completed, StageResult.Skipped, 5, now), now))
            .IsEqualTo(PipelineRunRules.StateText(Ran(StageState.Completed, StageResult.Skipped, 5, now)));
        await Assert.That(StageTimes.StageBoxLine(Stage("a"), now)).IsEqualTo(PipelineRunRules.StateText(Stage("a")));
    }

    [Test]
    public async Task Stages_are_matched_by_reference_name_ignoring_case_and_the_sets_must_be_the_same()
    {
        await Assert.That(Of("a, b<a", ["B", "A"]).Graph!.WaitsFor(0)).IsEquivalentTo([1]);
        await Assert.That(Of("a, b", ["a", "c"]).Graph).IsNull();
        await Assert.That(Of("a, b", ["a", "b", "c"]).Graph).IsNull();
        await Assert.That(Of("a, b, c", ["a", "b"]).Graph).IsNull();
        await Assert.That(Of("a, b", ["a", "a"]).Graph).IsNull();
        await Assert.That(Of("a").Graph).IsNull();
        await Assert.That(StageGraph.CanHave([Stage("__default"), Stage("b")])).IsFalse();
    }

    [Test]
    public async Task Fanning_out_and_in_again_puts_each_stage_one_column_after_the_last_it_waits_for()
    {
        var (graph, names) = Of("build, test<build, smoke<test, demo<test, prod<smoke demo");

        await Assert.That(Boxes(graph!, names)).IsEqualTo("build0:0 test1:0 smoke2:0 demo2:1 prod3:0.5");
        await Assert.That(Lanes(graph!, names)).IsEqualTo("build0 test0 smoke0 demo1 prod0");
        await Assert.That(graph!.Lanes().Fits).IsTrue();
    }

    [Test]
    public async Task Two_groups_that_do_not_meet_stand_apart_and_a_stage_that_waits_for_nothing_has_no_line_in()
    {
        var (graph, names) = Of("tag, api, web, test<api web");

        await Assert.That(graph!.Boxes()!.Columns).IsEqualTo(2);
        await Assert.That(graph.LinesInto(0)).IsEmpty();
        await Assert.That(graph.Lanes().Rows[0].In).IsEmpty();
        await Assert.That(graph.Lanes().Rows[0].Out).IsEmpty();
        await Assert.That(Lanes(graph, names)).IsEqualTo("tag0 api0 web1 test0");
    }

    [Test]
    public async Task A_line_other_lines_already_say_is_not_drawn_but_the_words_name_it()
    {
        var (graph, names) = Of("a, b<a, c<a b");

        await Assert.That(graph!.LinesInto(2)).IsEquivalentTo([1]);
        await Assert.That(graph.After(2, names)).IsEqualTo("after a and b");
        await Assert.That(graph.Boxes()!.Lines.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_line_over_a_column_goes_round_the_boxes_there()
    {
        var (graph, names) = Of("a, b<a, c<b, lint, ship<c lint");
        var boxes = graph!.Boxes()!;
        var line = boxes.Lines.Single(l => names[l.From] == "lint");

        await Assert.That(line.Between.Count).IsEqualTo(2);
        foreach (var (row, column) in line.Between.Select((row, i) => (row, i + 1)))
        {
            await Assert.That(boxes.Boxes.Where(b => b.Column == column).All(b => Math.Abs(b.Row - row) >= 1)).IsTrue();
        }
    }

    [Test]
    public async Task The_words_of_a_row_are_left_out_where_it_simply_follows_the_row_above()
    {
        var (graph, names) = Of("a, b<a, c, d<b c");

        await Assert.That(graph!.After(1, 0, names)).IsNull();
        await Assert.That(graph.After(2, 1, names)).IsNull();
        await Assert.That(graph.After(1, 2, names)).IsEqualTo("after a");
        await Assert.That(graph.After(3, 2, names)).IsEqualTo("after b and c");
    }

    [Test]
    public async Task Twelve_stages_in_a_row_are_twelve_columns_and_one_lane()
    {
        var (graph, _) = Of("s0, s1<s0, s2<s1, s3<s2, s4<s3, s5<s4, s6<s5, s7<s6, s8<s7, s9<s8, s10<s9, s11<s10");

        await Assert.That((graph!.Boxes()!.Columns, graph.Boxes()!.Tallest)).IsEqualTo((12, 1));
        await Assert.That(graph.Lanes().Count).IsEqualTo(1);
    }

    [Test]
    public async Task More_branches_than_the_lanes_hold_leave_the_words_alone()
    {
        var (graph, _) = Of("root, a<root, b<root, c<root, d<root, e<root");

        await Assert.That(graph!.Lanes().Fits).IsFalse();
        await Assert.That(graph.Boxes()!.Tallest).IsEqualTo(5);
    }
}
