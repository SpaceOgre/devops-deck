using Avalonia.Input;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The Backlog view's stories are closed at first (the team plans stories): a story shows its count, its tasks and bugs
/// only when opened (the chevron, Right and Left, the palette's Expand all and Collapse all). Which are open lasts while
/// the page does (a refresh, a view switch, a move), never saved. The filter opens a story down to its matching children;
/// closing a story moves a selection on its child to the story; j/k go over shown rows only. The Sprints view is as it was.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogStoryFoldTests
{
    private static readonly PaneKeyMap _keys = new("User Story 4160", WorkItemKeyboard.Kind, [WorkItemKeyboard.Kind]);

    [Test]
    public async Task The_rule_closes_every_story_opens_those_asked_and_holds_open_those_the_filter_or_mine_lists_for_a_child()
    {
        var story = Item(1, "User Story");
        var other = Item(2, "User Story");
        var lone = Item(3, "User Story");
        WorkItemEntry[] entries =
        [
            new(story, WorkItemRowKind.Story), new(Item(11, "Task", 1), WorkItemRowKind.Child), new(Item(12, "Bug", 1), WorkItemRowKind.Child),
            new(other, WorkItemRowKind.Story, IsContext: true), new(Item(21, "Task", 2), WorkItemRowKind.Child),
            new(lone, WorkItemRowKind.Story),
        ];

        static IEnumerable<(int, bool, bool, bool)> Shown(IReadOnlyList<BacklogRow> rows) =>
            rows.Select(r => (r.Entry.Item.Id, r.CanFold, r.IsOpen, r.IsForced));

        // Nothing open: the stories alone, except one listed only for its child (Mine), held open down to it.
        await Assert.That(Shown(BacklogRules.Rows(entries, new HashSet<int>(), filtered: false))).IsEquivalentTo(
            [(1, true, false, false), (2, true, true, true), (21, false, false, false), (3, false, false, false)], CollectionOrdering.Matching);

        // Story 1 open: its children follow it, in their order.
        await Assert.That(BacklogRules.Rows(entries, new HashSet<int> { 1 }, filtered: false).Select(r => r.Entry.Item.Id)).IsEquivalentTo(
            [1, 11, 12, 2, 21, 3], CollectionOrdering.Matching);

        // The filter on: every story with a matching child shows open down to it, whatever was chosen.
        await Assert.That(Shown(BacklogRules.Rows(entries, new HashSet<int>(), filtered: true)).Take(3)).IsEquivalentTo(
            [(1, true, true, true), (11, false, false, false), (12, false, false, false)], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Which_stories_are_open_is_kept_through_a_refresh_and_a_view_switch()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var backlog = page.Backlog;

        await Assert.That(backlog.SetStoryOpen(4166, true)).IsTrue();
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4167, 4165, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(backlog.Groups[0].Rows.Single(r => r.Id == 4166).FoldText).IsEqualTo("Hide the items under User Story 4166");

        await BacklogViewTests.RefreshAsync(backlog.Lists!.Source);
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4167, 4165, 4169, 4168], CollectionOrdering.Matching);

        await Assert.That(page.StartAction("view:sprints")).IsTrue();
        await Assert.That(page.StartAction("view:backlog")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4167, 4165, 4169, 4168], CollectionOrdering.Matching);

        // Not saved: the settings hold the view only.
        await Assert.That(test.Services.Settings.Current.SprintsOptions.View).IsEqualTo(SprintsPageView.Backlog);

        await Assert.That(page.StartAction("collapse-all")).IsTrue();
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Closing_a_story_whose_child_is_selected_selects_the_story_and_j_k_go_over_shown_rows_only()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var backlog = page.Backlog;

        // A hidden task selected by id opens its story, so the selection shows.
        await Assert.That(page.StartAction("select-work-item:4163")).IsTrue();
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4163);
        await Assert.That(Ids(backlog).Take(5)).IsEquivalentTo([4160, 4161, 4162, 4163, 4164], CollectionOrdering.Matching);

        await Assert.That(backlog.SetStoryOpen(4160, false)).IsTrue();
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4160);
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);

        // j from the closed story goes to the next story, not into its hidden tasks.
        await Assert.That((page.MoveSelection(1) as WorkItemRowViewModel)?.Id).IsEqualTo(4166);

        // Collapse all with a child selected: the selection goes to its story too.
        await Assert.That(page.StartAction("expand-all")).IsTrue();
        await Assert.That(page.StartAction("select-work-item:4167")).IsTrue();
        await Assert.That(page.StartAction("collapse-all")).IsTrue();
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4166);
    }

    [Test]
    public async Task Right_opens_a_story_then_enters_it_and_left_goes_back_to_the_story_then_closes_it()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var backlog = page.Backlog;
        page.Panes.Focus(Pane.List);
        bool Press(Key key) => PaneKeys.Apply(PaneKeys.Route(Pane.List, key, KeyModifiers.None, _keys), page, out _);
        await Assert.That(page.StartAction("select-work-item:4160")).IsTrue();

        await Assert.That(Press(Key.Right)).IsTrue();
        await Assert.That(Ids(backlog).Take(5)).IsEquivalentTo([4160, 4161, 4162, 4163, 4164], CollectionOrdering.Matching);
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4160);

        await Assert.That(Press(Key.Right)).IsTrue();
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4161);
        await Assert.That(Press(Key.Right)).IsFalse();

        await Assert.That(Press(Key.Left)).IsTrue();
        await Assert.That(backlog.Detail.Selected?.Id).IsEqualTo(4160);
        await Assert.That(Press(Key.Left)).IsTrue();
        await Assert.That(Ids(backlog)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);
        await Assert.That(Press(Key.Left)).IsFalse();

        // A story without tasks or bugs: nothing to open, the key stays the list's.
        await Assert.That(page.StartAction("select-work-item:4165")).IsTrue();
        await Assert.That(Press(Key.Right)).IsFalse();
    }

    [Test]
    public async Task The_palette_folds_the_current_view_and_leaves_matching_children_visible()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        var context = new FeatureContext(test.Services, new RecordingNavigator { CurrentPage = page });

        var commands = SprintsFeature.Commands(context).ToList();
        var expand = commands.Single(c => c.Title == "Backlog: expand all");
        expand.Run();
        await Assert.That(page.Backlog.Groups.All(group => group.IsExpanded)).IsTrue();
        await Assert.That(Ids(page.Backlog).Take(5)).IsEquivalentTo([4160, 4161, 4162, 4163, 4164], CollectionOrdering.Matching);
        commands.Single(c => c.Title == "Backlog: collapse all").Run();
        await Assert.That(page.Backlog.Groups.Skip(1).All(group => !group.IsExpanded)).IsTrue();
        await Assert.That(Ids(page.Backlog)).IsEquivalentTo([4160, 4166, 4165, 4169, 4168], CollectionOrdering.Matching);

        await Assert.That(page.StartAction("view:sprints")).IsTrue();
        await Assert.That(SprintsFeature.Commands(context).Any(c =>
            c.Title.StartsWith("Backlog:", StringComparison.Ordinal) && !c.Title.StartsWith("Backlog: show ", StringComparison.Ordinal))).IsFalse();
        await page.WhenLoadedAsync();
        commands = SprintsFeature.Commands(context).ToList();
        var story = page.Board.VisibleRows().Single(r => r.Id == 4140);
        page.Board.Detail.Selection.SelectRow(page.Board.VisibleRows().First(r => r.Snapshot?.ParentId == story.Id));
        commands.Single(c => c.Title == "Sprints: collapse all").Run();
        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(story);
        await Assert.That(story.IsOpen).IsFalse();

        commands.Single(c => c.Title == "Sprints: expand all").Run();
        await Assert.That(story.IsOpen).IsTrue();

        await Assert.That(page.StartAction("filter:text=4140")).IsTrue();
        commands.Single(c => c.Title == "Sprints: collapse all").Run();
        await Assert.That(page.Board.VisibleRows().Select(r => r.Id)).Contains(4140);
    }

    // The backlog group's rows by id.
    private static IEnumerable<int> Ids(BacklogBoard backlog) => backlog.Groups[0].Rows.Select(r => r.Id);

    private static WorkItemSnapshot Item(int id, string type, int? parent = null) =>
        new(id, 1, type, $"Item {id}", "New", null, null, "Sample Project", parent, DateTimeOffset.UnixEpoch, string.Empty, false);
}
