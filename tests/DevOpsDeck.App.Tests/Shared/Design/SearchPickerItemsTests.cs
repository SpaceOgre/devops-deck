using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class SearchPickerItemsTests
{
    private static readonly string[] _names = ["Billing Engine", "Åland Ferries", "Kundtjänst", "Orders", "Överblick Support", "Tågplanering"];

    [Test]
    public async Task An_empty_query_shows_every_item_in_order()
    {
        var items = Create();

        await Assert.That(items.Matches).IsEquivalentTo(_names, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("order", new[] { "Orders" })]
    [Arguments("ORDER", new[] { "Orders" })]
    [Arguments("in", new[] { "Billing Engine", "Tågplanering" })]
    [Arguments("  ferr ", new[] { "Åland Ferries" })]
    [Arguments("åland", new[] { "Åland Ferries" })]
    [Arguments("ÖVERBLICK", new[] { "Överblick Support" })]
    [Arguments("tjän", new[] { "Kundtjänst" })]
    [Arguments("zzz", new string[0])]
    public async Task Typing_keeps_the_items_containing_the_text_anywhere_ignoring_case(string query, string[] expected)
    {
        var items = Create();

        items.Query = query;

        await Assert.That(items.Matches).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Clearing_the_query_shows_everything_again()
    {
        var items = Create();
        items.Query = "order";

        items.Query = string.Empty;

        await Assert.That(items.Matches).Count().IsEqualTo(_names.Length);
    }

    [Test]
    public async Task Items_added_or_removed_later_are_filtered_by_the_current_query()
    {
        var items = Create();
        items.Query = "or";

        items.All.Add("Search Orchestrator");
        items.All.Remove("Orders");

        await Assert.That(items.Matches).IsEquivalentTo(["Överblick Support", "Search Orchestrator"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Clearing_all_items_leaves_no_matches()
    {
        var items = Create();

        items.All.Clear();

        await Assert.That(items.Matches).IsEmpty();
    }

    private static SearchPickerItems<string> Create()
    {
        var items = new SearchPickerItems<string>(name => name);
        foreach (var name in _names)
        {
            items.All.Add(name);
        }

        return items;
    }
}
