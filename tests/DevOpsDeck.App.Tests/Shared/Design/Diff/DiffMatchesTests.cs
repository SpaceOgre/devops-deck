using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Design.Diff;

/// <summary>
/// The matching word's and the find box's places in a diff: both sides, collapsed regions included, an unchanged line
/// once, the order of each mode, the marks beside the scroll bar (a hidden place at its gap), and the cost at the caps.
/// </summary>
public class DiffMatchesTests
{
    private static FileDiff Diff(string[] old, string[] @new) =>
        FileDiff.Compute(DiffText.FromString(string.Join("\n", old) + "\n"), DiffText.FromString(string.Join("\n", @new) + "\n"));

    // 30 lines; line 15 changed from "budget = 1" to "budget = 2 // retry"; "budget" also on lines 2 and 28 (in gaps).
    private static FileDiff Sample()
    {
        var old = Enumerable.Range(1, 30).Select(i => $"line {i}").ToArray();
        old[1] = "var budget = Budget();";
        old[14] = "budget = 1;";
        old[27] = "return budget;";
        var @new = (string[])old.Clone();
        @new[14] = "budget = 2; // Retry the budget";
        return Diff(old, @new);
    }

    [Test]
    public async Task A_word_is_found_on_both_sides_and_in_collapsed_regions_an_unchanged_line_once()
    {
        var diff = Sample();
        var matches = DiffMatches.OfWord(diff, DiffMode.Unified, "budget");

        // Line 2 (unchanged, in a gap), the removed 15, the added 15 twice, line 28 (unchanged, in a gap).
        await Assert.That(matches.All).IsEquivalentTo(
            [
                new DiffMatch(DiffSide.Right, 1, 4, 6),
                new DiffMatch(DiffSide.Left, 14, 0, 6),
                new DiffMatch(DiffSide.Right, 14, 0, 6),
                new DiffMatch(DiffSide.Right, 14, 25, 6),
                new DiffMatch(DiffSide.Right, 27, 7, 6),
            ],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // An unchanged line is drawn on both sides (side by side), counted once.
        await Assert.That(matches.On(DiffSide.Left, 1).Count).IsEqualTo(1);
        await Assert.That(matches.On(DiffSide.Right, 1).Count).IsEqualTo(1);

        // Case counts: "Budget()" is another word; a non-word gives nothing.
        await Assert.That(DiffMatches.OfWord(diff, DiffMode.Unified, "Budget").Count).IsEqualTo(1);
        await Assert.That(DiffMatches.OfWord(diff, DiffMode.Unified, "= ").Count).IsEqualTo(0);
        await Assert.That(DiffMatches.OfWord(diff, DiffMode.Unified, null)).IsSameReferenceAs(DiffMatches.None);
    }

    [Test]
    public async Task Find_ignores_case_unless_asked_and_side_by_side_orders_row_by_row()
    {
        var old = new[] { "a", "retry one", "b", "c" };
        var @new = new[] { "a", "Retry two", "retry three", "c" };
        var diff = Diff(old, @new);

        var unified = DiffMatches.OfText(diff, DiffMode.Unified, "retry", matchCase: false);
        await Assert.That(unified.All.Select(m => (m.Side, m.Line))).IsEquivalentTo(
            [(DiffSide.Left, 1), (DiffSide.Right, 1), (DiffSide.Right, 2)], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // Side by side the removed "b" faces "retry three": row 1 is old 1 / new 1, row 2 old 2 / new 2.
        var sideBySide = DiffMatches.OfText(diff, DiffMode.SideBySide, "retry", matchCase: false);
        await Assert.That(sideBySide.All.Select(m => (m.Side, m.Line))).IsEquivalentTo(
            [(DiffSide.Left, 1), (DiffSide.Right, 1), (DiffSide.Right, 2)], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        await Assert.That(DiffMatches.OfText(diff, DiffMode.Unified, "Retry", matchCase: true).Count).IsEqualTo(1);
        await Assert.That(DiffMatches.OfText(diff, DiffMode.Unified, "", matchCase: false)).IsSameReferenceAs(DiffMatches.None);
    }

    [Test]
    public async Task Marks_put_a_hidden_place_at_its_gap_and_cover_changes_and_threads()
    {
        var diff = Sample();
        var layout = DiffLayout.Build(diff, DiffMode.Unified);
        var words = DiffMatches.OfWord(diff, DiffMode.Unified, "budget");
        var found = DiffMatches.OfText(diff, DiffMode.Unified, "line 2", matchCase: false);
        var marks = DiffMarks.Of(layout, [(layout.ChangeRows[0], null)], words, found, 0);

        var gapOfLine2 = layout.RowOf(new DiffPosition(DiffSide.Right, 2));
        await Assert.That(layout.Rows[gapOfLine2].Kind).IsEqualTo(DiffRowKind.Gap);
        var hidden = marks.Single(m => m.Kind == DiffMarkKind.Word && m.At == new DiffPosition(DiffSide.Right, 2));
        await Assert.That(hidden.Row).IsEqualTo(gapOfLine2);

        await Assert.That(marks.Count(m => m.Kind == DiffMarkKind.Removed)).IsEqualTo(1);
        await Assert.That(marks.Count(m => m.Kind == DiffMarkKind.Added)).IsEqualTo(1);
        await Assert.That(marks.Count(m => m.Kind == DiffMarkKind.Thread)).IsEqualTo(1);
        await Assert.That(marks.Count(m => m.Kind == DiffMarkKind.Word)).IsEqualTo(5);

        // "line 2", "line 20" to "line 29": the first is current.
        await Assert.That(marks.Count(m => m.Kind == DiffMarkKind.CurrentFind)).IsEqualTo(1);
        await Assert.That(marks.Count(m => m.Kind is DiffMarkKind.Find or DiffMarkKind.CurrentFind)).IsEqualTo(found.Count);

        // With every region open the same place has its own row.
        var whole = DiffLayout.Build(diff, DiffMode.Unified, openAll: true);
        var open = DiffMarks.Of(whole, [], words, DiffMatches.None, -1).Single(m => m.At == new DiffPosition(DiffSide.Right, 2));
        await Assert.That(whole.Rows[open.Row].NewLine).IsEqualTo(1);
    }

    [Test]
    public async Task At_the_viewers_caps_a_search_grows_with_the_lines()
    {
        // The stress file's shape: 20,000 lines a side (about 1 MB), a change every 25 lines.
        const int Lines = 20_000;
        var old = Enumerable.Range(1, Lines).Select(i => $"    var value{i} = Compute(\"tenant\", retryBudget, {i});").ToArray();
        var @new = old.Select((l, i) => i % 25 == 0 ? l.Replace("Compute", "ComputeForTenant", StringComparison.Ordinal) : l).ToArray();
        var diff = Diff(old, @new);
        var layout = DiffLayout.Build(diff, DiffMode.SideBySide);

        var words = DiffMatches.OfWord(diff, DiffMode.SideBySide, "retryBudget");
        var found = DiffMatches.OfText(diff, DiffMode.SideBySide, "tenant", matchCase: false);
        var once = DiffMatches.OfWord(diff, DiffMode.SideBySide, "value19999");
        var marks = DiffMarks.Of(layout, [], words, found, 0);

        // 20,000 places plus the removed lines' 800: the cap stops at 10,000 each.
        await Assert.That(words.Count).IsEqualTo(10_000);
        await Assert.That(words.IsCapped).IsTrue();
        await Assert.That(found.Count).IsEqualTo(10_000);
        await Assert.That(marks.Count).IsGreaterThan(20_000);
        await Assert.That(once.Count).IsEqualTo(1);

        // Each step grows with the lines, against a sixteenth of them in the same run: no wall-clock limit (it failed on a
        // busy machine). The measured times are in the guide. A pass that finds nothing goes through all the lines; the
        // others are compared below the cap on places, which would hide how they grow.
        const int Uncapped = 8_000;
        var inputs = new[] { Lines, Lines / Growth.WideFactor, Uncapped, Uncapped / Growth.WideFactor }.ToDictionary(lines => lines, lines =>
        {
            var part = Diff(old[..lines], @new[..lines]);
            return (
                Diff: part,
                Layout: DiffLayout.Build(part, DiffMode.SideBySide),
                Words: DiffMatches.OfWord(part, DiffMode.SideBySide, "retryBudget"),
                Found: DiffMatches.OfText(part, DiffMode.SideBySide, "tenant", matchCase: false));
        });
        await Assert.That(inputs[Uncapped].Words.IsCapped).IsFalse();
        await Assert.That(inputs[Uncapped].Found.IsCapped).IsFalse();
        var steps = new (string Name, int Lines, Action<int> Work)[]
        {
            ("word", Uncapped, lines => DiffMatches.OfWord(inputs[lines].Diff, DiffMode.SideBySide, "retryBudget")),
            ("find", Uncapped, lines => DiffMatches.OfText(inputs[lines].Diff, DiffMode.SideBySide, "tenant", matchCase: false)),
            ("whole pass", Lines, lines => DiffMatches.OfWord(inputs[lines].Diff, DiffMode.SideBySide, "nowhere")),
            ("marks", Uncapped, lines => DiffMarks.Of(inputs[lines].Layout, [], inputs[lines].Words, inputs[lines].Found, 0)),
        };
        foreach (var (name, large, work) in steps)
        {
            var (allocated, time) = Growth.Ratios(work, large / Growth.WideFactor, factor: Growth.WideFactor);
            Console.WriteLine($"{name}: {allocated:F2} times the bytes, {time:F2} times the time");
            await Assert.That(allocated).IsLessThan(Growth.WideAllocatedLimit).Because(name);
            await Assert.That(time).IsLessThan(Growth.WideTimeLimit).Because(name);
        }
    }

    [Test]
    public async Task At_the_cap_a_line_draws_only_the_places_counted()
    {
        // 3,333 lines with "ab" three times: the cap (10,000) falls inside line 3,334, which has three more.
        var lines = Enumerable.Range(1, 3_400).Select(i => "ab ab ab").ToArray();
        var changed = (string[])lines.Clone();
        changed[0] = "ab ab ab changed";
        var diff = Diff(lines, changed);

        var found = DiffMatches.OfText(diff, DiffMode.Unified, "ab", matchCase: false);
        var last = found.All[^1];
        var drawn = Enumerable.Range(0, 3_400).Sum(line => found.On(DiffSide.Right, line).Count)
            + found.On(DiffSide.Left, 0).Count;

        await Assert.That(found.Count).IsEqualTo(10_000);
        await Assert.That(drawn).IsEqualTo(found.Count);
        await Assert.That(found.On(last.Side, last.Line).Count).IsEqualTo(1);
        await Assert.That(found.On(DiffSide.Right, last.Line + 1)).IsEmpty();
    }
}
