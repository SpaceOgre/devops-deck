using DevOpsDeck.App.Shared.Design.Controls;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>The items behind a <see cref="CheckListPicker"/>: the filter, the tick commands and when a change is told.</summary>
public class CheckListItemsTests
{
    [Test]
    public async Task Typing_filters_and_the_commands_tick_or_untick_the_items_shown_once_each()
    {
        var items = new CheckListItems();
        items.Set([(1, "orders-api CI", true), (2, "orders-api Merge queue", true), (3, "web Deploy", true)]);
        var changes = 0;
        items.Changed += (_, _) => changes++;

        items.Query = "ORDERS";
        await Assert.That(items.Matches.Select(i => i.Text)).IsEquivalentTo(["orders-api CI", "orders-api Merge queue"], CollectionOrdering.Matching);
        await Assert.That(items.IsFiltered).IsTrue();

        items.UntickShown();
        await Assert.That(changes).IsEqualTo(1); // one change for the two items
        await Assert.That(items.CheckedCount).IsEqualTo(1);

        items.Query = string.Empty;
        items.All[2].IsChecked = false;
        await Assert.That(changes).IsEqualTo(2);

        items.TickAll();
        await Assert.That(changes).IsEqualTo(3);
        await Assert.That(items.CheckedCount).IsEqualTo(3);

        // Ticking what is already ticked changes nothing and says nothing.
        items.TickShown();
        await Assert.That(changes).IsEqualTo(3);
    }

    [Test]
    public async Task Set_keeps_each_item_by_key_and_tells_nothing()
    {
        var items = new CheckListItems();
        items.Set([(1, "orders-api CI", true), (2, "web Deploy", true)]);
        var kept = items.All[1];
        var changes = 0;
        items.Changed += (_, _) => changes++;

        items.Set([(0, "billing-web CI", true), (2, "web Deploy (renamed)", false)]);

        await Assert.That(items.All[1]).IsSameReferenceAs(kept);
        await Assert.That(kept.Text).IsEqualTo("web Deploy (renamed)");
        await Assert.That(kept.IsChecked).IsFalse();
        await Assert.That(items.Count).IsEqualTo(2);
        await Assert.That(changes).IsEqualTo(0);
        items.Query = "zzz";
        await Assert.That(items.Matches).IsEmpty();
    }
}
