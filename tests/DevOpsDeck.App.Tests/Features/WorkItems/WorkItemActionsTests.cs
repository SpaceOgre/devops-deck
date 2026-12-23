using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

public class WorkItemActionsTests
{
    private static async Task<WorkItemList> LoadAsync(DefaultFixtures fixtures) =>
        await LoadWorkItems.RunAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None);

    [Test]
    public async Task One_refresh_reads_the_iterations_my_items_their_parents_and_each_types_states_and_colour()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadAsync(fixtures);

        await Assert.That(list.Items.Select(i => i.Id)).IsEquivalentTo([4101, 4102, 4103, 4111, 4112, 4113, 4114, 4120, 4121, 4122, 4123, 4124]);
        await Assert.That(list.Parents.Select(i => i.Id)).IsEquivalentTo([4110, 4090]);
        await Assert.That(list.States.Select(s => s.Type)).IsEquivalentTo(["User Story", "Task", "Bug", "Feature"]);
        await Assert.That(list.Items.All(i => i.IsMine)).IsTrue();
        await Assert.That(list.Parents.Any(i => i.IsMine)).IsFalse();
        await Assert.That(fixtures.Requests).IsEquivalentTo(
        [
            "GET Sample Project/Sample Project Team/_apis/work/teamsettings/iterations?api-version=7.1",
            "POST Sample Project/_apis/wit/wiql?api-version=7.1",
            "POST _apis/wit/workitemsbatch?api-version=7.1",
            "POST _apis/wit/workitemsbatch?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/User Story/states?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/User Story?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Task/states?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Task?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Bug/states?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Bug?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Feature/states?api-version=7.1",
            "GET Sample Project/_apis/wit/workitemtypes/Feature?api-version=7.1",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_wiql_asks_for_my_items_in_the_relevant_sprints_and_the_batch_for_the_needed_fields()
    {
        using var fixtures = new DefaultFixtures();

        await LoadAsync(fixtures);

        using var wiql = System.Text.Json.JsonDocument.Parse(fixtures.Capture.Bodies.Single(b => b.Uri.Contains("/wiql", StringComparison.Ordinal)).Body);
        await Assert.That(wiql.RootElement.GetProperty("query").GetString()).IsEqualTo(
            """SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AssignedTo] = @Me AND [System.IterationPath] IN ('Sample Project\Sprint 22', 'Sample Project\Sprint 23', 'Sample Project\Sprint 24') ORDER BY [System.Id]""");
        var batches = fixtures.Capture.Bodies.Where(b => b.Uri.Contains("workitemsbatch", StringComparison.Ordinal)).Select(b => b.Body).ToList();
        await Assert.That(batches[0]).StartsWith("""{"ids":[4101,4102,4103,4111,4112,4113,4114,4120,4121,4122,4123,4124],"fields":["System.Id","System.WorkItemType","System.Title","System.State","System.AssignedTo","System.IterationPath","System.Parent","System.ChangedDate","System.Description","System.ChangedBy","System.TeamProject","Custom.OnTest","Custom.OnProd","Custom.OnDemo"],"errorPolicy":"omit"}""");
        await Assert.That(batches[1]).StartsWith("""{"ids":[4110,4090],""");
    }

    [Test]
    public async Task States_come_from_the_cache_on_the_next_refresh()
    {
        using var fixtures = new DefaultFixtures();
        var cache = new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        await LoadWorkItems.RunAsync(fixtures.Connection, cache, fixtures.Time, CancellationToken.None);
        var fresh = new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        await LoadWorkItems.RunAsync(fixtures.Connection, fresh, fixtures.Time, CancellationToken.None);

        await Assert.That(fixtures.Requests.Count(r => r.Contains("/states", StringComparison.Ordinal))).IsEqualTo(4);
        fixtures.Time.Advance(WorkItemStatesCache.MaxAge + TimeSpan.FromMinutes(1));
        await LoadWorkItems.RunAsync(fixtures.Connection, new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time), fixtures.Time, CancellationToken.None);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/states", StringComparison.Ordinal))).IsEqualTo(8);
    }

    [Test]
    public async Task Type_colours_are_read_with_the_states_and_an_entry_cached_without_one_is_read_again()
    {
        using var fixtures = new DefaultFixtures();
        // States cached by an earlier version: fresh, but without the type's colour.
        var key = WorkItemStatesCache.SourceKey(fixtures.Connection, "Task");
        await fixtures.Snapshots.SetAsync(
            fixtures.Connection.CacheKey, key, new WorkItemTypeStates("Task", [new WorkItemState("Active", WorkItemStateCategory.InProgress)]),
            fixtures.Time.GetUtcNow(), WorkItemsJsonContext.Default.WorkItemTypeStates, CancellationToken.None);

        var list = await LoadAsync(fixtures);

        await Assert.That(WorkItemRules.TypeColourOf(list, "Task")).IsEqualTo(new HexColour(0xF2, 0xCB, 0x1D));
        await Assert.That(WorkItemRules.TypeColourOf(list, "User Story")).IsEqualTo(new HexColour(0x00, 0x9C, 0xCC));
        await Assert.That(WorkItemRules.TypeColourOf(list, "Feature")).IsNull();
        await Assert.That(WorkItemRules.TypeColourOf(list, "Epic")).IsNull();
        await Assert.That(fixtures.Requests).Contains("GET Sample Project/_apis/wit/workitemtypes/Task?api-version=7.1");

        // Stored with its colour and version, so a restart asks nothing again.
        var requests = fixtures.Requests.Count;
        var stored = await new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time).GetAsync("Task", CancellationToken.None);
        await Assert.That(stored.Color).IsEqualTo("F2CB1D");
        await Assert.That(stored.Version).IsEqualTo(WorkItemTypeStates.CurrentVersion);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task Descriptions_arrive_as_plain_text()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadAsync(fixtures);

        await Assert.That(list.Items.Single(i => i.Id == 4112).Description)
            .IsEqualTo("Show the customer reference after the order id.\n\n• Sortable\n• Filter box matches anywhere in the reference\n\nSee the spec & the mock-up.");
    }

    [Test]
    public async Task State_colours_are_read_with_the_states_and_kept_in_the_store()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var requests = fixtures.Requests.Count;

        // A new cache (as after a restart) reads the stored states, colours included, without asking again.
        var stored = await new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time)
            .GetAsync("User Story", CancellationToken.None);

        await Assert.That(WorkItemRules.StatesOf(list, "User Story").Select(s => $"{s.Name} {s.Color}")).IsEquivalentTo(
        [
            "New b2b2b2", "Active 007acc", "In review 773b93", "Resolved ff9d00",
            "Ready to verify f2cb1d", "Closed 339933", "Removed ffffff",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(stored.States).IsEquivalentTo(WorkItemRules.StatesOf(list, "User Story"), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(WorkItemRules.StatesOf(list, "Bug")[0].Color).IsNull();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task A_move_to_closed_still_asks_first_shows_the_patch_and_sends_exactly_that()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var story = list.Items.Single(i => i.Id == 4101);
        var closed = WorkItemRules.StatesOf(list, story.Type).Single(s => s.Name == "Closed");
        var refreshed = false;

        var action = ChangeWorkItemState.Create(fixtures.Connection, story, WorkItemRules.StatesOf(list, story.Type), closed, () => refreshed = true, WorkItemActions.MoveToState);

        const string Patch = """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Closed"}]""";
        await Assert.That(action.Title).IsEqualTo("Move User Story 4101 to Closed?");
        await Assert.That(action.Consequence).IsEqualTo(
            "The state changes from Ready to verify to Closed in Azure DevOps, for everyone on the team. If someone changed the work item since it was loaded (revision 9), nothing changes and you are told.");
        await Assert.That(action.Details).IsEqualTo(
            $"PATCH https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101?api-version=7.1\nContent-Type: application/json-patch+json\n{Patch}");
        await Assert.That(action.Subject).IsEqualTo("User Story 4101 · Export invoices as CSV");
        await Assert.That(action.ConfirmText).IsEqualTo("Move to Closed");
        await Assert.That(action.IsDestructive).IsFalse();
        await Assert.That(action.RequiresConfirmation).IsTrue();

        var pipeline = new ActionPipeline();
        var run = pipeline.RunAsync(action);
        pipeline.Confirm();
        await Assert.That(await run).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(refreshed).IsTrue();
        var sent = fixtures.Bodies[^1];
        await Assert.That(sent.Method).IsEqualTo("PATCH");
        await Assert.That(sent.Uri).IsEqualTo("https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101?api-version=7.1");
        await Assert.That(sent.Body).IsEqualTo(Patch);
    }

    [Test]
    public async Task Moving_to_a_removed_state_is_a_danger_action()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var task = list.Items.Single(i => i.Id == 4121);
        var removed = WorkItemRules.StatesOf(list, "Task").Single(s => s.Name == "Removed");

        var action = ChangeWorkItemState.Create(fixtures.Connection, task, WorkItemRules.StatesOf(list, "Task"), removed, null, WorkItemActions.MoveToState);
        await Assert.That(action.IsDestructive).IsTrue();
        await Assert.That(action.RequiresConfirmation).IsTrue();
    }

    [Test]
    public async Task Any_other_move_is_sent_at_once_and_undo_moves_it_back_at_the_new_revision()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var story = list.Items.Single(i => i.Id == 4101);
        var states = WorkItemRules.StatesOf(list, story.Type);
        var active = states.Single(s => s.Name == "Active");
        var refreshed = 0;

        var action = ChangeWorkItemState.Create(fixtures.Connection, story, states, active, () => refreshed++, WorkItemActions.MoveToState);
        await Assert.That(action.RequiresConfirmation).IsFalse();
        await Assert.That(action.Name).IsEqualTo("move-to-state");

        var pipeline = new ActionPipeline();
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Moved User Story 4101 from Ready to verify to Active.");
        await Assert.That(refreshed).IsEqualTo(1);

        // The answer says revision 10: Undo tests that, so a change someone made after it is never overwritten.
        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Moved User Story 4101 from Active to Ready to verify.");
        await Assert.That(fixtures.Bodies.Select(b => b.Body)).IsEquivalentTo(
        [
            """[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.State","value":"Active"}]""",
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.State","value":"Ready to verify"}]""",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(refreshed).IsEqualTo(2);
    }

    [Test]
    public async Task Undo_back_to_a_closed_state_asks_first()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var states = WorkItemRules.StatesOf(list, "User Story");
        var closedStory = list.Items.Single(i => i.Id == 4101) with { State = "Closed" };
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(ChangeWorkItemState.Create(fixtures.Connection, closedStory, states, states.Single(s => s.Name == "Active"), null, WorkItemActions.MoveToState));
        pipeline.PendingUndo!.Run();

        await Assert.That(pipeline.IsConfirming).IsTrue();
        await Assert.That(pipeline.Pending!.Title).IsEqualTo("Move User Story 4101 to Closed?");
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(fixtures.Bodies.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_way_back_the_process_refuses_is_said_and_offers_no_further_undo()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var story = list.Items.Single(i => i.Id == 4101);
        var states = WorkItemRules.StatesOf(list, story.Type);
        var pipeline = new ActionPipeline();
        await pipeline.RunAsync(ChangeWorkItemState.Create(fixtures.Connection, story, states, states.Single(s => s.Name == "Active"), null, WorkItemActions.MoveToState));

        // The type's rules refuse the move back (a transition the process does not allow): 400 from Azure DevOps.
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? System.Net.HttpStatusCode.BadRequest : null;
        pipeline.PendingUndo!.Run();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Succeeded).IsFalse();
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    public async Task Change_state_is_unavailable_with_a_reason()
    {
        var item = new WorkItemSnapshot(1, 1, "Task", "T", "Closed", null, null, null, null, null, string.Empty, true);
        WorkItemState[] states = [new("New", WorkItemStateCategory.Proposed), new("Closed", WorkItemStateCategory.Completed)];

        await Assert.That(ChangeWorkItemState.Check(item, [], "New").Reason).IsEqualTo("The states of Task are not loaded yet.");
        await Assert.That(ChangeWorkItemState.Check(item, states, null).Reason).IsEqualTo("Closed is the last state of Task.");
        await Assert.That(ChangeWorkItemState.Check(item, states, "closed").Reason).IsEqualTo("It is already Closed.");
        await Assert.That(ChangeWorkItemState.Check(item, states, "Done").Reason).IsEqualTo("Task has no state Done.");
        await Assert.That(ChangeWorkItemState.Check(item, states, "New").CanRun).IsTrue();
    }

    [Test]
    public async Task Assign_to_me_shows_the_patch_it_sends_and_sends_exactly_that()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);
        var story = list.Parents.Single(i => i.Id == 4110);
        var me = (await fixtures.Connection.GetSignedInUserAsync()).UniqueName;

        var action = AssignWorkItemToMe.Create(fixtures.Connection, story, me!, null);

        const string Patch = """[{"op":"test","path":"/rev","value":12},{"op":"add","path":"/fields/System.AssignedTo","value":"alex.example@example.test"}]""";
        await Assert.That(AssignWorkItemToMe.Check(story).CanRun).IsTrue();
        await Assert.That(story.AssignedToUniqueName).IsEqualTo("robin.sample@example.test");
        await Assert.That(action.RequiresConfirmation).IsFalse();
        await Assert.That(action.Details).IsEqualTo(
            $"PATCH https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4110?api-version=7.1\nContent-Type: application/json-patch+json\n{Patch}");
        await Assert.That(action.Subject).IsEqualTo("User Story 4110 · Search orders by customer reference");

        var pipeline = new ActionPipeline();
        await Assert.That(await pipeline.RunAsync(action)).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Assigned User Story 4110 to you (it was Robin Sample's).");

        // Undo gives it back to Robin Sample by their sign-in name, at the revision the answer gave (10); its own Undo
        // assigns it to me again.
        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Gave User Story 4110 back to Robin Sample.");
        pipeline.PendingUndo!.Run();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Select(b => b.Body)).IsEquivalentTo(
        [
            Patch,
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.AssignedTo","value":"robin.sample@example.test"}]""",
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.AssignedTo","value":"alex.example@example.test"}]""",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Undo_of_assigning_an_unassigned_item_leaves_it_unassigned_again()
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: false);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", null));
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Assigned Task 4112 to you.");
        pipeline.PendingUndo!.Run();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Left Task 4112 unassigned again.");
        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo("""[{"op":"test","path":"/rev","value":10},{"op":"remove","path":"/fields/System.AssignedTo"}]""");
    }

    [Test]
    public async Task An_assignee_with_a_sign_in_name_but_no_display_name_is_given_back_not_removed()
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: false,
            AssignedToUniqueName: "robin.sample@example.test", HasAssignee: true);
        var pipeline = new ActionPipeline();

        await pipeline.RunAsync(AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", null));
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Assigned Task 4112 to you (it was robin.sample@example.test's).");
        pipeline.PendingUndo!.Run();
        await pipeline.LastRun;

        await Assert.That(fixtures.Bodies[^1].Body).IsEqualTo("""[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.AssignedTo","value":"robin.sample@example.test"}]""");
    }

    [Test]
    public async Task An_assignee_present_without_a_usable_sign_in_name_asks_first()
    {
        using var fixtures = new DefaultFixtures();

        // The identity was in the read, with nothing the app can send back (no display name either).
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: false, HasAssignee: true);

        var action = AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", null);

        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Consequence).StartsWith("The work item is assigned from someone the app cannot name to you in Azure DevOps.");
    }

    [Test]
    [Arguments("assign")]
    [Arguments("assign, asked first")]
    [Arguments("state")]
    [Arguments("state, asked first")]
    [Arguments("undo of assign")]
    public async Task A_refused_change_reads_the_item_again(string which)
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: false);
        WorkItemState[] states = [new("New", WorkItemStateCategory.Proposed), new("Active", WorkItemStateCategory.InProgress), new("Closed", WorkItemStateCategory.Completed)];
        var refreshed = 0;
        void Refresh() => refreshed++;
        var action = which switch
        {
            "assign, asked first" => AssignWorkItemToMe.Create(fixtures.Connection, item with { AssignedToId = Guid.NewGuid(), AssignedTo = "Robin Sample" }, "alex.example@example.test", Refresh),
            "state" => ChangeWorkItemState.Create(fixtures.Connection, item, states, states[1], Refresh, WorkItemActions.MoveToState),
            "state, asked first" => ChangeWorkItemState.Create(fixtures.Connection, item, states, states[2], Refresh, WorkItemActions.MoveToState),
            _ => AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", Refresh),
        };
        var pipeline = new ActionPipeline();
        if (which == "undo of assign")
        {
            await pipeline.RunAsync(action);
            refreshed = 0;
            fixtures.Capture.Status = (_, _) => System.Net.HttpStatusCode.PreconditionFailed;
            pipeline.PendingUndo!.Run();
        }
        else
        {
            fixtures.Capture.Status = (_, _) => System.Net.HttpStatusCode.PreconditionFailed;
            _ = pipeline.RunAsync(action);
            if (action.RequiresConfirmation)
            {
                pipeline.Confirm();
            }
        }

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(refreshed).IsEqualTo(1);
    }

    [Test]
    public async Task An_answer_without_a_revision_offers_no_undo_and_says_why()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/wit/workitems/4112", StringComparison.Ordinal)
            ? body.Replace("\"rev\": 10,", string.Empty, StringComparison.Ordinal)
            : body;
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: false);
        var pipeline = new ActionPipeline();

        await Assert.That(await pipeline.RunAsync(AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", null))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(
            "Assigned Task 4112 to you. Azure DevOps did not say the work item's new revision, so Undo is not offered.");
        await Assert.That(pipeline.PendingUndo).IsNull();
    }

    [Test]
    [Arguments(WorkItemStateCategory.Proposed, false)]
    [Arguments(WorkItemStateCategory.InProgress, false)]
    [Arguments(WorkItemStateCategory.Resolved, false)]
    [Arguments(WorkItemStateCategory.Completed, true)]
    [Arguments(WorkItemStateCategory.Removed, true)]
    [Arguments(WorkItemStateCategory.Unknown, true)]
    public async Task Only_a_move_to_a_known_state_that_is_not_completed_or_removed_is_direct(WorkItemStateCategory category, bool asks)
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", null, null, null, null, null, string.Empty, IsMine: true);
        WorkItemState[] states = [new("New", WorkItemStateCategory.Proposed), new("Target", category)];

        var action = ChangeWorkItemState.Create(fixtures.Connection, item, states, states[1], null, WorkItemActions.MoveToState);

        await Assert.That(ChangeWorkItemState.AsksFirst(states[1])).IsEqualTo(asks);
        await Assert.That(action.RequiresConfirmation).IsEqualTo(asks);
    }

    [Test]
    public async Task Without_the_earlier_assignees_sign_in_name_assign_to_me_asks_first()
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 3, "Task", "T", "New", Guid.NewGuid(), "Robin Sample", null, null, null, string.Empty, IsMine: false);

        var action = AssignWorkItemToMe.Create(fixtures.Connection, item, "alex.example@example.test", null);

        await Assert.That(action.RequiresConfirmation).IsTrue();
        await Assert.That(action.Title).IsEqualTo("Assign Task 4112 to yourself?");
        await Assert.That(action.Consequence).Contains("The app does not know Robin Sample's sign-in name, so it could not give it back afterwards.");
        await Assert.That(action.Undo is null).IsTrue();
    }

    [Test]
    public async Task Assign_to_me_is_unavailable_when_it_is_already_mine()
    {
        var mine = new WorkItemSnapshot(1, 1, "Task", "T", "New", Guid.NewGuid(), "Alex Example", null, null, null, string.Empty, IsMine: true);

        await Assert.That(AssignWorkItemToMe.Check(mine).Reason).IsEqualTo("It is already assigned to you.");
    }

    [Test]
    public async Task Open_in_browser_builds_the_work_item_page_and_skips_the_dialog()
    {
        using var fixtures = new DefaultFixtures();
        var item = new WorkItemSnapshot(4112, 1, "Task", "T", "New", null, null, null, null, null, string.Empty, true);

        var action = OpenWorkItemInBrowser.Create(fixtures.Connection, item, fixtures.Launcher);
        await new ActionPipeline().RunAsync(action);

        await Assert.That(action.RequiresConfirmation).IsFalse();
        await Assert.That(fixtures.Launcher.Opened.Single().AbsoluteUri).IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4112");
    }
}
