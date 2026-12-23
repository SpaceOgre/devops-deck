using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Comments in a file's diff against !4821 of the default fixtures: where each thread sits (its line in both modes, the
/// file's own, an earlier version's, a tracked one, a range), a thread in an unchanged region, the selection shared with
/// the Comments tab, the thread actions and Comment on line from the diff, the counts, and what it costs.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DiffThreadsTests
{
    private const string Pr4821 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821";

    private static async Task<(DefaultFixtures Fixtures, TestServices Test, PullRequestPanel Panel)> OpenAsync(string path, DiffMode mode = DiffMode.Unified)
    {
        var fixtures = new DefaultFixtures();
        var test = fixtures.Services();
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        await Assert.That(panel.Detail.StartAction("open-file:" + path)).IsTrue();
        await panel.Detail.AllLoaded;
        panel.Detail.FileDiff.SetMode(mode);
        return (fixtures, test, panel);
    }

    // The line a thread's row shows on its side.
    private static int? LineAt(FileDiffViewModel diff, int threadId, DiffSide side)
    {
        var row = diff.RowOfThread(threadId)!.Value;
        var (left, right) = diff.Layout!.PositionsOf(row);
        return (side == DiffSide.Left ? left : right)?.Line;
    }

    private static DiffThreadItem Item(FileDiffViewModel diff, int threadId) =>
        diff.Annotations!.Select(a => a.Content).OfType<DiffThreadItem>().Single(i => i.Thread.Id == threadId);

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task Each_thread_sits_under_its_line_on_its_side(DiffMode mode)
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs", mode);
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var diff = panel.Detail.FileDiff;

        // On an added line, a context line, a removed line (the original side), a range and a tracked one.
        await Assert.That(LineAt(diff, 8, DiffSide.Right)).IsEqualTo(28);
        await Assert.That(LineAt(diff, 1, DiffSide.Right)).IsEqualTo(42);
        await Assert.That(LineAt(diff, 9, DiffSide.Left)).IsEqualTo(38);
        await Assert.That(LineAt(diff, 14, DiffSide.Right)).IsEqualTo(23);
        await Assert.That(LineAt(diff, 12, DiffSide.Right)).IsEqualTo(36);
        var annotations = diff.Annotations!;
        if (mode == DiffMode.SideBySide)
        {
            await Assert.That(annotations.Single(a => a.Content is DiffThreadItem { Thread.Id: 9 }).Side).IsEqualTo(DiffSide.Left);
            await Assert.That(annotations.Single(a => a.Content is DiffThreadItem { Thread.Id: 8 }).Side).IsEqualTo(DiffSide.Right);
        }

        // Tracked with criteria naming iteration 2, not the latest, as Azure DevOps answered (written on line 52, past
        // this version's end): threadContext's line, and where it moved from; no "may have moved" note.
        await Assert.That(LineAt(diff, 17, DiffSide.Right)).IsEqualTo(44);
        await Assert.That(Item(diff, 17).PlaceText).IsEqualTo("Moved from line 52");

        // Written on iteration 2 and returned with no tracked position: on its line number, with a note.
        await Assert.That(LineAt(diff, 13, DiffSide.Right)).IsEqualTo(31);
        await Assert.That(Item(diff, 13).PlaceText).IsEqualTo("Written on iteration 2, the line may have moved");

        // The file's own thread at the top, then the heading and the thread on an earlier version: an original-side line
        // written against iteration 2, not the base the diff shows.
        await Assert.That(diff.RowOfThread(11)).IsEqualTo(-1);
        await Assert.That(Item(diff, 11).PlaceText).IsEqualTo("On the file");
        await Assert.That(diff.RowOfThread(16)).IsEqualTo(-1);
        await Assert.That(Item(diff, 16).PlaceText).IsEqualTo("Line 10 of the original in iteration 2");
        var top = annotations.Where(a => a.Row == -1).Select(a => a.Content).ToList();
        await Assert.That(top[0]).IsSameReferenceAs(Item(diff, 11));
        await Assert.That(top[1]).IsTypeOf<DiffThreadHeading>();
        await Assert.That(((DiffThreadHeading)top[1]).Text).IsEqualTo(DiffThreads.EarlierHeading);

        // What the line alone does not say: a range, the original side, where a tracked thread was written.
        await Assert.That(Item(diff, 14).PlaceText).IsEqualTo("Lines 22–23");
        await Assert.That(Item(diff, 9).PlaceText).IsEqualTo("On the original");
        await Assert.That(Item(diff, 12).PlaceText).IsEqualTo("Moved from line 30");

        // A resolved thread is one line until opened; the range is marked on both its lines.
        await Assert.That(Item(diff, 10).IsCollapsed).IsTrue();
        await Assert.That(Item(diff, 10).CollapsedText).IsEqualTo("Resolved · Noor Sample · 2 comments");
        var range = diff.Highlights!.Single(h => h.LastRow == diff.RowOfThread(14));
        await Assert.That(range.LastRow - range.FirstRow).IsEqualTo(1);
        await Assert.That(diff.ThreadsText).IsEqualTo("10 threads, 8 unresolved");
    }

    [Test]
    public async Task A_thread_in_an_unchanged_region_keeps_its_line_and_context_shown()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/ExportWorker.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var diff = panel.Detail.FileDiff;

        await Assert.That(LineAt(diff, 3, DiffSide.Right)).IsEqualTo(17);
        var row = diff.RowOfThread(3)!.Value;
        for (var i = row - DiffLayout.ContextLines; i <= row + DiffLayout.ContextLines; i++)
        {
            await Assert.That(diff.Layout!.Rows[i].Kind).IsNotEqualTo(DiffRowKind.Gap);
        }
    }

    [Test]
    public async Task Hide_resolved_hides_them_in_every_file_and_show_brings_them_back()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var diff = detail.FileDiff;
        await Assert.That(diff.ResolvedToggleText).IsEqualTo("Hide resolved (2)");

        await Assert.That(detail.StartAction(PullRequestActions.ToggleResolvedInDiff.Name)).IsTrue();
        await Assert.That(diff.RowOfThread(10)).IsNull();
        await Assert.That(diff.ResolvedToggleText).IsEqualTo("Show resolved (2)");

        await Assert.That(detail.StartAction("open-file:/src/Export/ExportWorker.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(diff.RowOfThread(3)).IsNull();

        await Assert.That(detail.StartAction(PullRequestActions.ToggleResolvedInDiff.Name)).IsTrue();
        await Assert.That(diff.RowOfThread(3)).IsNotNull();
    }

    [Test]
    public async Task The_selection_is_one_per_pull_request_and_shift_j_walks_the_files_threads()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var diff = detail.FileDiff;

        // Opening the file selected its first unresolved thread (the selected one, 9, the newest, is on it already).
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(detail.Tab).IsNotEqualTo(PullRequestTab.Comments);

        // Shift+J / Shift+K go along the file's threads in the diff's order (top first, then by line), staying in it.
        var order = diff.ThreadOrder.Select(i => i.Thread.Id).ToList();
        await Assert.That(order.Take(2)).IsEquivalentTo([11, 16]);
        var at = order.IndexOf(9);
        await Assert.That(detail.StartAction(PullRequestActions.NextThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(order[at + 1]);
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.StartAction(PullRequestActions.PreviousThread)).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(Item(diff, 9).Thread.IsSelected).IsTrue();

        // A thread picked on the Comments tab is the diff's too.
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 1));
        var nine = detail.Comments.UnresolvedThreads.Single(t => t.Id == 9);
        detail.Comments.SelectThread(nine);
        await Assert.That(diff.Highlights!.Single(h => h.IsSelected).Side).IsEqualTo(DiffSide.Left);

        // A thread not in this diff (on the pull request itself) is not acted on from it.
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
        await Assert.That(detail.StartAction(PullRequestActions.Reply.Name)).IsFalse();
        await Assert.That(detail.IsDiffOpen).IsTrue();
    }

    [Test]
    public async Task Resolve_from_the_diff_updates_it_in_place()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var diff = detail.FileDiff;
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 8));
        var layout = diff.Layout;
        var item = Item(diff, 8);
        var file = diff.File;

        // Direct: sent at once, no dialog.
        await Assert.That(detail.StartAction(PullRequestActions.ResolveThread.Name)).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.IsConfirming).IsFalse();
        await detail.AllLoaded;

        // Sent, the threads read again: the same file open, the same layout (nothing to scroll), the same thread row.
        await Assert.That(fixtures.Bodies.Single().Method).IsEqualTo("PATCH");
        await Assert.That(fixtures.Bodies.Single().Uri).IsEqualTo($"{Pr4821}/threads/8?api-version=7.1");
        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"status":2}""");
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(diff.File).IsEqualTo(file);
        await Assert.That(diff.Layout).IsSameReferenceAs(layout);
        await Assert.That(Item(diff, 8)).IsSameReferenceAs(item);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(8);
    }

    [Test]
    public async Task Comment_on_line_sends_the_lines_context_for_an_added_line()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        // The cursor starts on the first change: line 2 of the new side, added.
        await Assert.That(detail.FileDiff.CursorRow).IsEqualTo(detail.FileDiff.Layout!.ChangeRows[0]);
        await Assert.That(detail.StartAction(PullRequestActions.NewComment.Name)).IsTrue();
        var action = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(action.Title).IsEqualTo("Comment on src/Export/RetryBudget.cs, line 2?");
        test.Services.Actions.Comment = "Needed?";
        var body = """{"comments":[{"parentCommentId":0,"content":"Needed?","commentType":1}],"status":1,"threadContext":{"filePath":"/src/Export/RetryBudget.cs","rightFileStart":{"line":2,"offset":1},"rightFileEnd":{"line":2,"offset":37}},"pullRequestThreadContext":{"changeTrackingId":2,"iterationContext":{"firstComparingIteration":1,"secondComparingIteration":3}}}""";
        await Assert.That(test.Services.Actions.PendingDetails).StartsWith($"POST {Pr4821}/threads?api-version=7.1\n{body}");
        await Assert.That(test.Services.Actions.PendingSubjectCode).Contains("using System.Collections.Concurrent;");
        // The words name the iteration the request anchors to, not "the latest", which a later push would make untrue.
        await Assert.That(test.Services.Actions.PendingConsequence)
            .StartsWith("Starts a new active thread on these lines of the file as of iteration 3, the latest when this diff was read:");
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies).IsEquivalentTo([("POST", $"{Pr4821}/threads?api-version=7.1", body)]);
        await Assert.That(detail.IsDiffOpen).IsTrue();
    }

    [Test]
    [Arguments(DiffSide.Left, 38, "of the original", "\"leftFileStart\":{\"line\":38,\"offset\":1},\"leftFileEnd\":{\"line\":38,\"offset\":43}")]
    [Arguments(DiffSide.Right, 42, "", "\"rightFileStart\":{\"line\":42,\"offset\":1},\"rightFileEnd\":{\"line\":42,\"offset\":10}")]
    public async Task Comment_on_a_removed_or_unchanged_line_names_its_side(DiffSide side, int line, string words, string context)
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction($"line:{(side == DiffSide.Left ? "left:" : string.Empty)}{line}")).IsTrue();

        var anchor = detail.FileDiff.CommentAnchor!;
        await Assert.That(anchor.Side).IsEqualTo(side);
        await Assert.That(detail.StartAction(PullRequestActions.CommentOnLine.Name)).IsTrue();
        var action = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(action.Title).Contains($"line {line}");
        await Assert.That(action.Title.Contains("of the original", StringComparison.Ordinal)).IsEqualTo(words.Length > 0);
        test.Services.Actions.Comment = "Why?";
        await Assert.That(test.Services.Actions.PendingDetails).Contains(context);
        await Assert.That(test.Services.Actions.PendingConsequence).StartsWith(side == DiffSide.Left
            ? "Starts a new active thread on these lines of the original file, the side before the change, compared with iteration 3:"
            : "Starts a new active thread on these lines of the file as of iteration 3, the latest when this diff was read:");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task Text_selected_over_two_lines_comments_on_the_range()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var diff = detail.FileDiff;
        var first = diff.Layout!.RowOf(new DiffPosition(DiffSide.Right, 22));
        var last = diff.Layout.RowOf(new DiffPosition(DiffSide.Right, 23));
        diff.SelectedRange = new DiffTextRange(first, 4, last, 12, null);

        var anchor = diff.CommentAnchor!;
        await Assert.That((anchor.Side, anchor.StartLine, anchor.StartOffset, anchor.EndLine, anchor.EndOffset)).IsEqualTo((DiffSide.Right, 22, 5, 23, 13));
        await Assert.That(detail.StartAction(PullRequestActions.CommentOnLine.Name)).IsTrue();
        var action = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(action.Title).IsEqualTo("Comment on src/Export/RetryBudget.cs, lines 22–23?");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task Show_in_diff_opens_the_file_at_the_thread_and_next_unresolved_goes_across_files()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("tab:comments")).IsTrue();
        var nine = detail.Comments.UnresolvedThreads.Single(t => t.Id == 9);
        await Assert.That(nine.IsOnFile).IsTrue();
        await Assert.That(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2).IsOnFile).IsFalse();

        // Enter on the Comments tab (its links are the threads) shows the selected one in its diff.
        detail.Comments.SelectThread(nine);
        await Assert.That(detail.PaneLinks!.OpenCurrent()).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/RetryBudget.cs");
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);
        await Assert.That(detail.FileDiff.CursorRow).IsEqualTo(detail.FileDiff.RowOfThread(9));

        // The next file with an unresolved thread is TenantBudget.cs, opened at it; then round to RetryBudget.cs.
        await Assert.That(detail.StartAction(PullRequestActions.NextUnresolvedFile.Name)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/TenantBudget.cs");
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(15);
        await Assert.That(detail.StartAction(PullRequestActions.NextUnresolvedFile.Name)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/RetryBudget.cs");
    }

    [Test]
    public async Task The_files_count_the_comments_tab_and_the_diff_agree()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var file = detail.FileTree.FileRows.Single(f => f.Path == "/src/Export/RetryBudget.cs");

        var inDiff = detail.FileDiff.ThreadOrder.Where(i => i.Thread.IsUnresolved).Select(i => i.Thread.Id).ToList();
        var onTab = detail.Comments.UnresolvedThreads.Where(t => t.Thread.FilePath == file.Path).Select(t => t.Id).ToList();
        await Assert.That(inDiff).IsEquivalentTo(onTab);
        await Assert.That(file.UnresolvedThreads).IsEqualTo(inDiff.Count);
    }

    [Test]
    public async Task Opening_a_diff_with_threads_reads_only_its_blobs()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        var before = fixtures.Requests.Count;

        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.Annotations!.Count).IsGreaterThan(5);
        await Assert.That(fixtures.Requests.Skip(before).All(r => r.Contains("/blobs/", StringComparison.Ordinal))).IsTrue();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 2);
    }

    [Test]
    public async Task Closing_the_diff_lets_its_thread_controls_go_and_showing_it_again_reads_nothing()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var count = detail.FileDiff.Annotations!.Count;
        var layout = detail.FileDiff.Layout;

        await Assert.That(detail.StartAction(PullRequestActions.CloseDiff.Name)).IsTrue();
        await Assert.That(detail.FileDiff.Annotations).IsNull();
        var before = fixtures.Requests.Count;

        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.Annotations!.Count).IsEqualTo(count);
        await Assert.That(detail.FileDiff.Layout).IsSameReferenceAs(layout);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_tracked_thread_on_an_added_file_sits_on_its_tracked_line()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/TenantBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var diff = detail.FileDiff;

        // Tracked from line 29 to 28 (threadContext the tracked line, trackingCriteria where it was written): on line 28.
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/pullRequests/4821/threads", StringComparison.Ordinal) && r.Contains("iteration=3", StringComparison.Ordinal))).IsTrue();
        await Assert.That(LineAt(diff, 15, DiffSide.Right)).IsEqualTo(28);
        await Assert.That(Item(diff, 15).PlaceText).IsEqualTo("Moved from line 29");
        await Assert.That(diff.Annotations!.Any(a => a.Content is DiffThreadHeading)).IsFalse();

        // The Comments tab, the Files tab's count and the diff show the same (tracked) thread.
        await Assert.That(detail.FileTree.FileRows.Single(f => f.Name == "TenantBudget.cs").UnresolvedThreads).IsEqualTo(1);
        await Assert.That(detail.Comments.UnresolvedThreads.Single(t => t.Id == 15).Thread.Anchor!.EndLine).IsEqualTo(28);
    }

    [Test]
    public async Task An_untracked_line_past_the_end_of_an_edited_file_goes_to_the_earlier_block()
    {
        var (fixtures, test, panel) = await OpenAsync("/src/Export/RetryBudget.cs");
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var diff = panel.Detail.FileDiff;
        var row = panel.Detail.Comments.UnresolvedThreads.Single(t => t.Id == 13);

        // Written on line 80 of iteration 2 and returned with no tracked position: this version has 47 lines.
        row.Update(row.Thread with { Anchor = row.Thread.Anchor! with { StartLine = 80, EndLine = 80 } }, test.Time.GetUtcNow());
        var placed = DiffThreadLayout.Place(diff.Layout!, diff.File!, 3, [new DiffThreadItem(row)], null);

        await Assert.That(placed.Rows[13]).IsEqualTo(-1);
        await Assert.That(placed.Order.Single().Place).IsEqualTo(DiffThreadPlace.Earlier);
        await Assert.That(placed.Order.Single().PlaceText).IsEqualTo("Line 80 in iteration 2");
    }
}
