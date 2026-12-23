using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The team's backlog order inside each sprint, in the Sprints view and home's list, and the two tabs of the Sprints page.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogOrderListsTests
{
    private static readonly Sprint _sprint = new(Guid.NewGuid(), "Sprint 24", @"P\Sprint 24", null, null);

    private static WorkItemSnapshot Item(int id, string type, double? order, int? parent = null) =>
        new(id, 1, type, $"Item {id}", "Active", null, null, @"P\Sprint 24", parent, null, string.Empty, true, Order: order);

    [Test]
    public async Task Stories_follow_the_order_field_then_the_id_and_those_without_one_come_last()
    {
        var list = new WorkItemList(
            [_sprint],
            [
                Item(1, "User Story", null),
                Item(2, "User Story", 500),
                Item(3, "User Story", 100),
                Item(4, "User Story", 500),
                Item(5, "User Story", null),
                Item(6, "Task", 1, parent: 2),
                Item(7, "Task", 2, parent: 2),
                Item(8, "Task", 0),
            ],
            [],
            []);

        var section = WorkItemRules.Group(list, [new(_sprint, SprintPhase.Development, default, default, default, 5)]).Single();

        // Children and items without a story stay by id, whatever their order field says.
        await Assert.That(section.Entries.Select(e => e.Item.Id)).IsEquivalentTo([3, 2, 6, 7, 4, 1, 5, 8], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Home_reads_the_order_fields_name_once_after_its_list_and_orders_from_the_next_read()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services) { AutoSelect = false };
        await panel.WhenLoadedAsync();

        // By id on the first read: the name is not known yet.
        await Assert.That(Count(fixtures, "/work/backlogconfiguration?")).IsEqualTo(1);
        var first = fixtures.Requests.ToList();
        var batch = first.FindIndex(r => r.Contains("workitemsbatch", StringComparison.Ordinal));
        var configuration = first.FindIndex(r => r.Contains("/work/backlogconfiguration?", StringComparison.Ordinal));
        await Assert.That(configuration).IsGreaterThan(batch);
        await Assert.That(fixtures.Capture.Bodies.First(b => b.Uri.Contains("workitemsbatch", StringComparison.Ordinal)).Body)
            .DoesNotContain("StackRank");

        var sent = fixtures.Capture.Bodies.Count;
        using var lists = WorkItemLists.Acquire(fixtures.Connection, test.Services.Sync);
        await BacklogViewTests.RefreshAsync(lists.Value.Source);

        await Assert.That(fixtures.Capture.Bodies.Skip(sent).First(b => b.Uri.Contains("workitemsbatch", StringComparison.Ordinal)).Body)
            .Contains("Microsoft.VSTS.Common.StackRank");
        await Assert.That(lists.Value.Value!.OrderField).IsEqualTo("Microsoft.VSTS.Common.StackRank");
        await Assert.That(lists.Value.Value.Items.Any(i => i.Order is not null)).IsTrue();
        await Assert.That(Count(fixtures, "/work/backlogconfiguration?")).IsEqualTo(1);
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.InternalServerError)]
    public async Task Home_lists_by_id_when_the_backlog_settings_cannot_be_read(HttpStatusCode status)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("/work/backlogconfiguration?", StringComparison.Ordinal) ? status : null;
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();

        await Assert.That(panel.VisibleRows()).IsNotEmpty();
        await Assert.That(panel.Lists.Error).IsNull();
        await Assert.That(panel.Lists.Value!.OrderField).IsNull();
    }

    [Test]
    public async Task The_selection_stays_on_its_item_when_the_order_changes()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var panel = new WorkItemPanel(fixtures.Connection, test.Services);
        await panel.WhenLoadedAsync();
        var row = panel.VisibleRows()[^1];
        panel.Detail.Selection.SelectRow(row);

        using var lists = WorkItemLists.Acquire(fixtures.Connection, test.Services.Sync);
        await BacklogViewTests.RefreshAsync(lists.Value.Source);

        await Assert.That(panel.Detail.Selected?.Id).IsEqualTo(row.Id);
    }

    [Test]
    public async Task The_sprints_view_is_in_backlog_order_from_its_first_read()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);

        var stories = page.Board.VisibleRows().Where(r => r.Snapshot is { } item && WorkItemRules.IsStory(item.Type) && !r.IsChild).ToList();
        await Assert.That(stories.Any(r => r.Snapshot!.Order is not null)).IsTrue();
        foreach (var group in page.Board.Groups)
        {
            var orders = group.Rows.Where(r => r.Snapshot is { } item && !r.IsChild && WorkItemRules.IsStory(item.Type))
                .Select(r => r.Snapshot!.Order ?? double.PositiveInfinity)
                .ToList();
            await Assert.That(orders).IsEquivalentTo(orders.Order().ToList(), CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task The_page_has_a_tab_per_view_and_follows_the_view_chosen_elsewhere()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);

        await Assert.That(page.Views.Tabs.Select(t => t.Name)).IsEquivalentTo(["Sprints", "Backlog", "Plan"], CollectionOrdering.Matching);
        await Assert.That(page.Views.Tabs.Select(t => t.IsSelected)).IsEquivalentTo([true, false, false], CollectionOrdering.Matching);

        page.StartAction("view:backlog");
        await Assert.That(page.Views.Tabs.Select(t => t.IsSelected)).IsEquivalentTo([false, true, false], CollectionOrdering.Matching);

        page.Views.Tabs[0].Command.Execute(null);
        await Assert.That(page.IsBacklogView).IsFalse();
        await Assert.That(page.Views.Tabs.Select(t => t.IsSelected)).IsEquivalentTo([true, false, false], CollectionOrdering.Matching);
    }

    private static int Count(DefaultFixtures fixtures, string part) =>
        fixtures.Requests.Count(r => r.Contains(part, StringComparison.Ordinal));
}
