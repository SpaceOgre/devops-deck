using System.Text;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Design.Diff;

public class DiffModelTests
{
    private static DiffText Text(params string[] lines) => DiffText.FromString(string.Join("\n", lines) + "\n");

    private static string[] Numbered(int count, string prefix = "line") =>
        [.. Enumerable.Range(1, count).Select(i => $"{prefix} {i}")];

    [Test]
    public async Task Myers_finds_a_shortest_edit_like_a_plain_lcs()
    {
        var random = new Random(4821);
        for (var round = 0; round < 300; round++)
        {
            var a = Enumerable.Range(0, random.Next(0, 40)).Select(_ => random.Next(0, 5)).ToArray();
            var b = Enumerable.Range(0, random.Next(0, 40)).Select(_ => random.Next(0, 5)).ToArray();
            var spans = MyersDiff.Compute(a, b);
            var equal = spans.Where(s => s.Kind == DiffSpanKind.Equal).Sum(s => s.Length);
            await Assert.That(equal).IsEqualTo(Lcs(a, b));

            // The spans cover both sides in order, and equal runs are equal.
            int oi = 0, ni = 0;
            foreach (var span in spans)
            {
                await Assert.That(span.OldStart).IsEqualTo(oi);
                await Assert.That(span.NewStart).IsEqualTo(ni);
                for (var k = 0; k < span.Length && span.Kind == DiffSpanKind.Equal; k++)
                {
                    await Assert.That(a[oi + k]).IsEqualTo(b[ni + k]);
                }

                oi += span.Kind == DiffSpanKind.Inserted ? 0 : span.Length;
                ni += span.Kind == DiffSpanKind.Deleted ? 0 : span.Length;
            }

            await Assert.That(oi).IsEqualTo(a.Length);
            await Assert.That(ni).IsEqualTo(b.Length);
        }
    }

    [Test]
    public async Task Myers_stops_when_cancelled()
    {
        var a = Enumerable.Range(0, 5000).ToArray();
        var b = Enumerable.Range(0, 5000).Select(i => -i - 1).ToArray();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.That(() => MyersDiff.Compute(a, b, null, cancel.Token)).Throws<OperationCanceledException>();
    }

    [Test]
    public async Task Over_its_time_budget_the_rest_shows_as_replaced()
    {
        var random = new Random(7);
        var a = Enumerable.Range(0, 3000).Select(_ => random.Next(0, 2)).ToArray();
        var b = Enumerable.Range(0, 3000).Select(_ => random.Next(0, 2)).ToArray();
        var spans = MyersDiff.Compute(a, b, TimeSpan.Zero);
        await Assert.That(spans.Where(s => s.Kind != DiffSpanKind.Inserted).Sum(s => s.Length)).IsEqualTo(3000);
        await Assert.That(spans.Where(s => s.Kind != DiffSpanKind.Deleted).Sum(s => s.Length)).IsEqualTo(3000);
    }

    // One search over two texts without a line in common, with a short time and with all it wants: a load on the machine
    // only leaves less work in the short time.
    [Test]
    public async Task The_time_budget_ends_a_search_that_has_begun()
    {
        const int Lines = 12_000;
        int[] a = [.. Enumerable.Range(0, Lines)];
        int[] b = [.. Enumerable.Range(Lines, Lines)];

        var (_, time) = Growth.Ratios(size => MyersDiff.Compute(a, b, size == 1 ? TimeSpan.FromMilliseconds(5) : TimeSpan.FromHours(1)), small: 1, rounds: 1);

        await Assert.That(time).IsGreaterThan(Growth.Factor);
    }

    [Test]
    public async Task A_change_in_the_middle_is_one_block_with_three_lines_of_context_and_gaps()
    {
        var old = Numbered(40);
        var @new = old.ToArray();
        @new[19] = "line 20 changed";
        var diff = FileDiff.Compute(Text(old), Text(@new));

        await Assert.That(diff.Blocks).IsEquivalentTo([new DiffBlock(19, 1, 19, 1)]);
        await Assert.That(diff.Added).IsEqualTo(1);
        await Assert.That(diff.Removed).IsEqualTo(1);

        var layout = DiffLayout.Build(diff, DiffMode.Unified);
        var kinds = layout.Rows.Select(r => r.Kind).ToArray();
        await Assert.That(kinds).IsEquivalentTo(
        [
            DiffRowKind.Gap,
            DiffRowKind.Context, DiffRowKind.Context, DiffRowKind.Context,
            DiffRowKind.Removed, DiffRowKind.Added,
            DiffRowKind.Context, DiffRowKind.Context, DiffRowKind.Context,
            DiffRowKind.Gap,
        ]);
        await Assert.That(layout.Rows[0].Count).IsEqualTo(16);
        await Assert.That(layout.Rows[^1].Count).IsEqualTo(17);
        await Assert.That(layout.ChangeRows).IsEquivalentTo([4]);
    }

    [Test]
    public async Task Fewer_than_four_hidden_lines_are_shown_instead()
    {
        var old = Numbered(12);
        var @new = old.ToArray();
        @new[1] = "two";
        @new[10] = "eleven";
        var layout = DiffLayout.Build(FileDiff.Compute(Text(old), Text(@new)), DiffMode.Unified);

        // Between the changes: lines 3 to 10, eight lines, 3 + 3 context leaves 2 hidden: all show.
        await Assert.That(layout.HasGaps).IsFalse();
        await Assert.That(layout.Rows.Count).IsEqualTo(14);
    }

    [Test]
    public async Task Opening_a_gap_shows_all_of_it_and_open_all_opens_every_one()
    {
        var old = Numbered(60);
        var @new = old.ToArray();
        @new[29] = "changed";
        var diff = FileDiff.Compute(Text(old), Text(@new));
        var layout = DiffLayout.Build(diff, DiffMode.Unified);
        var first = layout.Rows[0];

        var opened = DiffLayout.Build(diff, DiffMode.Unified, new HashSet<int> { DiffLayout.GapKey(first) });
        await Assert.That(opened.Rows[0].Kind).IsEqualTo(DiffRowKind.Context);
        await Assert.That(opened.Rows.Count(r => r.Kind == DiffRowKind.Gap)).IsEqualTo(1);

        var all = DiffLayout.Build(diff, DiffMode.Unified, openAll: true);
        await Assert.That(all.HasGaps).IsFalse();
        await Assert.That(all.Rows.Count).IsEqualTo(61);
    }

    [Test]
    public async Task Side_by_side_pairs_removed_and_added_lines_and_pads_the_shorter_side()
    {
        var diff = FileDiff.Compute(Text("a", "b", "c", "z"), Text("a", "B", "C", "D", "E", "z"));
        var layout = DiffLayout.Build(diff, DiffMode.SideBySide);
        await Assert.That(layout.Rows).IsEquivalentTo(
        [
            new DiffRow(DiffRowKind.Context, 0, 0),
            new DiffRow(DiffRowKind.Changed, 1, 1),
            new DiffRow(DiffRowKind.Changed, 2, 2),
            new DiffRow(DiffRowKind.Added, -1, 3),
            new DiffRow(DiffRowKind.Added, -1, 4),
            new DiffRow(DiffRowKind.Context, 3, 5),
        ]);
    }

    [Test]
    public async Task Word_changes_mark_only_what_changed_in_a_line()
    {
        var (removed, added) = FileDiff.WordChanges("var budget = new RetryBudget(3);", "var budget = new TenantBudget(5);");
        await Assert.That(removed).IsEquivalentTo([new CharRange(17, 11), new CharRange(29, 1)]);
        await Assert.That(added).IsEquivalentTo([new CharRange(17, 12), new CharRange(30, 1)]);
    }

    [Test]
    public async Task Lines_that_share_too_little_change_whole()
    {
        var (removed, added) = FileDiff.WordChanges("return x;", "throw new InvalidOperationException(\"no\");");
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Words_are_identifier_runs_white_space_runs_and_single_marks()
    {
        await Assert.That(FileDiff.Words("a.bc(d_1)  x")).IsEquivalentTo(
        [
            new CharRange(0, 1), new CharRange(1, 1), new CharRange(2, 2), new CharRange(4, 1),
            new CharRange(5, 3), new CharRange(8, 1), new CharRange(9, 2), new CharRange(11, 1),
        ]);
    }

    [Test]
    public async Task The_diff_keeps_word_changes_for_paired_lines()
    {
        var diff = FileDiff.Compute(Text("int retries = 3;"), Text("int retries = 5;"));
        await Assert.That(diff.OldWords(0)).IsEquivalentTo([new CharRange(14, 1)]);
        await Assert.That(diff.NewWords(0)).IsEquivalentTo([new CharRange(14, 1)]);
    }

    [Test]
    public async Task A_line_end_change_alone_changes_no_line_and_is_said()
    {
        var old = DiffText.Read(Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\n"));
        var @new = DiffText.Read(Encoding.UTF8.GetBytes("one\ntwo\nthree\n"));
        var diff = FileDiff.Compute(old, @new);

        await Assert.That(diff.Blocks).IsEmpty();
        await Assert.That(diff.OnlyLineEndingsChanged).IsTrue();
        await Assert.That(diff.LineEndingNote).IsEqualTo("Only the line endings changed: CRLF → LF. No line is shown as changed.");
    }

    [Test]
    public async Task Line_ends_changed_with_edits_are_said_but_lines_compare_without_them()
    {
        var diff = FileDiff.Compute(
            DiffText.Read(Encoding.UTF8.GetBytes("a\r\nb\r\nc\r\n")),
            DiffText.Read(Encoding.UTF8.GetBytes("a\nB\nc\n")));
        await Assert.That(diff.Blocks).IsEquivalentTo([new DiffBlock(1, 1, 1, 1)]);
        await Assert.That(diff.LineEndingNote).IsEqualTo("Line endings also changed: CRLF → LF; lines are compared without them.");
    }

    [Test]
    public async Task A_newline_added_at_the_end_changes_the_last_line_and_shows_the_note_row()
    {
        var old = DiffText.FromString("a\nb");
        var @new = DiffText.FromString("a\nb\n");
        var diff = FileDiff.Compute(old, @new);

        await Assert.That(diff.NewlineAtEndChanged).IsTrue();
        await Assert.That(diff.Blocks).IsEquivalentTo([new DiffBlock(1, 1, 1, 1)]);

        var unified = DiffLayout.Build(diff, DiffMode.Unified);
        await Assert.That(unified.Rows.Select(r => r.Kind)).IsEquivalentTo(
            [DiffRowKind.Context, DiffRowKind.Removed, DiffRowKind.NoNewline, DiffRowKind.Added]);
        await Assert.That(unified.Rows[2]).IsEqualTo(new DiffRow(DiffRowKind.NoNewline, 1, -1));

        var sideBySide = DiffLayout.Build(diff, DiffMode.SideBySide);
        await Assert.That(sideBySide.Rows.Select(r => r.Kind)).IsEquivalentTo(
            [DiffRowKind.Context, DiffRowKind.Changed, DiffRowKind.NoNewline]);
    }

    [Test]
    public async Task Both_sides_without_a_final_newline_compare_equal()
    {
        var diff = FileDiff.Compute(DiffText.FromString("a\nb"), DiffText.FromString("a\nb"));
        await Assert.That(diff.Blocks).IsEmpty();
        await Assert.That(diff.NewlineAtEndChanged).IsFalse();
    }

    [Test]
    public async Task An_added_file_is_all_added_and_a_deleted_file_all_removed()
    {
        var added = DiffLayout.Build(FileDiff.Compute(DiffText.Empty, Text("a", "b")), DiffMode.SideBySide);
        await Assert.That(added.Rows).IsEquivalentTo([new DiffRow(DiffRowKind.Added, -1, 0), new DiffRow(DiffRowKind.Added, -1, 1)]);

        var deleted = DiffLayout.Build(FileDiff.Compute(Text("a", "b"), DiffText.Empty), DiffMode.Unified);
        await Assert.That(deleted.Rows).IsEquivalentTo([new DiffRow(DiffRowKind.Removed, 0, -1), new DiffRow(DiffRowKind.Removed, 1, -1)]);
        await Assert.That(deleted.Diff.NewlineAtEndChanged).IsFalse();
    }

    [Test]
    public async Task Two_empty_sides_have_no_rows()
    {
        var layout = DiffLayout.Build(FileDiff.Compute(DiffText.Empty, DiffText.FromString(string.Empty)), DiffMode.Unified);
        await Assert.That(layout.Rows).IsEmpty();
        await Assert.That(layout.Diff.LineEndingNote).IsNull();
    }

    [Test]
    public async Task A_rename_without_edits_shows_the_file_folded_in_one_gap()
    {
        var lines = Numbered(30);
        var layout = DiffLayout.Build(FileDiff.Compute(Text(lines), Text(lines)), DiffMode.Unified);
        await Assert.That(layout.Rows).IsEquivalentTo([new DiffRow(DiffRowKind.Gap, 0, 0, 30)]);
        await Assert.That(layout.ChangeRows).IsEmpty();
    }

    [Test]
    public async Task A_rename_with_edits_is_a_diff_like_any_edit()
    {
        var old = Numbered(10);
        var @new = old.Append("line 11").ToArray();
        var diff = FileDiff.Compute(Text(old), Text(@new));
        await Assert.That(diff.Blocks).IsEquivalentTo([new DiffBlock(10, 0, 10, 1)]);
    }

    [Test]
    public async Task Change_navigation_goes_between_the_first_rows_of_changes()
    {
        var old = Numbered(50);
        var @new = old.ToArray();
        @new[5] = "x";
        @new[40] = "y";
        var layout = DiffLayout.Build(FileDiff.Compute(Text(old), Text(@new)), DiffMode.SideBySide);
        var first = layout.ChangeRows[0];
        var second = layout.ChangeRows[1];

        await Assert.That(layout.NextChange(-1)).IsEqualTo(first);
        await Assert.That(layout.NextChange(first)).IsEqualTo(second);
        await Assert.That(layout.NextChange(second)).IsEqualTo(-1);
        await Assert.That(layout.PreviousChange(second)).IsEqualTo(first);
        await Assert.That(layout.PreviousChange(first)).IsEqualTo(-1);
        await Assert.That(layout.ChangeIndexOf(second + 1)).IsEqualTo(1);
    }

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task A_line_maps_to_its_row_and_back_in_both_modes(DiffMode mode)
    {
        var old = Numbered(60);
        var @new = old.Take(29).Append("inserted").Concat(old.Skip(30)).ToArray();
        var layout = DiffLayout.Build(FileDiff.Compute(Text(old), Text(@new)), mode);

        for (var row = 0; row < layout.Rows.Count; row++)
        {
            var (left, right) = layout.PositionsOf(row);
            if (left is { } l)
            {
                await Assert.That(layout.RowOf(l)).IsEqualTo(row);
            }

            if (right is { } r)
            {
                await Assert.That(layout.RowOf(r)).IsEqualTo(row);
            }
        }

        // Line 30 changed: the left one is removed, the right one added.
        var removedRow = layout.RowOf(new DiffPosition(DiffSide.Left, 30));
        var addedRow = layout.RowOf(new DiffPosition(DiffSide.Right, 30));
        await Assert.That(layout.Rows[removedRow].OldLine).IsEqualTo(29);
        await Assert.That(layout.Rows[addedRow].NewLine).IsEqualTo(29);
        await Assert.That(addedRow == removedRow).IsEqualTo(mode == DiffMode.SideBySide);
    }

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task A_line_in_a_gap_maps_to_the_gap_row_until_it_is_opened(DiffMode mode)
    {
        var old = Numbered(60);
        var @new = old.ToArray();
        @new[49] = "changed";
        var diff = FileDiff.Compute(Text(old), Text(@new));
        var layout = DiffLayout.Build(diff, mode);
        var position = new DiffPosition(DiffSide.Right, 10);

        await Assert.That(layout.IsHidden(position)).IsTrue();
        var gap = layout.Rows[layout.RowOf(position)];
        await Assert.That(gap.Kind).IsEqualTo(DiffRowKind.Gap);

        var opened = DiffLayout.Build(diff, mode, new HashSet<int> { DiffLayout.GapKey(gap) });
        var row = opened.RowOf(position);
        await Assert.That(opened.IsHidden(position)).IsFalse();
        await Assert.That(opened.Rows[row]).IsEqualTo(new DiffRow(DiffRowKind.Context, 9, 9));
        await Assert.That(opened.RowOf(new DiffPosition(DiffSide.Left, 61))).IsEqualTo(-1);
    }

    [Test]
    public async Task Text_reads_utf8_with_and_without_a_bom_and_utf16()
    {
        var plain = DiffText.Read(Encoding.UTF8.GetBytes("Åland\n"));
        await Assert.That(plain.Encoding).IsEqualTo(TextEncodingKind.Utf8);
        await Assert.That(plain.Lines).IsEquivalentTo(["Åland"]);

        var bom = DiffText.Read([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Åland\n")]);
        await Assert.That(bom.Encoding).IsEqualTo(TextEncodingKind.Utf8Bom);
        await Assert.That(bom.Lines).IsEquivalentTo(["Åland"]);

        var little = DiffText.Read([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\nb")]);
        await Assert.That(little.Encoding).IsEqualTo(TextEncodingKind.Utf16LittleEndian);
        await Assert.That(little.Lines).IsEquivalentTo(["a", "b"]);
        await Assert.That(little.EndsWithNewline).IsFalse();
        await Assert.That(little.EndingsName).IsEqualTo("CRLF");

        var big = DiffText.Read([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("x\n")]);
        await Assert.That(big.Encoding).IsEqualTo(TextEncodingKind.Utf16BigEndian);
        await Assert.That(big.Lines).IsEquivalentTo(["x"]);
    }

    [Test]
    public async Task Invalid_utf8_is_read_as_latin1_and_a_nul_byte_means_binary()
    {
        var latin = DiffText.Read([0x63, 0x61, 0x66, 0xE9, 0x0A]);
        await Assert.That(latin.Encoding).IsEqualTo(TextEncodingKind.Latin1);
        await Assert.That(latin.Lines).IsEquivalentTo(["café"]);

        var binary = DiffText.Read([0x89, 0x50, 0x4E, 0x47, 0x00, 0x01]);
        await Assert.That(binary.IsBinary).IsTrue();
        await Assert.That(binary.Lines).IsEmpty();
    }

    [Test]
    public async Task Mixed_and_lone_cr_line_ends_split_and_are_named()
    {
        var text = DiffText.Read(Encoding.UTF8.GetBytes("a\rb\nc\r\n"));
        await Assert.That(text.Lines).IsEquivalentTo(["a", "b", "c"]);
        await Assert.That(text.EndingsName).IsEqualTo("mixed");
        await Assert.That(DiffText.FromString("\n").Lines).IsEquivalentTo([string.Empty]);
    }

    [Test]
    public async Task An_encoding_change_is_said()
    {
        var diff = FileDiff.Compute(
            DiffText.Read([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a\n")]),
            DiffText.Read(Encoding.UTF8.GetBytes("a\n")));
        await Assert.That(diff.EncodingNote).IsEqualTo("Encoding changed: UTF-8 with BOM → UTF-8.");
        await Assert.That(diff.Blocks).IsEmpty();
    }

    private static int Lcs(int[] a, int[] b)
    {
        var table = new int[a.Length + 1, b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                table[i, j] = a[i - 1] == b[j - 1] ? table[i - 1, j - 1] + 1 : Math.Max(table[i - 1, j], table[i, j - 1]);
            }
        }

        return table[a.Length, b.Length];
    }
}
