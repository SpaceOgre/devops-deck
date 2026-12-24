using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Sprints page over the default fixtures: the team's items per sprint, the scope (saved), the filters, the
/// selection through filters and refreshes, the lease while shown, the cap and the actions on someone else's item.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SprintsPageTests
{
    [Test]
    public async Task The_page_shows_the_team_items_per_sprint_with_counts_and_progress()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var groups = page.Board.Groups;
        await Assert.That(groups.Select(g => string.Join(" · ", g.Title.Split(" · ").Take(2)))).IsEquivalentTo(
            ["Sprint 22 · releasing", "Sprint 23 · test", "Sprint 24 · development"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.Count)).IsEquivalentTo(["7", "11", "12"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // Someone else's story with its children: assignee on every row, progress on the story.
        var story = groups[2].Rows.Single(r => r.Id == 4140);
        await Assert.That(story.IsStoryHeader).IsTrue();
        await Assert.That(story.HasProgress).IsTrue();
        await Assert.That(story.Progress).EndsWith(" done");
        await Assert.That(story.ProgressToolTip).Contains("items you cannot see do not");
        var unassigned = groups.SelectMany(g => g.Rows).Single(r => r.Id == 4144);
        await Assert.That(unassigned.Metadata).IsEqualTo("Unassigned");

        // The story spanning two sprints heads its group in both: in its own (Sprint 23) as any story, in Sprint 24, where
        // its task 4138 is, with a note that says why it is there too.
        var own = groups[1].Rows.Single(r => r.Id == 4135);
        var other = groups[2].Rows.Single(r => r.Id == 4135);
        await Assert.That(own.IsStoryHeader && other.IsStoryHeader).IsTrue();
        await Assert.That(own.HasSprintNote).IsFalse();
        await Assert.That(own.ToolTip).DoesNotContain("The story is in");
        await Assert.That(other.SprintNote).IsEqualTo("User Story in Sprint 23");
        await Assert.That(other.ToolTip).EndsWith("It is in Sprint 23, and heads the items under it in this sprint too.");
        await Assert.That(groups.SelectMany(g => g.Rows).Count(r => r.HasSprintNote)).IsEqualTo(1);

        // The pane's Sprint line is the story's own sprint, with its phase, in both groups; the second says why it is there.
        await Assert.That(own.Sprint).StartsWith("Sprint 23 · test");
        await Assert.That(other.Sprint).IsEqualTo(own.Sprint);
        await Assert.That(own.HasSprintListedNote).IsFalse();
        await Assert.That(other.SprintListedNote).IsEqualTo("Listed here for the items under it in Sprint 24.");
        await Assert.That(groups[2].Rows.Single(r => r.Id == 4138).Sprint).StartsWith("Sprint 24 · development");

        // The first row is selected; the page's subject is it.
        await Assert.That(page.Board.Detail.Selected).IsEqualTo(groups[0].Rows[0]);
        await Assert.That(page.SubjectName).IsEqualTo(groups[0].Rows[0].Name);
        await Assert.That(page.Board.CutText).IsNull();
    }

    [Test]
    public async Task Stories_start_open_and_fold_independently_per_sprint()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var own = page.Board.Groups[1].Rows.Single(r => r.Id == 4135);
        var other = page.Board.Groups[2].Rows.Single(r => r.Id == 4135);
        var child = page.Board.Groups[2].Rows.Single(r => r.Id == 4138);
        await Assert.That(own.IsOpen && other.IsOpen).IsTrue();

        page.Board.Detail.Selection.SelectRow(child);
        other.ToggleFold();
        await Assert.That(own.IsOpen).IsTrue();
        await Assert.That(other.IsOpen).IsFalse();
        await Assert.That(page.Board.VisibleRows()).DoesNotContain(child);
        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(other);
        await Assert.That(page.Board.Groups[2].Count).IsEqualTo("12");

        await Assert.That(page.StartAction("filter:text=#4138")).IsTrue();
        await Assert.That(page.Board.VisibleRows().Select(r => r.Id)).Contains(4138);
        await Assert.That(page.Board.Groups.Single().Rows.First().IsFoldForced).IsTrue();
        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.Board.VisibleRows().Select(r => r.Id)).DoesNotContain(4138);
        await Assert.That(page.FoldSelection(1)).IsTrue();
        await Assert.That(page.Board.VisibleRows().Select(r => r.Id)).Contains(4138);
    }

    [Test]
    public async Task Mine_shows_only_my_items_and_is_saved_in_settings()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using (var page = await OpenAsync(test))
        {
            await Assert.That(page.StartAction("scope:mine")).IsTrue();

            var rows = page.Board.VisibleRows();
            await Assert.That(rows).IsNotEmpty();
            await Assert.That(rows.Where(r => !r.IsStoryHeader).All(r => r.Snapshot!.IsMine)).IsTrue();
            await Assert.That(rows.Any(r => r.Id == 4140)).IsFalse();
            await Assert.That(test.Services.Settings.Current.SprintsOptions.Scope).IsEqualTo(SprintsScope.Mine);
        }

        using var again = await OpenAsync(test);
        await Assert.That(again.Board.Scope).IsEqualTo(SprintsScope.Mine);
        await Assert.That(again.Filters.SelectedScope.Value).IsEqualTo(SprintsScope.Mine);
    }

    [Test]
    public async Task A_filter_keeps_the_selected_row_when_shown_and_else_selects_the_first()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Board.VisibleRows().Single(r => r.Id == 4144);
        ((IRowSelection)page.Board.Detail.Selection).SelectRow(picked);

        await Assert.That(page.StartAction("filter:assignee=Unassigned")).IsTrue();
        await Assert.That(page.Board.Detail.Selected?.Id).IsEqualTo(4144);
        await Assert.That(page.Filters.Chips.Select(c => c.Text)).Contains("Assignee: Unassigned");

        await Assert.That(page.StartAction("filter:text=receipts")).IsTrue();
        var shown = page.Board.VisibleRows();
        await Assert.That(shown.Any(r => r.Id == 4144)).IsFalse();
        await Assert.That(page.Board.Detail.Selected).IsEqualTo(shown.Count > 0 ? shown[0] : null);

        await Assert.That(page.StartAction("filter:text=no such words anywhere")).IsTrue();
        await Assert.That(page.Board.VisibleRows()).IsEmpty();
        await Assert.That(page.Board.NoMatchText).IsEqualTo("No work item matches the filters.");
        await Assert.That(page.Board.Detail.Selected).IsNull();

        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.Board.Filter.IsEmpty).IsTrue();
        await Assert.That(page.Board.Groups.Select(g => g.Count)).IsEquivalentTo(["7", "11", "12"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(page.Board.NoMatchText).IsNull();
    }

    [Test]
    public async Task Group_counts_follow_the_filter_and_empty_sprints_go()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("filter:sprint=Sprint 24")).IsTrue();

        await Assert.That(page.Board.Groups.Count).IsEqualTo(1);
        await Assert.That(page.Board.Groups[0].Count).IsEqualTo("12");
        await Assert.That(page.StartAction("filter:type=Bug")).IsTrue();
        var bugs = page.Board.Groups.Single().Rows.Where(r => r.Snapshot!.Type == "Bug").ToList();
        await Assert.That(bugs.All(r => r.Snapshot!.Type == "Bug")).IsTrue();
        await Assert.That(page.Board.Groups[0].Count).IsEqualTo(bugs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Test]
    public async Task A_refresh_keeps_the_selection_also_when_its_row_left_and_a_filter_replaces_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Board.VisibleRows().Single(r => r.Id == 4141);
        ((IRowSelection)page.Board.Detail.Selection).SelectRow(picked);

        await RefreshAsync(page.Board.Lists!.Source);
        await Assert.That(page.Board.Detail.Selected?.Id).IsEqualTo(4141);
        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(picked);

        DropFromTeamQuery(fixtures, 4141);
        await RefreshAsync(page.Board.Lists!.Source);
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(page.Board.Entries).Contains(picked);
        await Assert.That(picked.KeptReason).IsEqualTo("No longer in this list");

        // Another row is chosen: it is gone from the group and from the list.
        var story = page.Board.VisibleRows().Single(r => r.Id == picked.Snapshot!.ParentId);
        page.Board.Detail.Selection.SelectRow(story);
        await Assert.That(page.Board.Entries).DoesNotContain(picked);
        await Assert.That(page.Board.VisibleRows()).DoesNotContain(picked);
        await Assert.That(page.Board.Entries.Count).IsEqualTo(page.Board.Groups.Count + page.Board.VisibleRows().Count);
    }

    [Test]
    public async Task Folding_a_story_around_a_kept_task_keeps_the_groups_and_the_list_in_step()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var picked = page.Board.VisibleRows().Single(r => r.Id == 4141);
        ((IRowSelection)page.Board.Detail.Selection).SelectRow(picked);
        DropFromTeamQuery(fixtures, 4141);
        await RefreshAsync(page.Board.Lists!.Source);
        await page.WhenLoadedAsync();

        foreach (var story in page.Board.VisibleRows().Where(r => r.CanFold).ToList())
        {
            story.ToggleFoldCommand.Execute(null);
            await Assert.That(page.Board.Entries.OfType<WorkItemRowViewModel>()).IsEquivalentTo(page.Board.VisibleRows());
            story.ToggleFoldCommand.Execute(null);
            await Assert.That(page.Board.Entries.OfType<WorkItemRowViewModel>()).IsEquivalentTo(page.Board.VisibleRows());
        }

        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(picked);
        page.Board.Scope = SprintsScope.Mine;
        await Assert.That(page.Board.VisibleRows()).DoesNotContain(picked);
        await Assert.That(page.Board.Entries).DoesNotContain(picked);
    }

    [Test]
    public async Task The_source_is_leased_only_while_the_page_is_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Board.Lists).IsNotNull();
        page.OnHidden();
        await Assert.That(page.Board.Lists).IsNull();
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Lists).IsNotNull();
        await Assert.That(page.Board.Groups.Count).IsEqualTo(3);
    }

    [Test]
    public async Task Actions_work_on_someone_elses_item_through_the_pipeline()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-work-item:4141")).IsTrue();
        await Assert.That(page.Board.Detail.Selected?.Id).IsEqualTo(4141);
        await Assert.That(page.Board.Detail.Selected!.Snapshot!.IsMine).IsFalse();

        var parked = await page.Board.Lists!.Source.ParkedAsync();
        var refreshed = page.Board.Lists.Source.ParkedAsync(parked.Number);
        // Direct: sent at once, and the toast names whose it was (Undo gives it back).
        await Assert.That(page.StartAction(WorkItemActions.AssignToMe.Name)).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(DevOpsDeck.App.Shared.Actions.ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Assigned Task 4141 to you (it was ");
        await Assert.That(test.Services.Actions.PendingUndo).IsNotNull();
        await refreshed;

        var write = fixtures.Bodies.Single(b => b.Method == "PATCH");
        await Assert.That(write.Uri).Contains("/_apis/wit/workitems/4141");
        await Assert.That(write.Body).Contains("/fields/System.AssignedTo");
    }

    [Test]
    public async Task The_palette_reads_the_page_as_a_work_item_page()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        IWorkItemPage asPage = page;
        await Assert.That(asPage.WorkItemDetail).IsSameReferenceAs(page.Board.Detail);
        await Assert.That(page.StartAction("scope:nobody")).IsFalse();
        await Assert.That(page.StartAction("filter:colour=blue")).IsFalse();
        await Assert.That(page.StartAction("select-work-item:99999")).IsFalse();
    }

    [Test]
    public async Task More_than_500_team_items_are_cut_to_the_first_500_with_a_line()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) || !uri.Contains("top=501", StringComparison.Ordinal))
            {
                return body;
            }

            var answer = JsonNode.Parse(body)!.AsObject();
            var items = answer["workItems"]!.AsArray();
            for (var id = 9000; items.Count < 501; id++)
            {
                items.Add(new JsonObject { ["id"] = id, ["url"] = $"https://dev.azure.com/fabrikam-sample/_apis/wit/workItems/{id}" });
            }

            return answer.ToJsonString();
        };
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var list = page.Board.Lists!.Value!;
        await Assert.That(list.MayHaveMore).IsTrue();
        await Assert.That(page.Board.CutText).IsEqualTo("Showing the team's first 500 work items by id. Filters apply to these.");

        // 500 ids read in 3 batches of at most 200 (the fixture answers the 29 it knows), the 501st never asked for.
        var batches = fixtures.Capture.Bodies
            .Where(b => b.Uri.Contains("/_apis/wit/workitemsbatch", StringComparison.Ordinal))
            .Select(b => JsonNode.Parse(b.Body)!["ids"]!.AsArray().Select(i => (int)i!).ToList())
            .ToList();
        var itemBatches = batches.Where(ids => ids.Any(id => id >= 9000)).ToList();
        await Assert.That(itemBatches.Count).IsEqualTo(3);
        await Assert.That(itemBatches.Sum(ids => ids.Count)).IsEqualTo(500);
        await Assert.That(itemBatches.All(ids => ids.Count <= 200)).IsTrue();
        await Assert.That(itemBatches.Any(ids => ids.Contains(9471))).IsFalse();
    }

    [Test]
    public async Task The_team_query_names_the_relevant_sprints_and_the_team_areas()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var query = fixtures.Capture.Bodies.Single(b => b.Uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) && b.Uri.Contains("top=501", StringComparison.Ordinal)).Body;
        await Assert.That(query).Contains("Sprint 22");
        await Assert.That(query).Contains("Sprint 24");
        await Assert.That(query).Contains("[System.AreaPath] UNDER");
        await Assert.That(query).DoesNotContain("@Me");
    }

    private static async Task<SprintsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new SprintsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    // Refreshes the source and waits until its value is applied (the loop parks again).
    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }

    // The team's WIQL no longer returns the item (moved out of the sprints).
    private static void DropFromTeamQuery(DefaultFixtures fixtures, int id) =>
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) || !uri.Contains("top=501", StringComparison.Ordinal))
            {
                return body;
            }

            var answer = JsonNode.Parse(body)!.AsObject();
            var items = answer["workItems"]!.AsArray();
            _ = items.Remove(items.Single(i => (int)i!["id"]! == id));
            return answer.ToJsonString();
        };
}
