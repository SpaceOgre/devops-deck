using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// Rearranging the backlog over the default fixtures: every place, the pause, the exact requests, drop places, Undo, each
/// reason for being off, failures, a refresh in flight and a move still waiting when the page is left. The backlog's
/// stories are 4160, 4166, 4165, 4169, 4168.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogReorderTests
{
    private const string BacklogUri = "https://dev.azure.com/fabrikam-sample/Sample%20Project/Sample%20Project%20Team/_apis/work/workitemsorder?api-version=7.1";

    private static readonly int[] _asRead = [4160, 4166, 4165, 4169, 4168];

    [Test]
    [Arguments(BacklogOrder.Up, new[] { 4160, 4165, 4166, 4169, 4168 }, 4160, 4166, "move-up", "Moved User Story 4165 up 1 place, now 2 of 5.")]
    [Arguments(BacklogOrder.Down, new[] { 4160, 4166, 4169, 4165, 4168 }, 4169, 4168, "move-down", "Moved User Story 4165 down 1 place, now 4 of 5.")]
    [Arguments(BacklogOrder.Top, new[] { 4165, 4160, 4166, 4169, 4168 }, 0, 4160, "move-top", "Moved User Story 4165 up 2 places, now 1 of 5.")]
    [Arguments(BacklogOrder.Bottom, new[] { 4160, 4166, 4169, 4168, 4165 }, 4168, 0, "move-bottom", "Moved User Story 4165 down 2 places, now 5 of 5.")]
    public async Task A_key_moves_the_row_at_once_and_sends_one_request_after_the_pause(
        int places, int[] expected, int previous, int next, string action, string notice)
    {
        await using var page = await Backlog.OpenAsync(4165);

        await Assert.That(page.Page.MoveRow(places)).IsTrue();

        await Assert.That(page.Order()).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(page.Page.Backlog.Detail.Selected!.Id).IsEqualTo(4165);
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Page.HasUnsent).IsTrue();

        await page.PauseAsync();

        var sent = page.Sent.Single();
        await Assert.That(sent.Method).IsEqualTo("PATCH");
        await Assert.That(sent.Uri).IsEqualTo(BacklogUri);
        await Assert.That(sent.Body).IsEqualTo(Body(4165, page.ParentOf(4165), previous, next));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo(notice);
        await Assert.That(page.Page.HasUnsent).IsFalse();
        await Assert.That(page.Services.ReadLog()).Contains(action);
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Ten_presses_are_one_request_with_the_last_place()
    {
        await using var page = await Backlog.OpenAsync(4165);

        for (var i = 0; i < 5; i++)
        {
            page.Page.MoveRow(BacklogOrder.Down);
            page.Services.Time.Advance(BacklogBoard.ReorderPause / 2);
            page.Page.MoveRow(BacklogOrder.Up);
            page.Services.Time.Advance(BacklogBoard.ReorderPause / 2);
        }

        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Sent).IsEmpty();
        await page.PauseAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4165, page.ParentOf(4165), 4160, 4166));
    }

    [Test]
    public async Task Moving_back_to_where_it_was_sends_nothing()
    {
        await using var page = await Backlog.OpenAsync(4165);

        page.Page.MoveRow(BacklogOrder.Down);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Page.HasUnsent).IsFalse();
    }

    [Test]
    public async Task Another_story_moved_within_the_pause_sends_the_first_and_both_go_in_order()
    {
        await using var page = await Backlog.OpenAsync(4165);

        page.Page.MoveRow(BacklogOrder.Up);
        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        await Assert.That(page.Sent.Select(s => s.Body)).IsEquivalentTo(
            [Body(4165, page.ParentOf(4165), 4160, 4166), Body(4168, page.ParentOf(4168), 4166, 4169)],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_first_and_last_story_say_so_and_send_nothing()
    {
        await using var page = await Backlog.OpenAsync(4160);

        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Page.Panes.Notice).StartsWith("User Story 4160 is already first in ");

        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Bottom);
        await Assert.That(page.Page.Panes.Notice).StartsWith("User Story 4168 is already last in ");
        await page.PauseAsync();

        await Assert.That(page.Sent).IsEmpty();
    }

    [Test]
    public async Task An_open_story_moves_with_its_tasks_and_a_task_is_not_moved_on_its_own()
    {
        await using var page = await Backlog.OpenAsync(4160);
        page.Page.StartAction("expand-all");
        var before = page.Rows();
        var block = BlockOf(before, 4160);
        await Assert.That(block.Count).IsGreaterThan(1);

        page.Page.MoveRow(BacklogOrder.Down);

        var after = page.Rows();
        await Assert.That(BlockOf(after, 4160).Select(r => r.Id)).IsEquivalentTo(block.Select(r => r.Id), CollectionOrdering.Matching);
        await Assert.That(after[0].Id).IsEqualTo(4166);
        await Assert.That(after.FindIndex(r => r.Id == 4160)).IsEqualTo(BlockOf(after, 4166).Count);

        var child = after.First(r => r.IsChild);
        page.Page.Backlog.Detail.Selection.SelectRow(child);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Page.Panes.Notice).IsEqualTo(OrderReasons.ChildReason);
    }

    [Test]
    public async Task A_sprints_stories_move_among_themselves_with_the_iteration_request()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var (group, stories) = page.Page.Backlog.Groups.Skip(1)
            .Select(g => (g, g.Rows.Where(r => !r.IsChild).Select(r => r.Id).ToList()))
            .First(g => g.Item2.Count > 1);

        page.Select(stories[1]);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        var sent = page.Sent.Single();
        await Assert.That(sent.Uri).Contains("/Sample%20Project%20Team/_apis/work/iterations/");
        await Assert.That(sent.Uri).EndsWith("/workitemsorder?api-version=7.1");
        var sprint = page.Page.Backlog.Lists!.Value!.Sprints.Single(s => s.Name == group.Name);
        await Assert.That(sent.Uri).Contains(sprint.Id.ToString());
        var path = sprint.Path.Replace(@"\", @"\\", StringComparison.Ordinal);
        await Assert.That(sent.Body).IsEqualTo(
            $$"""{"ids":[{{stories[1]}}],"parentId":{{page.ParentOf(stories[1])}},"previousId":0,"nextId":{{stories[0]}},"iterationPath":"{{path}}"}""");
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_drop_lands_between_stories_of_its_own_group_and_is_sent_at_once()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var board = page.Page.Backlog;

        // Where it already is, on itself, and in another group: no line.
        await Assert.That(board.DropAt(4165, 4166, lowerHalf: true)).IsNull();
        await Assert.That(board.DropAt(4165, 4169, lowerHalf: false)).IsNull();
        await Assert.That(board.DropAt(4165, 4165, lowerHalf: true)).IsNull();
        var elsewhere = board.Groups.Skip(1).SelectMany(g => g.Rows).First().Id;
        await Assert.That(board.DropAt(4165, elsewhere, lowerHalf: false)).IsNull();

        await Assert.That(board.DropAt(4165, 4160, lowerHalf: false)).IsEqualTo(new StoryDrop(4165, 4160, false, 4160));
        await Assert.That(board.DropAt(4165, 4168, lowerHalf: true)).IsEqualTo(new StoryDrop(4165, 4168, true, 4168));

        await Assert.That(board.DropStory(board.DropAt(4165, 4160, lowerHalf: false)!)).IsNull();
        await board.WhenMovesSettledAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4165, page.ParentOf(4165), 0, 4160));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Moved User Story 4165 up 2 places, now 1 of 5.");
        await Assert.That(board.Drop).IsNull();
    }

    [Test]
    public async Task A_drop_over_an_open_storys_tasks_lands_after_the_whole_block()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.StartAction("expand-all");
        var block = BlockOf(page.Rows(), 4160);
        await Assert.That(block.Count).IsGreaterThan(1);

        // Over a child, its upper half too: the line is under the story's last child.
        var drop = page.Page.Backlog.DropAt(4165, block[1].Id, lowerHalf: false);

        // Already there: 4165 is after 4166, not right after 4160.
        await Assert.That(drop).IsEqualTo(new StoryDrop(4165, 4160, true, block[^1].Id));
    }

    [Test]
    public async Task The_drop_line_action_shows_a_line_and_sends_nothing()
    {
        await using var page = await Backlog.OpenAsync(4165);

        await Assert.That(page.Page.StartAction("drop-line:4160")).IsTrue();
        await page.PauseAsync();

        await Assert.That(page.Page.Backlog.Drop).IsEqualTo(new StoryDrop(4165, 4160, false, 4160));
        await Assert.That(page.Sent).IsEmpty();
    }

    [Test]
    public async Task Undo_sends_it_back_between_the_neighbours_it_had_and_can_be_undone()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        await page.PauseAsync();

        await page.UndoAsync();

        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
        await Assert.That(page.Sent[^1].Body).IsEqualTo(Body(4165, page.ParentOf(4165), 4166, 4169));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Moved User Story 4165 back, now 3 of 5.");
        await Assert.That(page.Services.ReadLog()).Contains(ReorderBacklogStory.Restore);
    }

    [Test]
    public async Task Undo_sends_nothing_when_the_neighbours_have_moved()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Top);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;

        // 4166 goes away from the place next to 4169.
        page.Select(4166);
        page.Page.MoveRow(BacklogOrder.Bottom);
        await page.PauseAsync();
        var sent = page.Sent.Count;

        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;

        await Assert.That(page.Sent.Count).IsEqualTo(sent);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).Contains("gone or have moved");
    }

    [Test]
    public async Task A_filter_Mine_and_an_unread_list_each_turn_it_off_with_a_reason()
    {
        await using var page = await Backlog.OpenAsync(4165);

        page.Page.StartAction("filter:text=4165");
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Page.Panes.Notice).IsEqualTo(OrderReasons.FilterReason);
        page.Page.StartAction("filter:text=");

        page.Page.StartAction("scope:mine");
        var mine = page.Page.Backlog.VisibleRows().First(r => !r.IsChild);
        await Assert.That(page.Page.Backlog.ReorderOffReason(mine)).IsEqualTo(OrderReasons.MineReason);
        await Assert.That(page.Page.Backlog.ReorderOffReason(null)).IsEqualTo(OrderReasons.SelectStoryReason);
        page.Page.StartAction("scope:everyone");
        await page.PauseAsync();

        await Assert.That(page.Sent).IsEmpty();
    }

    [Test]
    public async Task A_cached_list_is_not_rearranged()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        (await BacklogViewTests.OpenBacklogAsync(test)).Dispose();

        fixtures.Capture.Status = (_, _) => HttpStatusCode.InternalServerError;
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var row = page.Backlog.Groups[0].Rows.First(r => !r.IsChild);

        await Assert.That(page.Backlog.ReorderOffReason(row)).IsEqualTo(OrderReasons.OrderNotReadReason);
    }

    [Test]
    public async Task A_backlog_with_no_order_field_is_not_rearranged()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("backlogconfiguration", StringComparison.Ordinal)
            ? text.Replace("\"Order\": \"Microsoft.VSTS.Common.StackRank\",", string.Empty, StringComparison.Ordinal)
            : text;
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var row = page.Backlog.Groups[0].Rows.First(r => !r.IsChild);

        await Assert.That(page.Backlog.ReorderOffReason(row)).IsEqualTo(OrderReasons.NoOrderFieldReason);
    }

    [Test]
    public async Task A_list_cut_at_its_cap_is_not_rearranged()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var many = string.Join(',', Enumerable.Range(50_000, LoadBacklog.MaxStories + 1).Select(i => $"{{\"id\":{i}}}").Prepend("{\"id\":4165}"));
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("top=401", StringComparison.Ordinal)
            ? $"{{\"workItems\":[{many}]}}"
            : text;
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var row = page.Backlog.VisibleRows().First(r => !r.IsChild);

        await Assert.That(page.Backlog.ReorderOffReason(row)).IsEqualTo(OrderReasons.CutReason);
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden, "User Story 4165 was not moved. ")]
    [Arguments(HttpStatusCode.InternalServerError, "It is not known whether User Story 4165 was moved. ")]
    [Arguments(HttpStatusCode.RequestTimeout, "It is not known whether User Story 4165 was moved. ")]
    public async Task A_failure_puts_the_row_back_says_why_and_reads_the_list_again(HttpStatusCode status, string start)
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? status : null;
        var source = page.Page.Backlog.Lists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);

        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        await refreshed;

        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).StartsWith(start);
        await Assert.That(page.Page.HasUnsent).IsFalse();
    }

    [Test]
    public async Task A_read_that_started_before_the_move_does_not_put_the_row_back()
    {
        await using var page = await Backlog.OpenAsync(4165);
        // The read in flight is held, and so is the one that follows the move: only the first is let through.
        var earlier = new TaskCompletionSource();
        var later = new TaskCompletionSource();
        var reads = 0;
        page.Fixtures.Capture.Hold = uri => !uri.Contains("top=401", StringComparison.Ordinal) ? Task.CompletedTask
            : Interlocked.Increment(ref reads) == 1 ? earlier.Task : later.Task;
        var lists = page.Page.Backlog.Lists!;
        await lists.Source.ParkedAsync();
        var applied = lists.Marks.Applied;
        lists.Source.RefreshNow();
        // RefreshNow only asks: without the wait the move may be sent before the read starts.
        await Wait.UntilAsync(() => Volatile.Read(ref reads) == 1);

        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        earlier.SetResult();
        await Wait.UntilAsync(() => lists.Marks.Applied != applied);

        await Assert.That(lists.Marks.Applied).IsGreaterThan(applied);
        await Assert.That(page.Order()).IsEquivalentTo([4160, 4165, 4166, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(page.Page.Backlog.Detail.Selected!.Id).IsEqualTo(4165);
        later.SetResult();
    }

    [Test]
    public async Task A_move_waiting_when_the_page_is_left_is_sent_then()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var parent = page.ParentOf(4165);
        page.Page.MoveRow(BacklogOrder.Up);

        page.Page.OnHidden();
        await page.Page.Backlog.WhenMovesSettledAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4165, parent, 4160, 4166));
    }

    [Test]
    public async Task A_move_waiting_at_close_is_sent_before_the_app_exits()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);

        await Assert.That(page.Page.HasUnsent).IsTrue();
        await Assert.That(await page.Page.SendNowAsync()).IsTrue();

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Page.HasUnsent).IsFalse();
    }

    [Test]
    public async Task A_move_waiting_at_close_that_fails_says_so()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        page.Page.MoveRow(BacklogOrder.Up);

        await Assert.That(await page.Page.SendNowAsync()).IsFalse();
    }

    [Test]
    public async Task A_move_made_while_a_dialog_is_open_waits_for_it()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var other = page.Actions.RunAsync(new ActionRequest("Another action?", "It has a dialog.", "Nothing is sent.", "Do it", _ => Task.CompletedTask));

        page.Page.MoveRow(BacklogOrder.Up);
        page.Services.Time.Advance(BacklogBoard.ReorderPause);
        await Assert.That(page.Sent).IsEmpty();

        page.Actions.CancelCommand.Execute(null);
        await other;
        await page.Page.Backlog.WhenMovesSettledAsync();

        await Assert.That(page.Sent.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_undo_being_sent_when_another_storys_pause_ends_is_sent_once()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var release = page.HoldWrites();
        page.Actions.RunUndo(page.Actions.PendingUndo!);
        var undo = page.Actions.LastRun;

        page.Select(4168);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Services.Time.Advance(BacklogBoard.ReorderPause);
        release.SetResult();
        await undo;
        await page.Page.Backlog.WhenMovesSettledAsync();

        // The move, its Undo and the other story's move.
        await Assert.That(page.Sent.Count).IsEqualTo(3);
        await Assert.That(page.Sent.Count(s => s.Body.Contains("\"ids\":[4165]", StringComparison.Ordinal))).IsEqualTo(2);
    }

    [Test]
    public async Task An_undo_being_sent_while_the_window_closes_is_sent_once()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var release = page.HoldWrites();
        page.Actions.RunUndo(page.Actions.PendingUndo!);
        var undo = page.Actions.LastRun;

        var closing = page.Page.SendNowAsync();
        release.SetResult();
        await undo;

        await Assert.That(await closing).IsTrue();
        await Assert.That(page.Sent.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_drop_goes_beside_the_same_story_when_the_list_changed_since_the_line_was_drawn()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var board = page.Page.Backlog;
        var drop = board.DropAt(4165, 4169, lowerHalf: true)!;

        page.Select(4169);
        page.Page.MoveRow(BacklogOrder.Bottom);
        await page.PauseAsync();
        await Assert.That(board.DropStory(drop)).IsNull();
        await board.WhenMovesSettledAsync();

        await Assert.That(page.Order()).IsEquivalentTo([4160, 4166, 4168, 4169, 4165], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_drop_beside_a_story_that_has_gone_moves_nothing_and_says_so()
    {
        await using var page = await Backlog.OpenAsync(4165);

        var why = page.Page.Backlog.DropStory(new StoryDrop(4165, 999_999, false, 999_999));

        await Assert.That(why).IsEqualTo(OrderReasons.DroppedByGoneReason);
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Nothing_is_rearranged_while_the_new_story_form_is_open()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var create = page.Page.Backlog.CreateStory();
        await page.Page.Backlog.StoryPrepared;

        page.Page.MoveRow(BacklogOrder.Up);

        await Assert.That(page.Page.Panes.Notice).IsEqualTo(OrderReasons.FormReason);
        await Assert.That(page.Page.Backlog.DropStory(new StoryDrop(4165, 4160, false, 4160))).IsEqualTo(OrderReasons.FormReason);
        await Assert.That(page.Page.HasUnsent).IsFalse();
        page.Actions.CancelCommand.Execute(null);
        await create;
    }

    [Test]
    public async Task A_pause_that_ran_out_does_not_send_a_move_made_before_it_was_handled()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);

        // The pause runs out on another thread while this one is held, so what follows it is still queued at the next press.
        Task.Run(() => page.Services.Time.Advance(BacklogBoard.ReorderPause)).Wait();
        page.Page.MoveRow(BacklogOrder.Up);
        await Task.Delay(50);

        await Assert.That(page.Sent).IsEmpty();
        await page.PauseAsync();
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4165, page.ParentOf(4165), 0, 4160));
    }

    [Test]
    public async Task A_move_to_a_sprint_takes_the_story_chosen_even_if_another_is_selected_while_the_order_is_sent()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        var release = page.HoldWrites();
        var detail = page.Page.Backlog.Detail;
        var target = detail.NextSprintTarget!;

        detail.StartMove(target);
        page.Select(4168);
        release.SetResult();
        await detail.Moving;
        await page.Actions.LastRun.WaitAsync(TimeSpan.FromSeconds(1)).ContinueWith(_ => { });

        var said = page.Actions.Pending?.Title ?? page.Actions.LastResult!.Message;
        await Assert.That(said).Contains("4165").And.DoesNotContain("4168");
        page.Actions.CancelCommand.Execute(null);
    }

    [Test]
    public async Task A_backlog_settings_read_that_failed_in_any_way_is_read_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        var reads = 0;
        fixtures.Capture.Hold = uri => uri.Contains("backlogconfiguration", StringComparison.Ordinal) && Interlocked.Increment(ref reads) == 1
            ? Task.FromException(new InvalidOperationException("Broken by the test."))
            : Task.CompletedTask;

        await Assert.That(await TeamBacklog.TryEnsureAsync(connection, test.Services.Time, CancellationToken.None)).IsNull();
        await Assert.That(await TeamBacklog.TryEnsureAsync(connection, test.Services.Time, CancellationToken.None)).IsNotNull();
    }

    [Test]
    public async Task The_move_changes_only_the_order_and_the_log_holds_no_title()
    {
        await using var page = await Backlog.OpenAsync(4165);
        var title = page.Page.Backlog.Detail.Selected!.Title;
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;

        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        var log = page.Services.ReadLog();
        await Assert.That(log).Contains(ReorderBacklogStory.Up);
        await Assert.That(log).DoesNotContain(title).And.DoesNotContain("Refused by the test");
        await Assert.That(page.Writes.Select(w => w.Uri)).IsEquivalentTo([BacklogUri], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_sprints_view_does_not_take_the_keys()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.StartAction("view:sprints");

        await Assert.That(page.Page.MoveRow(BacklogOrder.Up)).IsFalse();
    }

    [Test]
    public async Task A_move_sends_the_parent_the_story_has_now_not_the_one_last_polled()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithParent(text, 4165, 4150) : text;

        await page.PauseAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4165, 4150, 4160, 4166));
    }

    [Test]
    public async Task Undo_sends_nothing_when_the_story_has_another_parent_now()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? WithParent(text, 4165, 4150) : text;

        await page.UndoAsync();

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("User Story 4165 was not moved. Its parent changed since it was moved.");
    }

    [Test]
    public async Task A_move_whose_parent_cannot_be_read_is_not_sent_and_the_row_goes_back()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Fixtures.Capture.Status = (_, uri) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;

        await page.PauseAsync();

        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).StartsWith("User Story 4165 was not moved. ");
        await Assert.That(page.Page.HasUnsent).IsFalse();
    }

    [Test]
    [Arguments("Other Project", "User Story 4165 was not moved. This work item is in Other Project.")]
    [Arguments(null, "User Story 4165 was not moved. Azure DevOps did not say which project it is in.")]
    public async Task A_move_of_a_story_that_is_not_known_to_be_in_this_project_is_not_sent(string? project, string said)
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? OtherProjectTests.WithProject(text, 4165, project) : text;

        await page.PauseAsync();

        await Assert.That(page.Writes).IsEmpty();
        await Assert.That(page.Order()).IsEquivalentTo(_asRead, CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Message).StartsWith(said);
    }

    [Test]
    public async Task Undo_of_a_move_sends_nothing_when_the_story_is_in_another_project_by_now()
    {
        await using var page = await Backlog.OpenAsync(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? OtherProjectTests.WithProject(text, 4165, "Other Project") : text;

        await page.UndoAsync();

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).Contains("is in Other Project");
    }

    [Test]
    public async Task A_second_move_is_sent_without_the_first_one_that_was_refused_and_the_refusal_stays_readable()
    {
        await using var page = await Backlog.OpenAsync(4166);
        var release = page.HoldWrites();
        var patches = 0;
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" && Interlocked.Increment(ref patches) == 1 ? HttpStatusCode.Forbidden : null;
        var parent = page.ParentOf(4165);

        // 4166 to the top, then 4165 between it and 4160: without the first move that is before 4160.
        page.Page.MoveRow(BacklogOrder.Up);
        page.Select(4165);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Services.Time.Advance(BacklogBoard.ReorderPause);
        release.SetResult();
        await page.Page.Backlog.WhenMovesSettledAsync();

        await Assert.That(page.Actions.LastResult!.Message).StartsWith("User Story 4166 was not moved. ").And.EndsWith("\nMoved User Story 4165 up 2 places, now 1 of 5.");
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Sent[^1].Body).IsEqualTo(Body(4165, parent, 0, 4160));
        await Assert.That(page.Actions.PendingUndo).IsNotNull();
    }

    private static string WithParent(string text, int id, int parent)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        foreach (var item in node["value"]!.AsArray().Where(i => (int)i!["id"]! == id))
        {
            item!["fields"]!["System.Parent"] = parent;
        }

        return node.ToJsonString();
    }

    private static string Body(int id, int parent, int previous, int next) =>
        $$"""{"ids":[{{id}}],"parentId":{{parent}},"previousId":{{previous}},"nextId":{{next}}}""";

    private static List<WorkItemRowViewModel> BlockOf(List<WorkItemRowViewModel> rows, int story)
    {
        var at = rows.FindIndex(r => r.Id == story);
        return [rows[at], .. rows.Skip(at + 1).TakeWhile(r => r.IsChild)];
    }

    // The page on the Backlog view with one story selected.
    private sealed class Backlog : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Services { get; init; }

        public required SprintsViewModel Page { get; init; }

        public ActionPipeline Actions => Services.Services.Actions;

        public IReadOnlyList<(string Method, string Uri, string Body)> Writes => Fixtures.Bodies;

        public IReadOnlyList<(string Method, string Uri, string Body)> Sent =>
            [.. Fixtures.Bodies.Where(b => b.Uri.Contains("/workitemsorder", StringComparison.Ordinal))];

        public static async Task<Backlog> OpenAsync(int select)
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            var page = await BacklogViewTests.OpenBacklogAsync(test);
            var backlog = new Backlog { Fixtures = fixtures, Services = test, Page = page };
            fixtures.Capture.MapBody = backlog.Live;
            backlog.Select(select);
            return backlog;
        }

        private readonly List<(int Id, StoryNeighbours To)> _accepted = [];

        // A move Azure DevOps accepted is in every read after it, as the fixtures, which never change, would not say.
        // Otherwise a test's result hangs on whether a read comes between two moves.
        private string Live(string uri, string text)
        {
            if (uri.Contains("/workitemsorder", StringComparison.Ordinal))
            {
                var sent = System.Text.Json.Nodes.JsonNode.Parse(Sent[^1].Body)!;
                _accepted.Add(((int)sent["ids"]![0]!, new((int)sent["previousId"]!, (int)sent["nextId"]!)));
            }
            else if (uri.Contains("top=401", StringComparison.Ordinal))
            {
                IReadOnlyList<int> ids = [.. System.Text.Json.Nodes.JsonNode.Parse(text)!["workItems"]!.AsArray().Select(i => (int)i!["id"]!)];
                ids = _accepted.Where(m => ids.Contains(m.Id)).Aggregate(ids, (order, move) => BacklogOrder.Put(order, move.Id, move.To));
                return $$"""{"queryType":"flat","workItems":[{{string.Join(',', ids.Select(i => $$"""{"id":{{i}}}"""))}}]}""";
            }

            return text;
        }

        // The backlog group's rows.
        public List<WorkItemRowViewModel> Rows() => [.. Page.Backlog.Groups[0].Rows];

        public List<int> Order() => [.. Rows().Where(r => !r.IsChild).Select(r => r.Id)];

        public void Select(int id) =>
            Page.Backlog.Detail.Selection.SelectRow(Page.Backlog.VisibleRows().Single(r => r.Id == id));

        public int ParentOf(int id) => Page.Backlog.Lists!.Value!.Stories.Single(s => s.Id == id).ParentId ?? 0;

        // Holds every order request until the returned source is completed.
        public TaskCompletionSource HoldWrites()
        {
            var release = new TaskCompletionSource();
            Fixtures.Capture.Hold = uri => uri.Contains("/workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
            return release;
        }

        public async Task PauseAsync()
        {
            Services.Time.Advance(BacklogBoard.ReorderPause);
            await Page.Backlog.WhenMovesSettledAsync();
        }

        public async Task UndoAsync()
        {
            Actions.RunUndo(Actions.PendingUndo!);
            await Actions.LastRun;
        }

        public async ValueTask DisposeAsync()
        {
            Fixtures.Capture.Hold = null;
            await Page.Backlog.FlushMovesAsync();
            Page.Dispose();
            Services.Dispose();
            Fixtures.Dispose();
        }
    }
}
