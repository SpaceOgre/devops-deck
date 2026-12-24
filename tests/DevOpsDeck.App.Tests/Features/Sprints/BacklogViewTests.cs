using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Sprints page's Backlog view over the default fixtures: its groups in backlog order, the coming sprint closed, the
/// scope and filter, the view switch (remembered, a bad value falls back), the lease while shown, and the selection kept
/// through a move and a refresh.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogViewTests
{
    [Test]
    public async Task A_story_whose_parent_is_not_on_the_backlog_shows_the_parents_name_title_and_type_icon()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenBacklogAsync(test);

        // 4165's parent is the Feature 4090, which no list of the backlog holds: it is read in one batch.
        var story = page.Backlog.Groups[0].Rows.Single(r => r.Id == 4165);
        await Assert.That(story.ParentTitle).IsEqualTo("Billing revamp");
        await Assert.That(story.ParentLabel).Contains("4090").And.IsNotEqualTo("4090");
        await Assert.That(story.ParentIconKey).IsEqualTo(WorkItemRules.IconKey("Feature"));
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task No_parent_is_read_when_every_parent_is_held()
    {
        WorkItemSnapshot Item(int id, int? parent) =>
            new(id, 1, "User Story", "t", "New", null, null, null, parent, DateTimeOffset.UnixEpoch, string.Empty, false, null, null, null, null, false);

        // A story under a story, and a child under its story: nothing is missing, so the loader makes no batch call.
        await Assert.That(LoadBacklog.MissingParents([Item(1, null), Item(2, 1)], [Item(3, 2)])).IsEmpty();

        // A parent that is not held is asked for once, however many items name it.
        await Assert.That(LoadBacklog.MissingParents([Item(1, 90), Item(2, 90)], [Item(3, 1)])).IsEquivalentTo([90]);
    }

    [Test]
    public async Task The_backlog_view_lists_the_backlog_then_the_current_and_coming_sprints_in_backlog_order()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenBacklogAsync(test);

        var groups = page.Backlog.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            [
                "Backlog",
                "Sprint 23 · test · 5 days left · 30 Nov – 18 Dec",
                "Sprint 24 · development · 14 days left · 14 Dec – 1 Jan",
                "Sprint 25 · coming · 28 Dec – 15 Jan",
            ],
            CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.Count)).IsEquivalentTo(["5", "2", "2", "2"], CollectionOrdering.Matching);

        // The backlog in its order (StackRank, not id), every story closed at first (the team plans stories), each with its
        // count; opened, each story is followed by its children by id, closed ones too.
        await Assert.That(groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(groups[0].Rows.Select(r => (r.Id, r.CanFold, r.IsOpen))).IsEquivalentTo(
            [(4160, true, false), (4166, true, false), (4165, false, false), (4169, false, false), (4168, false, false)], CollectionOrdering.Matching);
        await Assert.That(groups[0].Rows[0].Progress).IsEqualTo("1/4 done");
        await Assert.That(groups[0].Rows[0].ProgressToolTip).StartsWith("1 of 4 child items done. ");

        // 4169 sits in another team's sprint under the backlog iteration: backlog by the rule, and its row says where.
        await Assert.That(groups[0].Rows.Where(r => r.HasIterationNote).Select(r => (r.Id, r.IterationNote))).IsEquivalentTo(
            [(4169, @"In Mobile team\Sprint 7")], CollectionOrdering.Matching);
        await Assert.That(groups.Skip(1).SelectMany(g => g.Rows).Any(r => r.HasIterationNote)).IsFalse();

        // The current sprints open, the coming one closed until opened: its rows are not built.
        await Assert.That(groups.Select(g => g.IsExpanded)).IsEquivalentTo([true, true, true, false], CollectionOrdering.Matching);
        await Assert.That(groups[3].Rows).IsEmpty();
        await Assert.That(groups[3].ToggleText).IsEqualTo("Show the items of Sprint 25");
        groups[3].Toggle();
        await Assert.That(groups[3].Rows.All(row => row.IsStoryHeader)).IsTrue();
        await Assert.That(groups[3].ToggleText).IsEqualTo("Hide the items of Sprint 25");

        await Assert.That(page.StartAction("expand-all")).IsTrue();
        await Assert.That(groups[3].Rows.Select(r => r.Id)).IsEquivalentTo([4170, 4171, 4172, 4173], CollectionOrdering.Matching);
        await Assert.That(groups[0].Rows.Select(r => r.Id)).IsEquivalentTo(
            [4160, 4161, 4162, 4163, 4164, 4166, 4167, 4165, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(groups[0].Rows.Where(r => r.IsStoryHeader).Select(r => r.Id)).IsEquivalentTo(
            [4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);

        await Assert.That(page.Backlog.CountText).IsEqualTo(
            "11 items: 5 on the backlog, 6 in current and coming sprints. Completed and removed ones are not listed.");
        await Assert.That(page.Backlog.CutText).IsNull();
        await Assert.That(page.Backlog.Detail.Selected?.Id).IsEqualTo(4160);
        await Assert.That(page.SubjectName).IsEqualTo("User Story 4160");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Mine_and_the_filter_apply_to_the_backlog_and_its_groups_keep_a_story_for_its_matching_children()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenBacklogAsync(test);

        // Mine: my story 4160, closed as every story is; opened, only its child of mine (4163).
        await Assert.That(page.StartAction("scope:mine")).IsTrue();
        await Assert.That(page.Backlog.Scope).IsEqualTo(SprintsScope.Mine);
        await Assert.That(page.Backlog.Groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4160], CollectionOrdering.Matching);
        await Assert.That(page.Backlog.SetStoryOpen(4160, true)).IsTrue();
        await Assert.That(page.Backlog.Groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4160, 4163], CollectionOrdering.Matching);
        await Assert.That(page.Backlog.SetStoryOpen(4160, false)).IsTrue();

        // The filter: 4160 is listed only for its child 4164 (greyed, not counted), and shows open down to it while the
        // filter is on; its chevron cannot close it then. Without the filter it is closed again, as it was.
        await Assert.That(page.StartAction("scope:everyone")).IsTrue();
        page.Filters.Text = "legal text";
        await Assert.That(page.Backlog.Groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4160, 4164], CollectionOrdering.Matching);
        await Assert.That(page.Backlog.Groups[0].Count).IsEqualTo("0");
        var story = page.Backlog.Groups[0].Rows[0];
        await Assert.That((story.IsOpen, story.IsFoldForced)).IsEqualTo((true, true));
        await Assert.That(page.Backlog.SetStoryOpen(4160, false)).IsFalse();
        page.Filters.Text = string.Empty;
        await Assert.That(page.Backlog.Groups[0].Rows.Select(r => r.Id)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_view_is_remembered_and_a_bad_saved_value_opens_the_sprints_view()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using (var page = await OpenBacklogAsync(test))
        {
            await Assert.That(test.Services.Settings.Current.SprintsOptions.View).IsEqualTo(SprintsPageView.Backlog);
        }

        using (var again = await OpenAsync(test))
        {
            await Assert.That(again.IsBacklogView).IsTrue();
            await Assert.That(again.Detail).IsSameReferenceAs(again.Backlog.Detail);
            await Assert.That(again.StartAction("view:sprints")).IsTrue();
            await Assert.That(again.Detail).IsSameReferenceAs(again.Board.Detail);
            await Assert.That(again.StartAction("view:roadmap")).IsFalse();
        }

        test.Services.Settings.Update(s => s with { Sprints = s.SprintsOptions with { View = (SprintsPageView)7 } });
        using var bad = await OpenAsync(test);
        await Assert.That(bad.SelectedView.View).IsEqualTo(SprintsPageView.Sprints);
        await Assert.That(bad.IsSprintsView).IsTrue();
    }

    [Test]
    public async Task Only_the_shown_views_list_is_leased()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Board.Lists).IsNotNull();
        await Assert.That(page.Backlog.Lists).IsNull();
        await Assert.That(page.StartAction("view:backlog")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Lists).IsNull();
        await Assert.That(page.Backlog.Lists).IsNotNull();
        page.OnHidden();
        await Assert.That(page.Backlog.Lists).IsNull();
    }

    [Test]
    public async Task A_story_moved_at_once_shows_in_its_new_group_keeps_the_selection_and_survives_a_refresh()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenBacklogAsync(test);
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();

        await Assert.That(page.StartAction("move-to-sprint:Sprint 24")).IsTrue();
        await page.Backlog.Detail.Moving;
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(DevOpsDeck.App.Shared.Actions.ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Moved User Story 4165 from the backlog to Sprint 24.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNotNull();

        var sprint24 = page.Backlog.Groups.Single(g => g.Title.StartsWith("Sprint 24", StringComparison.Ordinal));
        await Assert.That(sprint24.Rows.Any(r => r.Id == 4165)).IsTrue();
        await Assert.That(page.Backlog.Groups[0].Rows.Any(r => r.Id == 4165)).IsFalse();
        await Assert.That(page.Backlog.Detail.Selected?.Id).IsEqualTo(4165);
        await Assert.That(sprint24.Rows).Contains(page.Backlog.Detail.Selected!);

        // The fixtures do not change on a write: the next read has it back on the backlog, and the selection follows it.
        await RefreshAsync(page.Backlog.Lists!.Source);
        await Assert.That(page.Backlog.Detail.Selected?.Id).IsEqualTo(4165);
        await Assert.That(page.Backlog.Groups[0].Rows).Contains(page.Backlog.Detail.Selected!);
    }

    [Test]
    [Arguments("backlog")]
    [Arguments("sprints")]
    public async Task A_move_left_before_its_refresh_is_dropped_by_the_first_read_of_the_page_shown_again(string view)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction($"view:{view}")).IsTrue();
        await page.WhenLoadedAsync();
        for (var i = 0; i < 4; i++)
        {
            await RefreshShownAsync();
        }

        var row = Rows().First(r => !r.IsChild);
        var (id, rev) = (row.Id, row.Snapshot!.Rev);
        MovedItem[] moved = [new(id, row.Snapshot!.IterationPath!, rev + 7)];
        if (view == "backlog")
        {
            page.Backlog.Moved(moved);
        }
        else
        {
            page.Board.Moved(moved);
        }

        await Assert.That(Rows().First(r => r.Id == id).Snapshot!.Rev).IsEqualTo(rev + 7);

        // Left before the refresh, and nothing else holds the list: the page shown again has a new one.
        page.OnHidden();
        page.OnShown();
        await page.WhenLoadedAsync();
        await RefreshShownAsync();

        await Assert.That(Rows().First(r => r.Id == id).Snapshot!.Rev).IsEqualTo(rev);

        IReadOnlyList<WorkItemRowViewModel> Rows() => view == "backlog" ? page.Backlog.VisibleRows() : page.Board.VisibleRows();

        Task RefreshShownAsync() => view == "backlog" ? RefreshAsync(page.Backlog.Lists!.Source) : RefreshAsync(page.Board.Lists!.Source);
    }

    [Test]
    public async Task A_picked_story_that_left_the_backlog_stays_until_another_is_chosen_or_its_group_is_closed()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenBacklogAsync(test);
        var board = page.Backlog;
        var group = board.Groups[0];
        var row = group.Rows[1];
        board.Detail.Selection.SelectRow(row);
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) || !uri.Contains("top=401", StringComparison.Ordinal))
            {
                return body;
            }

            var answer = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
            var items = answer["workItems"]!.AsArray();
            _ = items.Remove(items.Single(i => (int)i!["id"]! == row.Id));
            return answer.ToJsonString();
        };
        await RefreshAsync(board.Lists!.Source);
        await page.WhenLoadedAsync();

        await Assert.That(board.Detail.Selected).IsSameReferenceAs(row);
        await Assert.That(group.Rows[1]).IsSameReferenceAs(row);
        await Assert.That(row.KeptReason).IsEqualTo("No longer in this list");
        await Assert.That(board.Entries).Contains(row);

        // Its tasks went with it from the list; the stories around it open and close as before.
        await Assert.That(row.CanFold).IsFalse();
        var story = group.Rows.First(r => r.CanFold);
        foreach (var open in new[] { true, false })
        {
            await Assert.That(board.SetStoryOpen(story.Id, open)).IsTrue();
            await Assert.That(board.Entries.OfType<WorkItemRowViewModel>()).IsEquivalentTo(board.VisibleRows());
            await Assert.That(board.Detail.Selected).IsSameReferenceAs(row);
        }

        group.Toggle();
        await Assert.That(board.Entries).DoesNotContain(row);
        await Assert.That(board.Detail.Selection.Kept).IsNull();
        group.Toggle();
        await Assert.That(group.Rows).DoesNotContain(row);
    }

    internal static async Task<SprintsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new SprintsViewModel(test.Services.Connection.Current!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    internal static async Task<SprintsViewModel> OpenBacklogAsync(TestServices test)
    {
        var page = await OpenAsync(test);
        _ = page.StartAction("view:backlog");
        await page.WhenLoadedAsync();
        return page;
    }

    internal static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }
}
