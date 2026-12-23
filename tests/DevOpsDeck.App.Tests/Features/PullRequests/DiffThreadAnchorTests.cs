using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The mapping between a diff row and a comment thread's anchor in Azure DevOps (<c>threadContext</c>: the side's line
/// and offset, the file's change tracking id and the iterations compared), both ways, in both modes and through
/// collapsed regions: what the diff places threads with and creates them from.
/// </summary>
public class DiffThreadAnchorTests
{
    private static readonly ChangedFile _file = new("/src/Retry.cs", FileChangeKind.Edited, null, ChangeTrackingId: 7);

    // 40 lines: line 5 changed, line 30 removed, a line added after 33 (new line 33); unchanged runs between them long
    // enough to collapse (lines 9 to 26 of the old side, and the last few).
    private static FileDiff Diff()
    {
        var old = Enumerable.Range(1, 40).Select(i => $"line {i}").ToList();
        var @new = old.ToList();
        @new[4] = "line 5 changed";
        @new.RemoveAt(29);
        @new.Insert(32, "added after 33");
        return FileDiff.Compute(DiffText.FromString(string.Join('\n', old) + "\n"), DiffText.FromString(string.Join('\n', @new) + "\n"), CancellationToken.None);
    }

    private static int Row(DiffLayout layout, Func<DiffRow, bool> match) => layout.Rows.Select((r, i) => (r, i)).First(x => match(x.r)).i;

    // The row a thread is shown under, as DiffThreadLayout.Place finds it: its last line's, or the gap that hides it.
    private static int RowOf(DiffLayout layout, DiffThreadAnchor anchor) => layout.RowOf(new DiffPosition(anchor.Side, anchor.EndLine));

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task An_added_line_is_anchored_on_the_new_side_with_the_iterations_and_tracking_id(DiffMode mode)
    {
        var layout = DiffLayout.Build(Diff(), mode);
        var row = Row(layout, r => r.HasNew && !r.HasOld && layout.Diff.New.Lines[r.NewLine] == "added after 33");

        var anchor = DiffThreadAnchor.ForRow(layout, row, null, _file, latestIteration: 3)!;

        await Assert.That(anchor).IsEqualTo(new DiffThreadAnchor("/src/Retry.cs", DiffSide.Right, 33, 1, 33, 15, 7, 1, 3));
        await Assert.That(RowOf(layout, anchor)).IsEqualTo(row);
    }

    [Test]
    public async Task A_removed_line_is_anchored_on_the_old_side()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);
        var row = Row(layout, r => r.Kind == DiffRowKind.Removed && layout.Diff.Old.Lines[r.OldLine] == "line 30");

        var anchor = DiffThreadAnchor.ForRow(layout, row, null, _file, 3)!;

        await Assert.That(anchor.Side).IsEqualTo(DiffSide.Left);
        await Assert.That(anchor.StartLine).IsEqualTo(30);
        await Assert.That(RowOf(layout, anchor)).IsEqualTo(row);
    }

    [Test]
    public async Task Side_by_side_the_side_clicked_decides_on_a_changed_row()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.SideBySide);
        var row = Row(layout, r => r.Kind == DiffRowKind.Changed);

        var left = DiffThreadAnchor.ForRow(layout, row, DiffSide.Left, _file, 3)!;
        var right = DiffThreadAnchor.ForRow(layout, row, DiffSide.Right, _file, 3)!;
        var either = DiffThreadAnchor.ForRow(layout, row, null, _file, 3)!;

        await Assert.That((left.Side, left.StartLine)).IsEqualTo((DiffSide.Left, 5));
        await Assert.That((right.Side, right.StartLine, right.EndOffset)).IsEqualTo((DiffSide.Right, 5, 15));
        await Assert.That(either.Side).IsEqualTo(DiffSide.Right);
        await Assert.That(RowOf(layout, left)).IsEqualTo(row);
        await Assert.That(RowOf(layout, right)).IsEqualTo(row);
    }

    [Test]
    public async Task An_unchanged_line_is_anchored_on_the_new_side_and_a_character_range_is_kept()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);
        var row = Row(layout, r => r.Kind == DiffRowKind.Context);

        var anchor = DiffThreadAnchor.ForRow(layout, row, null, _file, 3, characters: (2, 4))!;

        await Assert.That(anchor.Side).IsEqualTo(DiffSide.Right);
        await Assert.That((anchor.StartOffset, anchor.EndOffset)).IsEqualTo((3, 5));
    }

    [Test]
    public async Task A_gap_or_a_row_out_of_range_has_no_anchor()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);
        var gap = Row(layout, r => r.Kind == DiffRowKind.Gap);

        await Assert.That(DiffThreadAnchor.ForRow(layout, gap, null, _file, 3)).IsNull();
        await Assert.That(DiffThreadAnchor.ForRow(layout, -1, null, _file, 3)).IsNull();
        await Assert.That(DiffThreadAnchor.ForRow(layout, layout.Rows.Count, null, _file, 3)).IsNull();
    }

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task A_thread_in_a_collapsed_region_shows_under_its_gap_and_under_its_line_once_opened(DiffMode mode)
    {
        var diff = Diff();
        var collapsed = DiffLayout.Build(diff, mode);
        var opened = DiffLayout.Build(diff, mode, openAll: true);

        // Line 15 of the new side is unchanged and far from every change: hidden in the middle gap.
        var thread = DiffThreadAnchor.FromContext("/src/Retry.cs", (15, 1), (15, 8), null, null)!;

        var gapRow = RowOf(collapsed, thread);
        await Assert.That(collapsed.Rows[gapRow].Kind).IsEqualTo(DiffRowKind.Gap);
        var lineRow = RowOf(opened, thread);
        await Assert.That(opened.Rows[lineRow].NewLine).IsEqualTo(14);
        await Assert.That(DiffThreadAnchor.ForRow(opened, lineRow, DiffSide.Right, _file, 3)!.StartLine).IsEqualTo(15);
    }

    [Test]
    public async Task A_thread_context_maps_to_its_side_and_only_in_its_own_file()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);

        var right = DiffThreadAnchor.FromContext("/src/Retry.cs", (5, 1), null, (5, 1), null)!;
        var left = DiffThreadAnchor.FromContext("/src/Retry.cs", null, null, (30, 1), (30, 8))!;

        await Assert.That(right.Side).IsEqualTo(DiffSide.Right);
        await Assert.That(right.EndLine).IsEqualTo(5);
        await Assert.That(left.Side).IsEqualTo(DiffSide.Left);
        await Assert.That(layout.Rows[RowOf(layout, left)].Kind).IsEqualTo(DiffRowKind.Removed);
        var thread = new PullRequestThread(1, ThreadStatus.Active, "/src/Retry.cs", 5, []);
        await Assert.That(DiffThreads.IsOn(thread, _file)).IsTrue();
        await Assert.That(DiffThreads.IsOn(thread, _file with { Path = "/src/Other.cs" })).IsFalse();
        await Assert.That(DiffThreadAnchor.FromContext(null, (1, 1), null, null, null)).IsNull();
        await Assert.That(DiffThreadAnchor.FromContext("/src/Retry.cs", null, null, null, null)).IsNull();
    }

    [Test]
    public async Task A_line_past_the_end_of_the_file_is_not_in_this_diff()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);

        var thread = DiffThreadAnchor.FromContext("/src/Retry.cs", (99, 1), null, null, null)!;

        await Assert.That(RowOf(layout, thread)).IsEqualTo(-1);
    }

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task A_pinned_line_in_an_unchanged_run_shows_with_its_context_and_splits_the_gap(DiffMode mode)
    {
        var plain = DiffLayout.Build(Diff(), mode);
        var pinned = DiffLayout.Build(Diff(), mode, pinned: [new DiffPosition(DiffSide.Right, 18)]);

        await Assert.That(plain.RowOf(new DiffPosition(DiffSide.Right, 18))).IsGreaterThanOrEqualTo(0);
        await Assert.That(plain.Rows[plain.RowOf(new DiffPosition(DiffSide.Right, 18))].Kind).IsEqualTo(DiffRowKind.Gap);
        var row = pinned.RowOf(new DiffPosition(DiffSide.Right, 18));
        for (var i = row - DiffLayout.ContextLines; i <= row + DiffLayout.ContextLines; i++)
        {
            await Assert.That(pinned.Rows[i].Kind).IsEqualTo(DiffRowKind.Context);
        }

        await Assert.That(pinned.Rows[row - DiffLayout.ContextLines - 1].Kind).IsEqualTo(DiffRowKind.Gap);
        await Assert.That(pinned.Rows[row + DiffLayout.ContextLines + 1].Kind).IsEqualTo(DiffRowKind.Gap);
    }

    [Test]
    public async Task Text_selected_over_rows_is_a_range_on_one_side()
    {
        var layout = DiffLayout.Build(Diff(), DiffMode.Unified);
        var first = layout.RowOf(new DiffPosition(DiffSide.Right, 31));
        var last = layout.RowOf(new DiffPosition(DiffSide.Right, 33));

        var anchor = DiffThreadAnchor.ForRange(layout, new DiffTextRange(first, 2, last, 5, null), _file, 3)!;

        await Assert.That(anchor).IsEqualTo(new DiffThreadAnchor("/src/Retry.cs", DiffSide.Right, 31, 3, 33, 6, 7, 1, 3));

        // A drag that ends at the start of the next line covers the lines before it.
        var toNext = DiffThreadAnchor.ForRange(layout, new DiffTextRange(first, 0, first + 1, 0, null), _file, 3)!;
        await Assert.That((toNext.StartLine, toNext.EndLine)).IsEqualTo((31, 31));
    }

    [Test]
    public async Task Threads_on_an_earlier_version_are_told_apart_from_tracked_ones()
    {
        var anchor = new DiffThreadAnchor("/src/Retry.cs", DiffSide.Right, 12, 1, 12, 4, 7, 1, 2);
        PullRequestThread Thread(DiffThreadAnchor? a, ThreadTracking? tracking = null) =>
            new(1, default, a?.FilePath ?? "/src/Retry.cs", a?.EndLine, []) { Anchor = a, Tracking = tracking };

        // Written on iteration 2 and not tracked (Azure DevOps' answer without $iteration): on its line, with a note.
        await Assert.That(DiffThreads.Classify(Thread(anchor), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.OtherIteration(Thread(anchor), 3)).IsEqualTo(2);
        await Assert.That(DiffThreads.LineText(Thread(anchor), 3)).IsEqualTo("Written on iteration 2, the line may have moved");

        // Written on the latest, or tracked to it: on its line, nothing to say (or where it moved from).
        await Assert.That(DiffThreads.Classify(Thread(anchor with { SecondIteration = 3 }), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.OtherIteration(Thread(anchor with { SecondIteration = 3 }), 3)).IsEqualTo(0);
        await Assert.That(DiffThreads.Classify(Thread(anchor, new ThreadTracking(1, 3, 10, null)), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.LineText(Thread(anchor, new ThreadTracking(1, 3, 10, null)), 3)).IsEqualTo("Moved from line 10");

        // Tracked, with criteria naming another iteration than the latest (as Azure DevOps sent: threadContext line
        // 93, criteria from line 94 of iteration 9): threadContext is the tracked line; no "may have moved" note.
        await Assert.That(DiffThreads.Classify(Thread(anchor, new ThreadTracking(9, 9, 10, null)), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.OtherIteration(Thread(anchor, new ThreadTracking(9, 9, 10, null)), 3)).IsEqualTo(0);
        await Assert.That(DiffThreads.LineText(Thread(anchor, new ThreadTracking(9, 9, 10, null)), 3)).IsEqualTo("Moved from line 10");
        await Assert.That(DiffThreads.Classify(Thread(anchor with { Side = DiffSide.Left, FirstIteration = 2 }, new ThreadTracking(2, 9, 10, null)), _file, 3)).IsEqualTo(DiffThreadPlace.Line);

        // The latest unknown: no note.
        await Assert.That(DiffThreads.OtherIteration(Thread(anchor), 0)).IsEqualTo(0);

        // The original side: the base the diff shows (1, or the same as the right) is on its line, another base is earlier.
        var left = anchor with { Side = DiffSide.Left };
        await Assert.That(DiffThreads.Classify(Thread(left), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.OtherIteration(Thread(left), 3)).IsEqualTo(0);
        await Assert.That(DiffThreads.Classify(Thread(left with { FirstIteration = 2, SecondIteration = 2 }), _file, 3)).IsEqualTo(DiffThreadPlace.Line);
        await Assert.That(DiffThreads.Classify(Thread(left with { FirstIteration = 2, SecondIteration = 3 }), _file, 3)).IsEqualTo(DiffThreadPlace.Earlier);

        // No line: on the file; the file's old name: earlier.
        await Assert.That(DiffThreads.Classify(Thread(null), _file, 3)).IsEqualTo(DiffThreadPlace.File);
        await Assert.That(DiffThreads.Classify(Thread(anchor with { FilePath = "/src/Old.cs" }), _file with { OriginalPath = "/src/Old.cs" }, 3)).IsEqualTo(DiffThreadPlace.Earlier);
    }
}
