using DevOpsDeck.App.Features.Sprints;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// What becomes of the moves made after one that is taken back (<see cref="OrderQueue"/>): each is made again on the order
/// without it, by the orders the moves kept. Items are numbers; the order is 1 2 3 4 unless said.
/// </summary>
public class OrderQueueTests
{
    [Test]
    // A placement (9, to an end or between) is only left out of what the later move saw.
    [Arguments(new[] { 1, 2, 3 }, 9, 3, 3, 1, new[] { 1, 3, 2 })]
    [Arguments(new[] { 1, 2, 3 }, 9, 3, 1, 3, new[] { 2, 3, 1 })]
    [Arguments(new[] { 1, 2, 3 }, 9, 0, 3, 0, new[] { 3, 1, 2 })]
    // It passed only the one that was not made: nothing is left of it.
    [Arguments(new[] { 1, 2, 3 }, 9, 3, 3, 3, null)]
    // One that had a place is back in it: 4 to the top, then 1 below 2, 1 last, 3 above 1.
    [Arguments(new[] { 1, 2, 3, 4 }, 4, 0, 1, 2, new[] { 2, 1, 3, 4 })]
    [Arguments(new[] { 1, 2, 3, 4 }, 4, 0, 1, 3, new[] { 2, 3, 4, 1 })]
    [Arguments(new[] { 1, 2, 3, 4 }, 4, 0, 3, 1, new[] { 3, 1, 2, 4 })]
    // 1 above 4, which was at the top: it is above 2 without that too.
    [Arguments(new[] { 1, 2, 3, 4 }, 4, 0, 1, 0, null)]
    public async Task A_later_move_is_made_again_without_the_one_taken_back(int[] order, int first, int firstTo, int second, int secondTo, int[]? after)
    {
        var queue = new OrderQueue();
        var gone = Change(order, first, firstTo);
        var later = Change(gone.After, second, secondTo);
        queue.Add(gone);
        queue.Add(later);

        await Assert.That(queue.TakeBack(gone)).IsTrue();

        if (after is null)
        {
            await Assert.That(queue.IsEmpty).IsTrue();
            return;
        }

        await Assert.That(queue.All.Single()).IsSameReferenceAs(later);
        await Assert.That(later.Before).IsEquivalentTo(order, CollectionOrdering.Matching);
        await Assert.That(later.After).IsEquivalentTo(after, CollectionOrdering.Matching);
        await Assert.That(later.Lost).IsNull();
    }

    [Test]
    public async Task Moves_after_it_build_on_each_other_and_the_same_items_go_with_it()
    {
        var queue = new OrderQueue();
        var gone = Change([1, 2, 3, 4], 4, 0);
        var second = Change(gone.After, 3, 2);
        var same = Change(second.After, 4, 3);
        var third = Change(second.After, 1, 3);
        foreach (var change in new[] { gone, second, same, third })
        {
            queue.Add(change);
        }

        queue.TakeBack(gone);

        // 3 over 2, then 1 last: on 1 2 3 4.
        await Assert.That(queue.All).IsEquivalentTo([second, third], CollectionOrdering.Matching);
        await Assert.That(second.After).IsEquivalentTo([1, 3, 2, 4], CollectionOrdering.Matching);
        await Assert.That(third.Before).IsEquivalentTo([1, 3, 2, 4], CollectionOrdering.Matching);
        await Assert.That(third.After).IsEquivalentTo([3, 2, 4, 1], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_move_of_an_item_the_earlier_order_did_not_have_says_which_move_it_was_made_after()
    {
        var queue = new OrderQueue();
        var gone = Change([1, 2, 3], 3, 0);
        var later = Change([3, 1, 7, 2], 7, 1);
        var last = Change([3, 7, 1, 2], 2, 2);
        queue.Add(gone);
        queue.Add(later);
        queue.Add(last);

        queue.TakeBack(gone);

        await Assert.That(later.Lost).IsEqualTo("Idea 3");
        await Assert.That(BacklogMoveSend.BuiltOn(later.Lost!)).IsEqualTo("it was made after the move of Idea 3, which was not made.");
        await Assert.That(last.After).IsEquivalentTo([2, 1, 3], CollectionOrdering.Matching);
        await Assert.That(queue.TakeBack(later)).IsTrue();
        await Assert.That(last.After).IsEquivalentTo([2, 1, 3], CollectionOrdering.Matching);
        await Assert.That(queue.TakeBack(later)).IsFalse();
    }

    // An item that is not in the order has no place yet.
    private static OrderChange Change(IReadOnlyList<int> order, int id, int to) => new()
    {
        Id = id,
        Name = $"Idea {id}",
        GroupKey = "backlog",
        ParentId = 0,
        Before = order,
        After = BacklogOrder.Moved(order, id, to),
        WasUnplaced = !order.Contains(id),
        IsSealed = true,
    };
}
