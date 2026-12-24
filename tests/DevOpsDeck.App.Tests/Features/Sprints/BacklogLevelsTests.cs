using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Backlog view on the levels above the requirement level: the fixtures' own top level Ideas, Epics and Features, and the
/// other team's Initiatives and Themes. What is listed, read, remembered, created and rearranged there.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogLevelsTests
{
    [Test]
    public async Task The_choice_is_the_teams_own_levels_and_a_level_is_one_list_with_what_has_no_place_last()
    {
        await using var page = await Level.OpenAsync("Ideas");

        await Assert.That(page.Levels.Options.Select(o => o.Name)).IsEquivalentTo(["Ideas", "Epics", "Features", "Stories"], CollectionOrdering.Matching);
        await Assert.That(page.Levels.Selected!.Name).IsEqualTo("Ideas");
        await Assert.That(page.Groups()).IsEquivalentTo(
            ["Ideas | 5 open | 4320 4321 4322 4323 4324", "Not placed yet | 2, newest last | 4325 4326"], CollectionOrdering.Matching);
        await Assert.That(page.Board.CountText).IsNull();
        await Assert.That(page.Board.Groups.Any(g => g.CanPlan)).IsFalse();

        // A parent on a lower level is a parent as any other.
        await Assert.That(page.Row(4321).IterationNote).IsEqualTo("in Billing revamp");
        await Assert.That(page.Row(4320).IterationNote).IsEmpty();
        await Assert.That(page.Row(4320).HasFoldColumn).IsFalse();
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Another_teams_levels_go_by_its_own_names()
    {
        await using var page = await Level.OpenAsync("Themes", otherTeam: true);

        await Assert.That(page.Levels.Options.Select(o => o.Name)).IsEquivalentTo(["Initiatives", "Themes", "Requirements"], CollectionOrdering.Matching);
        await Assert.That(page.Groups()).IsEquivalentTo(["Themes | 1 open | 6003", "Not placed yet | 1, newest last | 6002"], CollectionOrdering.Matching);
        await Assert.That(page.Board.FinishedText).IsEqualTo("Show reached");
        await Assert.That(page.Board.NewStoryText).IsEqualTo("New theme");

        await page.ShowAsync("Initiatives");
        await Assert.That(page.Row(6005).IterationNote).IsEqualTo("in Yearly check of the payment journal");
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_level_reads_its_items_their_parents_and_no_children_and_only_while_it_is_shown()
    {
        await using var page = await Level.OpenAsync(null);
        var (before, sent) = (page.Fixtures.Requests.Count, page.Fixtures.Capture.Bodies.Count);
        await page.ShowAsync("Ideas");

        // The team's settings are kept: the items' WIQL and batch, their parents' batch, and two for a type not read today
        // (the pane of the selected item reads its own, without the order field).
        var read = page.Fixtures.Requests.Skip(before).ToList();
        var batches = page.Fixtures.Capture.Bodies.Skip(sent)
            .Where(b => b.Uri.Contains("workitemsbatch", StringComparison.Ordinal) && b.Body.Contains("StackRank", StringComparison.Ordinal))
            .Select(b => b.Body[..b.Body.IndexOf(']', StringComparison.Ordinal)]);
        await Assert.That(read.Count(r => r.Contains("/wiql", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(read.Any(r => r.Contains("_apis/work", StringComparison.Ordinal))).IsFalse();
        await Assert.That(batches).IsEquivalentTo(["{\"ids\":[4320,4321,4322,4323,4324,4325,4326", "{\"ids\":[4090"], CollectionOrdering.Matching);
        await Assert.That(read.Count(r => r.Contains("workitemtypes/Idea", StringComparison.Ordinal))).IsEqualTo(2);

        await Assert.That(page.Levels.Requirement.Lists).IsNull();
        await page.ShowAsync("Stories");
        await Assert.That(page.Levels.IsRequirement).IsTrue();
        await Assert.That(page.Board.Groups[0].Title).IsEqualTo("Backlog");
    }

    [Test]
    public async Task The_tick_names_the_levels_own_finished_states_and_reads_them_only_while_it_is_on()
    {
        await using var page = await Level.OpenAsync("Ideas");
        await Assert.That(page.Board.FinishedText).IsEqualTo("Show approved and rejected");
        await Assert.That(page.Finished()).IsEmpty();

        await Assert.That(page.Page.StartAction("show-finished")).IsTrue();
        await page.Page.WhenLoadedAsync();
        await Assert.That(page.Groups()[^1]).IsEqualTo("Approved and rejected | 2 | 4328 4327");
        await Assert.That(page.Finished().Count).IsEqualTo(1);

        page.Select(4328);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Page.Panes.Notice).IsEqualTo("Idea 4328 is finished (Rejected), so its place cannot be changed.");

        await Assert.That(page.Page.StartAction("show-finished")).IsTrue();
        await Assert.That(page.Board.Groups.Count).IsEqualTo(2);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await Assert.That(page.Finished().Count).IsEqualTo(1);
    }

    [Test]
    public async Task The_level_is_remembered_for_the_team_by_its_id_and_the_requirement_level_needs_no_entry()
    {
        await using var page = await Level.OpenAsync("Epics");
        var settings = page.Services.Services.Settings;
        await Assert.That(settings.Current.SprintsOptions.Levels!.Single().Level).IsEqualTo("Microsoft.EpicCategory");

        using (var again = await BacklogViewTests.OpenBacklogAsync(page.Services))
        {
            await Assert.That(again.Levels.Selected!.Name).IsEqualTo("Epics");
            await Assert.That(again.Backlog.Groups[0].Title).IsEqualTo("Epics");
        }

        await page.ShowAsync("Stories");
        await Assert.That(settings.Current.SprintsOptions.Levels).IsNull();
    }

    [Test]
    public async Task A_remembered_level_the_team_no_longer_has_gives_way_to_the_requirement_level()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var team = ChosenBacklogLevel.KeyOf(fixtures.Connection.CacheKey, fixtures.Connection.ProjectId, fixtures.Connection.TeamId);
        test.Services.Settings.Update(s => s with { Sprints = s.SprintsOptions.WithLevel(team, "Custom.GoneCategory").WithLevel("another team", "Kept") });

        using var page = await BacklogViewTests.OpenBacklogAsync(test);

        await Assert.That(page.Levels.IsRequirement).IsTrue();
        await Assert.That(page.Backlog.Groups[0].Title).IsEqualTo("Backlog");
        await Assert.That(page.Backlog.Groups[0].Rows.Count).IsGreaterThan(0);
        await Assert.That(test.Services.Settings.Current.SprintsOptions.Levels!.Select(l => l.Level)).IsEquivalentTo(["Kept"]);
    }

    [Test]
    public async Task The_palette_offers_every_other_level_and_the_tick()
    {
        await using var page = await Level.OpenAsync("Ideas");
        var context = new FeatureContext(page.Services.Services, new RecordingNavigator { CurrentPage = page.Page });
        var titles = SprintsFeature.Commands(context).Select(c => c.Title).ToList();

        await Assert.That(titles.Where(t => t.StartsWith("Backlog: show ", StringComparison.Ordinal))).IsEquivalentTo(
            ["Backlog: show Epics", "Backlog: show Features", "Backlog: show Stories", "Backlog: show approved and rejected"], CollectionOrdering.Matching);
        await Assert.That(titles).Contains("Backlog: new idea");
        SprintsFeature.Commands(context).Single(c => c.Title == "Backlog: show Epics").Run();
        await page.Page.WhenLoadedAsync();
        await Assert.That(page.Levels.Selected!.Name).IsEqualTo("Epics");
        await Assert.That(page.Page.StartAction("level:Nothing")).IsFalse();
    }

    [Test]
    public async Task The_choosers_colours_are_the_types_own_and_read_once()
    {
        await using var page = await Level.OpenAsync("Ideas");
        await Assert.That(page.Levels.Options[1].Colour).IsNull();

        await Assert.That(page.Page.StartAction("levels")).IsTrue();
        await page.Levels.ReadingColours;
        await Assert.That(page.Levels.Options.Select(o => o.Colour is not null)).IsEquivalentTo([true, true, false, true], CollectionOrdering.Matching);
        await Assert.That(page.Fixtures.Requests.Count(r => r.EndsWith("workitemtypes/Epic?api-version=7.1", StringComparison.Ordinal))).IsEqualTo(1);
        page.Levels.IsOpen = false;
        page.Levels.IsOpen = true;
        await page.Levels.ReadingColours;
        await Assert.That(page.Fixtures.Requests.Count(r => r.EndsWith("workitemtypes/Epic?api-version=7.1", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task A_move_sends_the_items_own_parent_also_one_on_a_lower_level()
    {
        await using var page = await Level.OpenAsync("Ideas", 4321);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        await Assert.That(page.Sent.Single().Uri).EndsWith("/Sample%20Project%20Team/_apis/work/workitemsorder?api-version=7.1");
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4321, 4090, 0, 4320));
        await Assert.That(page.Placed()).IsEquivalentTo([4321, 4320, 4322, 4323, 4324], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_refused_move_puts_the_item_back_and_says_so()
    {
        await using var page = await Level.OpenAsync("Ideas", 4321);
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.BadRequest : null;
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();

        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4321, 4322, 4323, 4324], CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).StartsWith("Idea 4321 was not moved. ");
    }

    [Test]
    [Arguments(BacklogOrder.Up, 4324, 0, new[] { 4320, 4321, 4322, 4323, 4324, 4326 }, "It goes last of those that have a place, after Idea 4324 (Let resellers see their own customers).", "Placed Idea 4326, now 6 of 6.")]
    [Arguments(BacklogOrder.Bottom, 4324, 0, new[] { 4320, 4321, 4322, 4323, 4324, 4326 }, "It goes last of those that have a place, after Idea 4324 (Let resellers see their own customers).", "Placed Idea 4326, now 6 of 6.")]
    [Arguments(BacklogOrder.Top, 0, 4320, new[] { 4326, 4320, 4321, 4322, 4323, 4324 }, "It goes first, before Idea 4320 (Let customers pay in instalments without calling us).", "Placed Idea 4326, now 1 of 6.")]
    public async Task An_item_without_a_place_gets_one_once_confirmed_and_without_undo(int step, int previous, int next, int[] order, string where, string notice)
    {
        await using var page = await Level.OpenAsync("Ideas", 4326);
        page.GivePlace(4326);
        page.Page.MoveRow(step);

        // Asked at once, with the row where it would go; nothing is sent, and there is nothing a close would have to send.
        await Assert.That(page.Placed()).IsEquivalentTo(order, CollectionOrdering.Matching);
        await Assert.That(page.Board.Detail.Selected!.Id).IsEqualTo(4326);
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Page.HasUnsent).IsFalse();
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith(where).And.Contains("cannot take the place away again");
        await Assert.That(page.Actions.PendingDetails).Contains(Body(4326, 0, previous, next));

        await page.ConfirmAsync();

        // Only items that have a place are named as neighbours: Azure DevOps knows no place beside the others.
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4326, 0, previous, next));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo(notice);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsTrue();
        await Assert.That(page.Actions.PendingUndo).IsNull();
    }

    [Test]
    public async Task An_item_without_a_place_does_not_go_down_and_goes_back_when_the_question_is_cancelled()
    {
        await using var page = await Level.OpenAsync("Ideas", 4325);
        page.Page.MoveRow(BacklogOrder.Down);
        await Assert.That(page.Page.Panes.Notice).IsEqualTo(OrderReasons.UnplacedReason);
        await Assert.That(page.Actions.Pending).IsNull();

        page.Page.MoveRow(BacklogOrder.Top);
        page.Actions.CancelCommand.Execute(null);
        await page.Board.WhenMovesSettledAsync();
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Groups()[1]).IsEqualTo("Not placed yet | 2, newest last | 4325 4326");
        await Assert.That(page.Board.Detail.Selected!.Id).IsEqualTo(4325);
        await Assert.That(page.Actions.LastResult).IsNull();
    }

    [Test]
    public async Task An_item_without_a_place_dropped_between_two_that_have_one_asks_too()
    {
        await using var page = await Level.OpenAsync("Ideas", 4325);
        await Assert.That(page.Board.DropAt(4322, 4325, lowerHalf: true)).IsNull();
        var drop = page.Board.DropAt(4325, 4321, lowerHalf: true)!;
        await Assert.That(page.Board.DropStory(drop)).IsNull();
        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith(
            "It goes between Idea 4321 (Show the delivery days on the invoice) and Idea 4322 (One page with everything a customer owes).");
        page.Actions.CancelCommand.Execute(null);
        await page.Board.WhenMovesSettledAsync();
        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4321, 4322, 4323, 4324], CollectionOrdering.Matching);

        await Assert.That(page.Board.DropStory(drop)).IsNull();
        await page.ConfirmAsync();
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4325, 0, 4321, 4322));
    }

    [Test]
    public async Task A_placement_that_waits_for_another_send_is_not_asked_once_its_level_is_left()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        var release = new TaskCompletionSource();
        page.Fixtures.Capture.Hold = uri => uri.Contains("workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        page.Page.MoveRow(BacklogOrder.Up);
        page.Services.Time.Advance(BacklogBoard.ReorderPause);
        await Wait.UntilAsync(() => page.Actions.IsBusy, "the first move is being sent");
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Top);
        var ideas = page.Board;
        await Assert.That(page.Page.StartAction("level:Epics")).IsTrue();
        release.SetResult();
        await ideas.WhenMovesSettledAsync();
        await page.Page.WhenLoadedAsync();

        await Assert.That(page.Actions.Pending).IsNull();
        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Idea 4326 was not given a place: its list was left before the question.");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task A_second_move_of_an_item_whose_placement_waits_stays_one_question(bool drop, bool confirm)
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        var release = await page.HoldFirstMoveAsync();
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Up);
        if (drop)
        {
            await Assert.That(page.Board.DropStory(page.Board.DropAt(4326, 4323, lowerHalf: true)!)).IsNull();
        }
        else
        {
            page.Page.MoveRow(BacklogOrder.Up);
        }

        release.SetResult();
        await Wait.UntilAsync(() => page.Actions.Pending is not null, "the placement is asked about");
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith("It goes between Idea 4323 (").And.Contains(" and Idea 4324 (");

        // What the dialog says is what is sent: nothing moves the item behind it.
        await Assert.That(page.Board.MoveStory(BacklogOrder.Top)).IsEqualTo(OrderReasons.AskedReason);
        if (confirm)
        {
            await page.ConfirmAsync();
            await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Placed Idea 4326, now 5 of 6.");
            await Assert.That(page.Sent.Count).IsEqualTo(2);
            await Assert.That(page.Sent[1].Body).IsEqualTo(Body(4326, 0, 4323, 4324));
            await Assert.That(page.Actions.PendingUndo).IsNull();
            return;
        }

        page.Actions.CancelCommand.Execute(null);
        await page.PauseAsync();
        await page.Services.Sync.WhenSettledAsync();
        await Assert.That(page.Actions.Pending).IsNull();
        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await Assert.That(page.Groups()[1]).IsEqualTo("Not placed yet | 2, newest last | 4325 4326");
    }

    [Test]
    public async Task A_second_move_that_comes_to_nothing_leaves_the_first_one_waiting()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        var release = await page.HoldFirstMoveAsync();
        page.Select(4321);
        page.Page.MoveRow(BacklogOrder.Down);
        page.Services.Time.Advance(BacklogBoard.ReorderPause);
        page.Page.MoveRow(BacklogOrder.Down);
        page.Page.MoveRow(BacklogOrder.Up);

        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4322, 4323, 4321, 4324], CollectionOrdering.Matching);
        release.SetResult();
        await page.PauseAsync();
        await Assert.That(page.Sent.Count).IsEqualTo(2);
        await Assert.That(page.Sent[1].Body).IsEqualTo(Body(4321, page.ParentOf(4321), 4323, 4324));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Moved Idea 4321 down 1 place, now 4 of 5.");
    }

    [Test]
    public async Task A_second_move_that_comes_to_nothing_leaves_the_first_one_being_sent()
    {
        await using var page = await Level.OpenAsync("Ideas", 4323);
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        var release = await page.HoldFirstMoveAsync();
        page.Page.MoveRow(BacklogOrder.Up);
        page.Page.MoveRow(BacklogOrder.Down);

        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4321, 4323, 4322, 4324], CollectionOrdering.Matching);
        await Assert.That(page.Page.HasUnsent).IsTrue();
        var closing = page.Page.SendNowAsync();
        release.SetResult();
        await Assert.That(await closing).IsFalse();
        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4321, 4322, 4323, 4324], CollectionOrdering.Matching);
    }

    [Test]
    // The same item, and another.
    [Arguments(4322)]
    [Arguments(4324)]
    public async Task Undo_is_not_sent_while_a_move_waits_which_goes_as_it_was_made(int waiting)
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;
        page.Select(waiting);
        page.Page.MoveRow(BacklogOrder.Up);
        var shown = page.Placed();

        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;

        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo($"Undo is not sent: the move of Idea {waiting} is not done yet.");
        await Assert.That(page.Placed()).IsEquivalentTo(shown, CollectionOrdering.Matching);
        await page.PauseAsync();
        await Assert.That(page.Sent.Count).IsEqualTo(2);
        await Assert.That(page.Sent[1].Body).StartsWith($$"""{"ids":[{{waiting}}]""");
        await Assert.That(page.Placed()).IsEquivalentTo(shown, CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Message).StartsWith($"Moved Idea {waiting} up 1 place");
    }

    [Test]
    public async Task Undo_is_not_sent_over_a_move_made_between_its_press_and_its_send()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        page.Select(4324);
        var pressed = false;
        page.Actions.PropertyChanged += (_, e) =>
        {
            // The pipeline has taken the Undo and not yet sent it.
            if (e.PropertyName == nameof(ActionPipeline.IsSending) && page.Actions.IsSending && !pressed)
            {
                pressed = true;
                page.Page.MoveRow(BacklogOrder.Up);
            }
        };

        page.Actions.RunUndo(page.Actions.PendingUndo!);
        await page.Actions.LastRun;

        await Assert.That(pressed).IsTrue();
        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Undo is not sent: the move of Idea 4324 is not done yet.");
        await page.PauseAsync();
        await Assert.That(page.Sent.Count).IsEqualTo(2);
        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4322, 4321, 4324, 4323], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_move_made_while_an_undo_is_sent_is_built_on_it(bool accepted)
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Top);
        await page.PauseAsync();
        var release = new TaskCompletionSource();
        var patches = 0;
        page.Fixtures.Capture.Hold = uri => uri.Contains("workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" && Interlocked.Increment(ref patches) == 1 && !accepted ? HttpStatusCode.Forbidden : null;
        page.Actions.RunUndo(page.Actions.PendingUndo!);
        var undo = page.Actions.LastRun;
        page.Select(4320);
        page.Page.MoveRow(BacklogOrder.Down);
        await Assert.That(page.Placed()).IsEquivalentTo([4321, 4320, 4322, 4323, 4324], CollectionOrdering.Matching);

        release.SetResult();
        await undo;
        await page.PauseAsync();

        await Assert.That(page.Sent.Count).IsEqualTo(3);
        await Assert.That(page.Sent[2].Body).IsEqualTo(Body(4320, page.ParentOf(4320), 4321, accepted ? 4322 : 4323));
        int[] order = accepted ? [4321, 4320, 4322, 4323, 4324] : [4322, 4321, 4320, 4323, 4324];
        await Assert.That(page.Placed()).IsEquivalentTo(order, CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_press_on_another_item_after_one_that_is_refused_at_once_goes_by_the_order_without_it()
    {
        await using var page = await Level.OpenAsync("Ideas", 4323);
        page.Page.MoveRow(BacklogOrder.Up);

        // A colleague puts 4323 first while its move waits out its pause; the press on 4321 sends it, and it is refused.
        page.Reorder(4323, 4320, 4321, 4322, 4324, 4325, 4326);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        page.Select(4321);
        page.Page.MoveRow(BacklogOrder.Down);
        await Assert.That(page.Placed()).IsEquivalentTo([4323, 4320, 4322, 4321, 4324], CollectionOrdering.Matching);
        await page.PauseAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4321, page.ParentOf(4321), 4322, 4324));
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo(
            "The move of Idea 4323 was not sent: Idea 4323 has been moved since, or an item beside it has.\nMoved Idea 4321 down 1 place, now 4 of 5.");
    }

    // While 4321 is being moved up (the order is then 4321 4320 4322 4323 4324): 4326 to the bottom, 4324 up over 4323.
    private static async Task<(Level Page, TaskCompletionSource Release)> PlacedThenMovedAsync()
    {
        var page = await Level.OpenAsync("Ideas", 4321);
        var release = await page.HoldFirstMoveAsync();
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Bottom);
        page.Select(4324);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Placed()).IsEquivalentTo([4321, 4320, 4322, 4324, 4323, 4326], CollectionOrdering.Matching);
        return (page, release);
    }

    [Test]
    public async Task A_press_on_a_waiting_placement_after_another_move_sends_both()
    {
        var (page, release) = await PlacedThenMovedAsync();
        await using var disposing = page;
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Placed()).IsEquivalentTo([4321, 4320, 4322, 4324, 4326, 4323], CollectionOrdering.Matching);

        release.SetResult();
        await Wait.UntilAsync(() => page.Actions.Pending is not null, "the placement is asked about");
        await Assert.That(page.Sent.Select(s => s.Body)).IsEquivalentTo([Body(4321, 4090, 0, 4320), Body(4324, 0, 4322, 4323)], CollectionOrdering.Matching);
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith("It goes between Idea 4324 (").And.Contains(" and Idea 4323 (");
        await page.ConfirmAsync();
        await Assert.That(page.Sent.Count).IsEqualTo(3);
        await Assert.That(page.Sent[2].Body).IsEqualTo(Body(4326, 0, 4324, 4323));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_move_made_after_a_placement_that_is_cancelled_goes_without_it_unless_a_colleague_moved_its_item(bool moved)
    {
        var (page, release) = await PlacedThenMovedAsync();
        await using var disposing = page;
        release.SetResult();
        await Wait.UntilAsync(() => page.Actions.Pending is not null, "the placement is asked about");
        page.Reorder(moved ? [4321, 4324, 4320, 4322, 4323, 4325, 4326] : [4321, 4320, 4322, 4323, 4324, 4325, 4326]);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        page.Actions.CancelCommand.Execute(null);
        await page.PauseAsync();

        if (moved)
        {
            await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("The move of Idea 4324 was not sent: Idea 4324 has been moved since, or an item beside it has.");
            await Assert.That(page.Sent.Count).IsEqualTo(1);
            await Assert.That(page.Placed()).IsEquivalentTo([4321, 4324, 4320, 4322, 4323], CollectionOrdering.Matching);
            return;
        }

        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Moved Idea 4324 up 1 place, now 4 of 5.");
        await Assert.That(page.Sent.Count).IsEqualTo(2);
        await Assert.That(page.Sent[1].Body).IsEqualTo(Body(4324, 0, 4322, 4323));
        await Assert.That(page.Groups()[1]).IsEqualTo("Not placed yet | 2, newest last | 4325 4326");
    }

    [Test]
    public async Task A_second_placement_is_asked_about_when_the_first_is_cancelled()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        var release = await page.HoldFirstMoveAsync();
        page.Select(4325);
        page.Page.MoveRow(BacklogOrder.Bottom);
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Bottom);
        release.SetResult();
        await Wait.UntilAsync(() => page.Actions.Pending is not null, "the first is asked about");
        await Assert.That(page.Actions.Pending!.Title).Contains("4325");
        page.Actions.CancelCommand.Execute(null);
        await Wait.UntilAsync(() => page.Actions.Pending?.Title.Contains("4326", StringComparison.Ordinal) == true, "the second is asked about");
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith("It goes last of those that have a place, after Idea 4324 (");
        await page.ConfirmAsync();

        await Assert.That(page.Sent.Count).IsEqualTo(2);
        await Assert.That(page.Sent[1].Body).IsEqualTo(Body(4326, 0, 4324, 0));
        await Assert.That(page.Groups()[1]).Contains("4325");
    }

    [Test]
    public async Task A_later_move_of_an_item_goes_with_its_placement_when_that_fails()
    {
        await using var page = await Level.OpenAsync("Ideas", 4326);
        var release = new TaskCompletionSource();
        page.Fixtures.Capture.Hold = uri => uri.Contains("workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        page.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        page.Page.MoveRow(BacklogOrder.Up);
        page.Actions.ConfirmCommand.Execute(null);
        page.Page.MoveRow(BacklogOrder.Top);
        release.SetResult();
        await page.PauseAsync();
        await page.PauseAsync();

        await Assert.That(page.Fixtures.Capture.Bodies.Count(b => b.Uri.Contains("workitemsorder", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(page.Page.HasUnsent).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).StartsWith("Idea 4326 was not moved. ");
        await Assert.That(page.Groups()[1]).IsEqualTo("Not placed yet | 2, newest last | 4325 4326");
    }

    [Test]
    public async Task A_placement_of_an_item_someone_else_placed_meanwhile_is_not_sent()
    {
        await using var page = await Level.OpenAsync("Ideas", 4326);
        page.Page.MoveRow(BacklogOrder.Top);
        page.GivePlace(4326);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await page.ConfirmAsync();

        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("The move of Idea 4326 was not sent: Idea 4326 has been given a place since.");
        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4321, 4322, 4323, 4324, 4326], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Undo_is_not_sent_over_a_colleagues_later_move_of_the_same_item(bool shown)
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;

        // Only 4322 is moved, last: the two it stood between follow each other as before.
        page.Reorder(4320, 4321, 4323, 4324, 4322, 4325, 4326);
        if (shown)
        {
            await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        }
        else
        {
            await page.ShowAsync("Epics");
        }

        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Undo is not sent: Idea 4322 has been moved since, or an item beside it has.");
    }

    [Test]
    public async Task Undo_is_sent_when_the_read_shows_our_own_move()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Reorder(4320, 4322, 4321, 4323, 4324, 4325, 4326);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await Assert.That(page.Placed()).IsEquivalentTo([4320, 4322, 4321, 4323, 4324], CollectionOrdering.Matching);

        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;
        await Assert.That(page.Sent[^1].Body).IsEqualTo(Body(4322, 0, 4321, 4323));
        await Assert.That(page.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_move_that_waited_is_not_sent_over_a_colleagues_move_of_the_same_item(bool shown)
    {
        await using var page = await Level.OpenAsync("Ideas", 4323);
        page.Page.MoveRow(BacklogOrder.Up);
        page.Reorder(4320, 4321, 4322, 4324, 4323, 4325, 4326);
        if (shown)
        {
            await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
            await page.PauseAsync();
        }
        else
        {
            // It waits for a dialog until the list is older than a poll, with the polls held: the list is read before it goes.
            var ideas = page.Board;
            var release = new TaskCompletionSource();
            page.Fixtures.Capture.Hold = uri => uri.Contains("top=401", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
            _ = page.Actions.RunAsync(new ActionRequest("Another action?", "It has a dialog.", "Nothing is sent.", "Do it", _ => Task.CompletedTask));
            page.Services.Time.Advance(BacklogBoard.ReorderPause);
            page.Services.Time.Advance(BacklogLists.VisibleInterval + TimeSpan.FromSeconds(1));
            await Assert.That(page.Page.StartAction("level:Epics")).IsTrue();
            page.Actions.CancelCommand.Execute(null);
            release.SetResult();
            await ideas.WhenMovesSettledAsync();
        }

        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("The move of Idea 4323 was not sent: Idea 4323 has been moved since, or an item beside it has.");
    }

    [Test]
    public async Task Moves_in_a_row_of_one_item_and_its_neighbour_are_all_sent()
    {
        await using var page = await Level.OpenAsync("Ideas", 4323);
        var release = await page.HoldFirstMoveAsync();
        page.Page.MoveRow(BacklogOrder.Up);
        page.Select(4322);
        page.Page.MoveRow(BacklogOrder.Top);
        release.SetResult();
        await page.PauseAsync();

        // 4323 up over 4322, up over 4321, then 4322 to the top: each starts from where the ones before it left things.
        await Assert.That(page.Sent.Select(s => s.Body)).IsEquivalentTo(
            [Body(4323, 0, 4321, 4322), Body(4323, 0, 4320, 4321), Body(4322, 0, 0, 4320)], CollectionOrdering.Matching);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task A_placement_whose_neighbours_moved_while_it_was_asked_is_not_sent()
    {
        await using var page = await Level.OpenAsync("Ideas", 4325);
        page.Board.DropStory(page.Board.DropAt(4325, 4321, lowerHalf: true)!);
        page.SwapInList(4322, 4323);
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await page.ConfirmAsync();

        await Assert.That(page.Sent).IsEmpty();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("The move of Idea 4325 was not sent: the list has changed since.");
        await Assert.That(page.Groups()[1]).IsEqualTo("Not placed yet | 2, newest last | 4325 4326");
    }

    [Test]
    public async Task A_first_place_on_a_level_where_nothing_has_one_that_azure_devops_does_not_give_is_said()
    {
        await using var page = await Level.OpenAsync("Ideas");
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            ? System.Text.RegularExpressions.Regex.Replace(text, "\"Microsoft.VSTS.Common.StackRank\": *[0-9.]+", "\"Sample.None\": 0") : text;
        await BacklogViewTests.RefreshAsync(page.Board.Lists!.Source);
        await Assert.That(page.Groups()[^1]).StartsWith("Not placed yet | 7, newest last");
        page.Select(4326);
        page.Page.MoveRow(BacklogOrder.Top);
        await Assert.That(page.Actions.Pending!.Consequence).StartsWith("It gets the first place: no other item here has one yet.");
        await page.ConfirmAsync();

        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4326, 0, 0, 0));
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo(ReorderBacklogStory.StillUnplaced("Idea 4326"));
        await Assert.That(page.Groups()[^1]).StartsWith("Not placed yet | 7, newest last");
    }

    [Test]
    public async Task Undo_after_leaving_the_level_reads_it_first_and_is_not_sent_over_a_later_order()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;
        await page.ShowAsync("Epics");

        // A colleague put 4323 between the two 4322 stood between.
        page.SwapInList(4321, 4323);
        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Undo is not sent: the items it was between are gone or have moved.");
    }

    [Test]
    public async Task Undo_after_leaving_the_level_is_sent_when_the_order_is_as_it_was_and_not_when_it_cannot_be_read()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        var undo = page.Actions.PendingUndo!;
        await page.ShowAsync("Epics");

        page.Fixtures.Capture.Status = (_, uri) => uri.Contains("/wiql", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : null;
        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;
        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).StartsWith("Undo is not sent: the list could not be read. ");

        page.Fixtures.Capture.Status = null;
        var before = page.Fixtures.Requests.Count;
        page.Actions.RunUndo(undo);
        await page.Actions.LastRun;
        await Assert.That(page.Sent[^1].Body).IsEqualTo(Body(4322, 0, 4321, 4323));
        await Assert.That(page.Fixtures.Requests.Skip(before).Count(r => r.Contains("top=401", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Succeeded).IsTrue();
    }

    [Test]
    public async Task Undo_on_a_shown_list_read_longer_ago_than_a_poll_reads_it_first()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await page.PauseAsync();
        await page.Services.Sync.WhenSettledAsync();
        var undo = page.Actions.PendingUndo!;
        page.SwapInList(4321, 4323);

        // The polls since then do not come through.
        var release = new TaskCompletionSource();
        page.Fixtures.Capture.Hold = uri => uri.Contains("top=401", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        page.Services.Time.Advance(BacklogLists.VisibleInterval + TimeSpan.FromSeconds(1));
        page.Actions.RunUndo(undo);
        release.SetResult();
        await page.Actions.LastRun;

        await Assert.That(page.Sent.Count).IsEqualTo(1);
        await Assert.That(page.Actions.LastResult!.Message).IsEqualTo("Undo is not sent: the items it was between are gone or have moved.");
    }

    [Test]
    public async Task A_level_that_stopped_at_its_cap_turns_moves_off()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("top=401", StringComparison.Ordinal) && text.Contains("4320", StringComparison.Ordinal)
            ? $$"""{"queryType":"flat","workItems":[{{string.Join(',', Enumerable.Range(0, 401).Select(i => $$"""{"id":{{4320 + i}}}"""))}}]}""" : text;
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        page.StartAction("level:Ideas");
        await page.WhenLoadedAsync();
        page.Backlog.Detail.Selection.SelectRow(page.Backlog.VisibleRows().Single(r => r.Id == 4322));

        page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Panes.Notice).IsEqualTo(OrderReasons.CutReason);
        await Assert.That(page.HasUnsent).IsFalse();
    }

    [Test]
    public async Task An_item_finished_between_the_two_reads_is_listed_once_as_finished()
    {
        await using var page = await Level.OpenAsync("Ideas");
        page.Fixtures.Capture.MapBody = (uri, text) => uri.Contains("top=201", StringComparison.Ordinal) && text.Contains("4328", StringComparison.Ordinal)
            ? """{"queryType":"flat","workItems":[{"id":4321},{"id":4328},{"id":4327}]}""" : text;
        page.Page.StartAction("show-finished");
        await page.Page.WhenLoadedAsync();

        await Assert.That(page.Groups()).IsEquivalentTo(
            ["Ideas | 4 open | 4320 4322 4323 4324", "Not placed yet | 2, newest last | 4325 4326", "Approved and rejected | 3 | 4321 4328 4327"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_state_the_configuration_leaves_out_is_not_listed_as_open()
    {
        await using var page = await Level.OpenAsync("Ideas");
        await Assert.That(page.Board.Lists!.Value!.Backlog.States.Any(s => s.State == "Rejected")).IsFalse();
        var open = page.Fixtures.Capture.Bodies.Last(b => b.Uri.Contains("top=401", StringComparison.Ordinal)).Body;
        await Assert.That(open).Contains("NOT IN (\\u0027Approved\\u0027, \\u0027Rejected\\u0027)");
    }

    [Test]
    public async Task A_team_that_hides_its_requirement_level_can_still_choose_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("/backlogconfiguration", StringComparison.Ordinal)
            ? System.Text.RegularExpressions.Regex.Replace(
                text, "\"hiddenBacklogs\": *\\[[^\\]]*\\]", "\"hiddenBacklogs\": [\"Microsoft.RequirementCategory\", \"Microsoft.EpicCategory\", \"Microsoft.FeatureCategory\"]") : text;
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);

        await Assert.That(page.Levels.Options.Select(o => o.Name)).IsEquivalentTo(["Ideas", "Stories"], CollectionOrdering.Matching);
        await Assert.That(page.Levels.HasChoice).IsTrue();
        page.StartAction("level:Ideas");
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("level:Stories")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Levels.IsRequirement).IsTrue();
        await Assert.That(page.Backlog.Groups[0].Title).IsEqualTo("Backlog");
    }

    [Test]
    public async Task A_move_still_waiting_is_sent_when_another_level_is_shown()
    {
        await using var page = await Level.OpenAsync("Ideas", 4322);
        page.Page.MoveRow(BacklogOrder.Up);
        await Assert.That(page.Page.HasUnsent).IsTrue();

        await page.ShowAsync("Epics");
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4322, 0, 4320, 4321));
        await Assert.That(page.Page.HasUnsent).IsFalse();
        await Assert.That(page.Board.Detail.Selected!.Id).IsEqualTo(4310);

        // The level left kept what was selected on it.
        await page.ShowAsync("Ideas");
        await Assert.That(page.Board.Detail.Selected!.Id).IsEqualTo(4322);
    }

    [Test]
    public async Task An_item_changed_in_a_side_tab_reads_the_shown_level_again()
    {
        await using var page = await Level.OpenAsync("Ideas");
        var asked = 0;
        page.Board.Lists!.Source.RefreshAsked += (_, _) => asked++;
        BacklogLists.RefreshShown(page.Services.Services.Connection.Current!);
        await Assert.That(asked).IsEqualTo(1);
    }

    [Test]
    public async Task A_new_item_of_the_top_level_has_no_parent_no_sprint_and_only_the_fields_its_type_has()
    {
        await using var page = await Level.OpenAsync("Ideas");
        var run = page.Board.CreateStory();
        await page.Board.StoryPrepared;
        var actions = page.Services.Services.Actions;
        var form = (NewStoryForm)actions.PendingForm!;

        await Assert.That(actions.Pending!.Title).IsEqualTo("New idea");
        await Assert.That(form.HasWheres || form.HasParents || form.HasAcceptanceCriteria).IsFalse();
        await Assert.That(form.HasDescription).IsTrue();
        await Assert.That(form.ParentNote).IsNull();
        form.TitleText = "Pay with points";
        actions.ConfirmCommand.Execute(null);
        await form.WhenCheckedAsync();
        await Assert.That(form.Facts.Any(f => f.StartsWith("Parent", StringComparison.Ordinal))).IsFalse();
        actions.ConfirmCommand.Execute(null);
        await run;

        var writes = page.Fixtures.Bodies.Where(b => b.Uri.Contains("/_apis/wit/workitems/$Idea", StringComparison.Ordinal)).ToList();
        await Assert.That(writes.Count).IsEqualTo(2);
        await Assert.That(writes[1].Body).Contains("Pay with points");
        await Assert.That(actions.LastResult!.Message).StartsWith("Created Idea 4302 in Ideas.");

        // Placed before the first that has a place.
        await Assert.That(page.Sent.Single().Body).IsEqualTo(Body(4302, 0, 0, 4320));
        await Assert.That(page.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_new_items_parents_are_the_open_items_of_the_level_above()
    {
        await using var page = await Level.OpenAsync("Epics");
        var run = page.Board.CreateStory();
        await page.Board.StoryPrepared;
        var actions = page.Services.Services.Actions;
        var form = (NewStoryForm)actions.PendingForm!;

        await Assert.That(form.HasParents).IsTrue();
        await Assert.That(form.Parents.All.Select(p => p.ToString()).Take(2)).IsEquivalentTo(
            ["None", "Idea 4320 · Let customers pay in instalments without calling us"], CollectionOrdering.Matching);
        await Assert.That(form.Parents.All.Count).IsEqualTo(8);
        actions.CancelCommand.Execute(null);
        await run;
    }

    [Test]
    public async Task Every_type_of_the_teams_requirement_level_heads_what_is_under_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false, otherTeam: true);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);

        // Neither a compliance check nor a defect is a type the app knows by name.
        var heads = page.Board.VisibleRows().Where(r => r.IsStoryHeader).Select(r => r.Snapshot!.Type).Distinct().ToList();
        await Assert.That(heads).IsEquivalentTo(["Requirement", "Compliance check", "Defect"]);
    }

    [Test]
    public async Task A_settings_file_with_a_broken_entry_still_gives_the_others()
    {
        var options = new SprintsPageSettings(Levels: [null!, new(" ", "x"), new("a", ""), new("b", "Custom.IdeaCategory")]);
        await Assert.That(options.LevelOf("B")).IsEqualTo("Custom.IdeaCategory");
        await Assert.That(options.LevelOf("a")).IsNull();
        await Assert.That(options.WithLevel("b", null).Levels).IsNull();
    }

    private static string Body(int id, int parent, int previous, int next) =>
        $$"""{"ids":[{{id}}],"parentId":{{parent}},"previousId":{{previous}},"nextId":{{next}}}""";

    // The Backlog view on one level, with one item selected.
    private sealed class Level : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Services { get; init; }

        public required SprintsViewModel Page { get; init; }

        public BacklogLevels Levels => Page.Levels;

        public BacklogBoard Board => Page.Backlog;

        public ActionPipeline Actions => Services.Services.Actions;

        public IReadOnlyList<(string Method, string Uri, string Body)> Sent =>
            [.. Fixtures.Bodies.Where(b => b.Uri.Contains("/workitemsorder", StringComparison.Ordinal))];

        public static async Task<Level> OpenAsync(string? level, int? select = null, bool otherTeam = false)
        {
            var fixtures = new DefaultFixtures(withApprovals: false, otherTeam: otherTeam);
            var test = fixtures.Services();
            var opened = new Level { Fixtures = fixtures, Services = test, Page = await BacklogViewTests.OpenBacklogAsync(test) };
            fixtures.Capture.MapBody = opened.Live;
            if (level is not null)
            {
                await opened.ShowAsync(level);
            }

            if (select is { } id)
            {
                opened.Select(id);
            }

            return opened;
        }

        public async Task ShowAsync(string level)
        {
            if (!Page.StartAction("level:" + level))
            {
                throw new InvalidOperationException($"No level {level}.");
            }

            await Page.WhenLoadedAsync();
        }

        public WorkItemRowViewModel Row(int id) => Board.VisibleRows().Single(r => r.Id == id);

        public void Select(int id) => Board.Detail.Selection.SelectRow(Row(id));

        public int ParentOf(int id) => Board.Lists!.Value!.Stories.Single(s => s.Id == id).ParentId ?? 0;

        public List<int> Placed() => [.. Board.Groups[0].Rows.Select(r => r.Id)];

        public List<string> Groups() => [.. Board.Groups.Select(g => $"{g.Title} | {g.Count} | {string.Join(' ', g.Rows.Select(r => r.Id))}")];

        // The reads of finished items.
        public List<string> Finished() =>
            [.. Fixtures.Capture.Bodies.Where(b => b.Uri.Contains("/wiql", StringComparison.Ordinal) && b.Body.Contains("[System.State] IN (", StringComparison.Ordinal)).Select(b => b.Body)];

        // Somebody else gave the item a place: every read from now on has one.
        public void GivePlace(int id) => _ranked.Add(id);

        // The two have changed places in every read of the ideas' order from now on.
        public void SwapInList(int one, int other) => Reorder([.. _ideas.Select(i => i == one ? other : i == other ? one : i)]);

        // What every read of the ideas' order says from now on, until a move is accepted.
        public void Reorder(params int[] order) => _ideas = [.. order];

        private List<int> _ideas = [4320, 4321, 4322, 4323, 4324, 4325, 4326];
        private readonly HashSet<int> _ranked = [];

        // The ideas as Azure DevOps keeps them: a move it accepted is in every read after it, as the fixtures, which never
        // change, would not say. Otherwise a test's result hangs on whether a read comes between two moves.
        private string Live(string uri, string text)
        {
            if (uri.Contains("/workitemsorder", StringComparison.Ordinal))
            {
                var sent = System.Text.Json.Nodes.JsonNode.Parse(Sent[^1].Body)!;
                var id = (int)sent["ids"]![0]!;
                if (_ideas.Contains(id))
                {
                    _ideas = [.. BacklogOrder.Put(_ideas, id, new((int)sent["previousId"]!, (int)sent["nextId"]!))];
                    _ranked.Add(id);
                }
            }
            else if (uri.Contains("top=401", StringComparison.Ordinal) && text.Contains("4320", StringComparison.Ordinal))
            {
                return $$"""{"queryType":"flat","workItems":[{{string.Join(',', _ideas.Select(i => $$"""{"id":{{i}}}"""))}}]}""";
            }
            else if (uri.Contains("workitemsbatch", StringComparison.Ordinal))
            {
                foreach (var id in _ranked.Where(i => i is 4325 or 4326))
                {
                    text = text.Replace($"\"System.Id\": {id},", $"\"System.Id\": {id}, \"Microsoft.VSTS.Common.StackRank\": 9999.0,", StringComparison.Ordinal);
                }
            }

            return text;
        }

        // The selected item goes up one place, and its request is held.
        public async Task<TaskCompletionSource> HoldFirstMoveAsync()
        {
            var release = new TaskCompletionSource();
            Fixtures.Capture.Hold = uri => uri.Contains("workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
            Page.MoveRow(BacklogOrder.Up);
            Services.Time.Advance(BacklogBoard.ReorderPause);
            await Wait.UntilAsync(() => Actions.IsBusy, "the first move is being sent");
            return release;
        }

        public async Task ConfirmAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Actions.LastRun;
            await Board.WhenMovesSettledAsync();
            await Services.Sync.WhenSettledAsync();
        }

        public async Task PauseAsync()
        {
            Services.Time.Advance(BacklogBoard.ReorderPause);
            await Board.WhenMovesSettledAsync();
        }

        public async ValueTask DisposeAsync()
        {
            // A test that failed within a pause would wait for it for ever.
            Services.Time.Advance(BacklogBoard.ReorderPause);
            Services.Services.Actions.CancelCommand.Execute(null);
            await Board.WhenMovesSettledAsync();
            Page.Dispose();
            Services.Dispose();
            Fixtures.Dispose();
        }
    }
}
