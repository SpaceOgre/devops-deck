using Avalonia.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Features.Sprints;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// Move to sprint over the default fixtures: a story without open children moves at once with Undo (the way back tests the
/// revision the answer gave); a refused move is said in the app's words; a story with open children asks first, lists what
/// moves and what stays, and sends exactly one PATCH per item, the story last; a failure part-way says exactly what moved.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class MoveToSprintTests
{
    private static string Uri(int id) => $"https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/{id}?api-version=7.1";

    private static string Patch(int rev, string path) =>
        $$"""[{"op":"test","path":"/rev","value":{{rev}}},{"op":"add","path":"/fields/System.IterationPath","value":"{{path.Replace("\\", "\\\\", StringComparison.Ordinal)}}"}]""";

    private static List<(string Method, string Uri, string Body)> Writes(DefaultFixtures fixtures) =>
        [.. fixtures.Bodies.Where(b => b.Method == "PATCH")];

    [Test]
    public async Task A_story_without_open_children_moves_at_once_and_undo_moves_it_back_from_the_answered_revision()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();

        await Assert.That(page.StartAction("move-to-sprint:backlog")).IsFalse();
        await Assert.That(page.StartAction("move-to-sprint:Sprint 99")).IsFalse();

        // The children are read fresh even though the Backlog view lists them (its copy may be a poll old): 1 WIQL by
        // parent, and no batch when there are none.
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction("move-to-sprint:sprint 25")).IsTrue();
        await page.Backlog.Detail.Moving;
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Moved User Story 4165 from the backlog to Sprint 25.");
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/_apis/wit/wiql", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Capture.Bodies.Count(b => b.Body.Contains("[System.Parent] = 4165", StringComparison.Ordinal))).IsEqualTo(1);

        var writes = Writes(fixtures);
        await Assert.That(writes.Count).IsEqualTo(1);
        await Assert.That(writes[0].Uri).IsEqualTo(Uri(4165));
        await Assert.That(writes[0].Body).IsEqualTo(Patch(2, @"Sample Project\Sprint 25"));

        // Sprint 25 is a coming sprint, closed until opened: the move opens it, so the story stays selected there; the
        // row carries the revision the answer gave (updated.json: 10), so a second move before the refresh tests it.
        var sprint25 = page.Backlog.Groups.Single(g => g.Title.StartsWith("Sprint 25", StringComparison.Ordinal));
        await Assert.That(sprint25.IsExpanded).IsTrue();
        await Assert.That(sprint25.Rows.Any(r => r.Id == 4165)).IsTrue();
        await Assert.That(page.Backlog.Detail.Selected?.Id).IsEqualTo(4165);
        await Assert.That(page.Backlog.Detail.Selected!.Snapshot!.Rev).IsEqualTo(10);

        // Undo: the same move back, testing the revision Azure DevOps answered with (updated.json: 10).
        test.Services.Actions.PendingUndo!.Run();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        writes = Writes(fixtures);
        await Assert.That(writes.Count).IsEqualTo(2);
        await Assert.That(writes[1].Body).IsEqualTo(Patch(10, "Sample Project"));
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Moved User Story 4165 from Sprint 25 to the backlog.");
    }

    [Test]
    public async Task A_story_with_only_closed_children_moves_at_once_and_says_they_stay()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var story = new WorkItemSnapshot(4168, 1, "User Story", "Archive orders older than seven years", "New", null, null, "Sample Project", null, null, string.Empty, false);
        var closed = new WorkItemSnapshot(4190, 4, "Task", "Spike", "Closed", null, null, "Sample Project", 4168, null, string.Empty, false);
        var removed = closed with { Id = 4191, State = "Removed" };
        var split = new ChildSplit([], [closed, removed], []);
        var target = new MoveTarget("Sprint 24", @"Sample Project\Sprint 24", false, "development · 14 days left");
        IReadOnlyList<MovedItem>? movedItems = null;

        var action = MoveWorkItemToSprint.Create(fixtures.Connection, story, split, Place, target, null, items => movedItems = items);
        await Assert.That(action.RequiresConfirmation).IsFalse();
        var pipeline = new ActionPipeline();
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Moved User Story 4168 from the backlog to Sprint 24. Its 2 closed tasks and bugs stay in the backlog.");
        await Assert.That(movedItems).IsEquivalentTo([new MovedItem(4168, @"Sample Project\Sprint 24", 10)], CollectionOrdering.Matching);
        await Assert.That(Writes(fixtures).Single().Body).IsEqualTo(Patch(1, @"Sample Project\Sprint 24"));
    }

    [Test]
    public async Task A_move_accepted_with_an_answer_that_cannot_be_read_is_said_as_moved_without_undo()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();

        fixtures.Capture.MapBody = (uri, text) => uri == Uri(4165) ? "{" : text;
        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(
            "Moved User Story 4165 from the backlog to Sprint 24. Azure DevOps accepted it, but its answer could not be read, so Undo is not offered.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNull();
    }

    [Test]
    public async Task A_refused_move_is_said_in_the_apps_words_and_nothing_else_is_sent()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();

        // Someone changed it since it was read: the revision test fails (Azure DevOps answers 412 or 400).
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? System.Net.HttpStatusCode.PreconditionFailed : null;
        var stories = StoryReads(fixtures);
        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);

        // The row may hold a stale revision: the list is read again after the failure, so a second S starts from it.
        await Wait.UntilAsync(() => StoryReads(fixtures) > stories);
        await Assert.That(StoryReads(fixtures)).IsEqualTo(stories + 1);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith(
            "Azure DevOps refused to move User Story 4165: it may have changed since it was read (revision 2), or it cannot be moved there.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNull();
        await Assert.That(Writes(fixtures).Count).IsEqualTo(1);
        await Assert.That(page.Backlog.Groups[0].Rows.Any(r => r.Id == 4165)).IsTrue();
    }

    [Test]
    public async Task A_story_with_open_children_asks_first_and_sends_one_patch_per_item_the_story_last()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4160")).IsTrue();
        // Opened before the move: a story stays open through it (the page keeps which stories are open, by id).
        await Assert.That(page.Backlog.SetStoryOpen(4160, true)).IsTrue();

        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;
        var pipeline = test.Services.Actions;
        await Assert.That(pipeline.IsConfirming).IsTrue();
        var pending = pipeline.Pending!;
        await Assert.That(pending.Title).IsEqualTo("Move User Story 4160 and its 3 open tasks and bugs to Sprint 24?");
        await Assert.That(pending.Consequence).IsEqualTo(
            "These move to Sprint 24, in this order, each only if it has not changed since it was read:"
            + "\n• Task 4161 · Reminder schedule settings per customer (New, now in the backlog)"
            + "\n• Bug 4163 · Reminder preview shows the wrong currency (Active, now in the backlog)"
            + "\n• Task 4164 · Wait for the legal text of the reminder (Blocked, now in the backlog)"
            + "\n• User Story 4160 · Remind customers of unpaid invoices by e-mail (New, now in the backlog)"
            + "\n\n1 closed task or bug stays in the backlog, where it was done."
            + " The app does not know whether Task 4164 (Blocked) is closed: neither the team's process nor the type maps its state, so it counts as open and moves."
            + "\n\nNothing else changes: no state, assignee or order. There is no Undo for this move: to take it back, move the story again.");
        await Assert.That(pending.ConfirmText).IsEqualTo("Move 4 work items");
        await Assert.That(Writes(fixtures)).IsEmpty();

        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Moved User Story 4160 and its 3 open tasks and bugs from the backlog to Sprint 24. Its closed task or bug stays in the backlog.");
        await Assert.That(pipeline.PendingUndo).IsNull();
        var target = @"Sample Project\Sprint 24";
        await Assert.That(Writes(fixtures).Select(w => (w.Uri, w.Body))).IsEquivalentTo(
            [
                (Uri(4161), Patch(1, target)),
                (Uri(4163), Patch(3, target)),
                (Uri(4164), Patch(2, target)),
                (Uri(4160), Patch(6, target)),
            ],
            CollectionOrdering.Matching);

        // The list shows the move before the next read: the story heads its group in Sprint 24 with its children (each row
        // in the Backlog view follows its story; the closed one, 4162, stays in the backlog's iteration),
        // and the selection stays on the story.
        var sprint24 = page.Backlog.Groups.Single(g => g.Title.StartsWith("Sprint 24", StringComparison.Ordinal));
        await Assert.That(sprint24.Rows.Where(r => r.Id is >= 4160 and <= 4164).Select(r => r.Id)).IsEquivalentTo([4160, 4161, 4162, 4163, 4164], CollectionOrdering.Matching);
        await Assert.That(page.Backlog.Lists!.Value!.Children.Single(c => c.Id == 4162).IterationPath).IsEqualTo("Sample Project");
        await Assert.That(page.Backlog.Groups[0].Rows.Any(r => r.Id is >= 4160 and <= 4164)).IsFalse();
        await Assert.That(page.Backlog.Detail.Selected?.Id).IsEqualTo(4160);
    }

    [Test]
    public async Task In_a_renamed_project_the_open_children_are_listed_to_move_along()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4160")).IsTrue();

        // The children answer with the project's new name; the app still holds the one saved at connecting.
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("workitemsbatch", StringComparison.Ordinal)
            ? text.Replace("\"System.Id\"", "\"System.TeamProject\": \"Renamed\", \"System.Id\"", StringComparison.Ordinal)
            : text;
        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;

        var pending = test.Services.Actions.Pending!;
        await Assert.That(pending.ConfirmText).IsEqualTo("Move 4 work items");
        await Assert.That(pending.Consequence).Contains("Task 4161").And.Contains("Bug 4163").And.Contains("Task 4164");
    }

    [Test]
    public async Task A_failure_part_way_says_exactly_what_moved_and_what_did_not()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4160")).IsTrue();
        fixtures.Capture.Status = (method, uri) => method == "PATCH" && uri.Contains("/workitems/4163", StringComparison.Ordinal) ? System.Net.HttpStatusCode.BadRequest : null;

        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;
        var stories = StoryReads(fixtures);
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Wait.UntilAsync(() => StoryReads(fixtures) > stories);
        await Assert.That(StoryReads(fixtures)).IsEqualTo(stories + 1);
        var message = test.Services.Actions.LastResult!.Message;
        await Assert.That(message).StartsWith(
            "Moved to Sprint 24: Task 4161. Not moved: Bug 4163, Task 4164, User Story 4160. Bug 4163 failed: Azure DevOps refused to move Bug 4163: it may have changed since it was read (revision 3), or it cannot be moved there.");
        await Assert.That(message).EndsWith(" The list is read again.");
        await Assert.That(Writes(fixtures).Count).IsEqualTo(2);
    }

    [Test]
    public async Task The_sprints_view_reads_a_storys_children_when_it_moves_and_tasks_cannot_move_alone()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);
        await Assert.That(page.IsSprintsView).IsTrue();

        // A task: the action is off, with its reason.
        await Assert.That(page.StartAction("select-work-item:4141")).IsTrue();
        await Assert.That(page.Board.Detail.MoveToSprintAction.CanRun).IsFalse();
        await Assert.That(page.Board.Detail.MoveToSprintAction.UnavailableReason).IsEqualTo(
            "Move to sprint moves User Story items; a Task moves with its parent when the parent moves.");

        // Story 4140 in Sprint 24 (open tasks 4141, 4142, bug 4143): the Sprints list does not hold its children whole, so
        // they are read (1 WIQL, 1 batch) and the move asks first.
        await Assert.That(page.StartAction("select-work-item:4140")).IsTrue();
        await Assert.That(page.Board.Detail.MoveToSprintAction.CanRun).IsTrue();
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction("move-to-sprint:Sprint 25")).IsTrue();
        await page.Board.Detail.Moving;
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/_apis/wit/wiql", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/workitemsbatch", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(test.Services.Actions.Pending!.Title).IsEqualTo("Move User Story 4140 and its 3 open tasks and bugs to Sprint 25?");
        test.Services.Actions.Cancel();
        await Assert.That(Writes(fixtures)).IsEmpty();
    }

    [Test]
    public async Task S_moves_the_selected_work_item_in_the_list_the_pane_and_beside()
    {
        await Assert.That(WorkItemKeyboard.ActionFor(Key.S, KeyModifiers.None)).IsEqualTo(WorkItemActions.MoveToSprint.Name);
        await Assert.That(WorkItemKeyboard.ActionFor(Key.S, KeyModifiers.Shift)).IsNull();
        var map = new PaneKeyMap("User Story 4165", WorkItemKeyboard.Kind, [WorkItemKeyboard.Kind]) { Side = new SideKeyMap("User Story 4166", WorkItemKeyboard.Kind, [WorkItemKeyboard.Kind]) };
        foreach (var pane in new[] { Pane.List, Pane.Detail, Pane.Side })
        {
            var route = PaneKeys.Route(pane, Key.S, KeyModifiers.None, map);
            await Assert.That(route.Kind).IsEqualTo(KeyRouteKind.Action);
            await Assert.That(route.Name).IsEqualTo("move-to-sprint");
        }

        // The palette's entries: the picker, the next sprint and the backlog, each when it applies.
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-work-item:4140")).IsTrue();
        await Assert.That(page.Board.Detail.NextSprintTarget?.Name).IsEqualTo("Sprint 25");
        await Assert.That(page.Board.Detail.BacklogTarget?.Words).IsEqualTo("the backlog");
        await Assert.That(page.Board.Detail.MoveTargets.Select(t => t.Name)).IsEquivalentTo(["Sprint 23", "Sprint 25", "Backlog"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_network_failure_part_way_still_says_what_moved()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4160")).IsTrue();
        // Not a refusal Azure DevOps answers but an exit of another kind (no answer; a cancel takes the same way out).
        fixtures.Capture.NoAnswer = (method, uri) => method == "PATCH" && uri.Contains("/workitems/4163", StringComparison.Ordinal);

        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith(
            "Moved to Sprint 24: Task 4161. Not moved: Bug 4163, Task 4164, User Story 4160. Bug 4163 failed: Could not reach Azure DevOps (dev.azure.com). Check your connection and try again. The list is read again.");
    }

    [Test]
    public async Task A_cancel_part_way_still_says_what_moved_and_reads_the_list_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var story = new WorkItemSnapshot(4160, 6, "User Story", "Remind customers", "New", null, null, "Sample Project", null, null, string.Empty, false);
        var first = new WorkItemSnapshot(4161, 1, "Task", "Settings", "New", null, null, "Sample Project", 4160, null, string.Empty, false);
        var second = first with { Id = 4163, Type = "Bug", Rev = 3 };
        var target = new MoveTarget("Sprint 24", @"Sample Project\Sprint 24", false, string.Empty);
        var refreshed = 0;
        IReadOnlyList<MovedItem>? moved = null;
        var action = MoveWorkItemToSprint.Create(
            fixtures.Connection, story, new ChildSplit([first, second], [], []), Place, target, () => refreshed++, items => moved = items);

        // The user's cancel arrives while Bug 4163 is being sent.
        using var cancel = new CancellationTokenSource();
        fixtures.Capture.Hold = uri =>
        {
            if (uri.Contains("/workitems/4163", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }

            return Task.CompletedTask;
        };

        var failed = await Assert.ThrowsAsync<ActionFailedException>(() => action.Send(cancel.Token));
        await Assert.That(failed!.Message).IsEqualTo(
            "Moved to Sprint 24: Task 4161. Not moved: Bug 4163, User Story 4160. Bug 4163 failed: the move was cancelled. The list is read again.");
        await Assert.That(failed.PartWay).IsTrue();
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(moved!.Select(m => m.Id)).IsEquivalentTo([4161], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_dialog_leaves_out_a_state_or_place_it_does_not_know()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var story = new WorkItemSnapshot(4160, 6, "User Story", "Remind customers", "New", null, null, "Sample Project", null, null, string.Empty, false);
        var noPlace = new WorkItemSnapshot(4161, 1, "Task", "Settings", "New", null, null, string.Empty, 4160, null, string.Empty, false);
        var noState = noPlace with { Id = 4163, Title = "Preview", State = string.Empty, IterationPath = @"Sample Project\Sprint 22" };
        var neither = noPlace with { Id = 4164, Title = "Text", State = string.Empty };
        var target = new MoveTarget("Sprint 24", @"Sample Project\Sprint 24", false, string.Empty);
        var backlog = TeamBacklog.Known(fixtures.Connection) ?? await TeamBacklog.ReadAsync(fixtures.Connection, fixtures.Time, CancellationToken.None);
        var split = MoveWorkItemToSprint.Split(new StoryChildren([noPlace, noState, neither]), backlog, target);

        var action = MoveWorkItemToSprint.Create(fixtures.Connection, story, split, Place, target, null, null);

        await Assert.That(action.Consequence).Contains("\n• Task 4161 · Settings (New)\n• Task 4163 · Preview (now in Sprint 22)\n• Task 4164 · Text\n");
        await Assert.That(action.Consequence).DoesNotContain("(, ");
    }

    [Test]
    public async Task The_dialog_says_where_a_child_in_another_sprint_is_and_sends_nothing_for_one_already_there()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var story = new WorkItemSnapshot(4160, 6, "User Story", "Remind customers", "New", null, null, "Sample Project", null, null, string.Empty, false);
        var elsewhere = new WorkItemSnapshot(4161, 1, "Task", "Settings", "New", null, null, @"Sample Project\Sprint 22", 4160, null, string.Empty, false);
        var there = elsewhere with { Id = 4163, Type = "Bug", Title = "Preview", State = "Active", IterationPath = @"Sample Project\Sprint 24" };
        var target = new MoveTarget("Sprint 24", @"Sample Project\Sprint 24", false, string.Empty);
        var backlog = TeamBacklog.Known(fixtures.Connection) ?? await TeamBacklog.ReadAsync(fixtures.Connection, fixtures.Time, CancellationToken.None);
        var split = MoveWorkItemToSprint.Split(new StoryChildren([elsewhere, there]), backlog, target);

        var action = MoveWorkItemToSprint.Create(fixtures.Connection, story, split, Place, target, null, null);
        await Assert.That(action.Consequence).IsEqualTo(
            "These move to Sprint 24, in this order, each only if it has not changed since it was read:"
            + "\n• Task 4161 · Settings (New, now in Sprint 22)"
            + "\n• User Story 4160 · Remind customers (New, now in the backlog)"
            + "\n\nNo closed task or bug stays behind. Already in Sprint 24, so nothing is sent for it: Bug 4163."
            + "\n\nNothing else changes: no state, assignee or order. There is no Undo for this move: to take it back, move the story again.");
        await Assert.That(action.Details).DoesNotContain("/workitems/4163");
        await Assert.That(action.ConfirmText).IsEqualTo("Move 2 work items");
    }

    [Test]
    public async Task A_story_in_another_teams_sprint_can_go_back_to_the_backlog_and_the_notice_names_where_it_was()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4169")).IsTrue();
        await Assert.That(page.Backlog.Detail.BacklogTarget?.Words).IsEqualTo("the backlog");
        await Assert.That(page.Backlog.Detail.Selected!.Sprint).IsEqualTo(@"Mobile team\Sprint 7");

        await Assert.That(page.StartAction("move-to-sprint:backlog")).IsTrue();
        await page.Backlog.Detail.Moving;
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(@"Moved User Story 4169 from Mobile team\Sprint 7 to the backlog.");
        await Assert.That(Writes(fixtures).Single().Body).IsEqualTo(Patch(3, "Sample Project"));
    }

    [Test]
    public async Task A_tab_beside_moves_with_the_backlog_views_sprints_and_refreshes_the_lists()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        using var tab = new WorkItemItemTab(4165, test.Services.Connection.Current!, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        // Only the Backlog view runs (the Sprints view's team list is not leased): its sprints are the tab's targets.
        await Assert.That(TeamWorkItemLists.Peek(test.Services.Connection.Current!)).IsNull();
        await Assert.That(tab.TeamSprints).IsNotEmpty();
        await Assert.That(tab.Detail.MoveToSprintAction.CanRun).IsTrue();

        var stories = StoryReads(fixtures);
        await Assert.That(tab.Detail.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await tab.Detail.Moving;
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Wait.UntilAsync(() => StoryReads(fixtures) > stories);
        await Assert.That(StoryReads(fixtures)).IsEqualTo(stories + 1);
    }

    [Test]
    public async Task On_home_S_moves_with_the_teams_sprints_once_the_backlog_settings_are_read()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        var row = panel.VisibleRows().First(r => r.Snapshot?.Type == "User Story");
        panel.Detail.Selection.SelectRow(row);

        // Home reads the team's backlog settings once, after its list: then its list (the team's iterations, as every list
        // reads them) gives the same targets as the Sprints page, without it having been shown.
        await Assert.That(panel.Detail.MoveToSprintAction.UnavailableReason).IsNull();
        await Assert.That(panel.Detail.MoveToSprintAction.CanRun).IsTrue();
        var own = row.Snapshot!.IterationPath;
        await Assert.That(panel.Detail.MoveTargets.Select(t => t.Path)).IsEquivalentTo(
            _homeTargets.Where(p => p != own),
            CollectionOrdering.Matching);
        var target = panel.Detail.MoveTargets.First(t => !t.IsBacklog);
        var before = fixtures.Requests.Count;
        await Assert.That(panel.StartAction($"move-to-sprint:{target.Name}")).IsTrue();
        await panel.Detail.Moving;
        await Assert.That(fixtures.Capture.Bodies.Count(b => b.Body.Contains($"[System.Parent] = {row.Id}", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/_apis/wit/wiql", StringComparison.Ordinal))).IsEqualTo(1);
        if (test.Services.Actions.IsConfirming)
        {
            await Assert.That(test.Services.Actions.Pending!.Title).StartsWith($"Move User Story {row.Id} and its");
            test.Services.Actions.Cancel();
        }
        else
        {
            await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        }
    }

    private static readonly string[] _homeTargets = [@"Sample Project\Sprint 23", @"Sample Project\Sprint 24", @"Sample Project\Sprint 25", "Sample Project"];

    private static string Place(string? path) => path == "Sample Project" ? "the backlog" : path![(path!.LastIndexOf('\\') + 1)..];

    private static int StoryReads(DefaultFixtures fixtures) =>
        fixtures.Requests.Count(r => r.Contains("/_apis/wit/wiql?", StringComparison.Ordinal) && r.Contains("$top=401", StringComparison.Ordinal));
}
