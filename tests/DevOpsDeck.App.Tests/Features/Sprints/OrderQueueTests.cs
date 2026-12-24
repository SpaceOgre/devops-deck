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
        Add(queue, gone);
        Add(queue, later);

        await Assert.That(queue.TakeBack(gone)).IsTrue();

        if (after is null)
        {
            await Assert.That(queue.IsEmpty).IsTrue();
            return;
        }

        await Assert.That(queue.All.Single()).IsSameReferenceAs(later);
        await Assert.That(later.Before).IsEquivalentTo(order, CollectionOrdering.Matching);
        await Assert.That(later.After).IsEquivalentTo(after, CollectionOrdering.Matching);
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
            Add(queue, change);
        }

        queue.TakeBack(gone);

        // 3 over 2, then 1 last: on 1 2 3 4.
        await Assert.That(queue.All).IsEquivalentTo([second, third], CollectionOrdering.Matching);
        await Assert.That(second.After).IsEquivalentTo([1, 3, 2, 4], CollectionOrdering.Matching);
        await Assert.That(third.Before).IsEquivalentTo([1, 3, 2, 4], CollectionOrdering.Matching);
        await Assert.That(third.After).IsEquivalentTo([3, 2, 4, 1], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_move_of_an_item_that_a_read_brought_in_since_goes_without_the_one_taken_back()
    {
        var queue = new OrderQueue();
        var gone = Change([1, 2, 3], 3, 0);
        var first = Change(gone.After, 1, 2);
        var later = Change([3, 2, 7, 1], 7, 1);
        Add(queue, gone);
        Add(queue, first);
        Add(queue, later);

        queue.TakeBack(gone);

        await Assert.That(first.After).IsEquivalentTo([2, 3, 1], CollectionOrdering.Matching);
        await Assert.That(later.Before.Order()).IsEquivalentTo([1, 2, 3, 7]);
        await Assert.That(later.To.NextId).IsEqualTo(2);
    }

    /// <summary>
    /// Every sequence of up to three moves (an Undo among them) of three items with a place and one without, each accepted or
    /// not, before or after the next is made. A list of numbers is Azure DevOps. Each move sent must start from where the item
    /// stands there and go between two that follow each other; and in the end every two items that no refused move and no Undo
    /// is about stand as the user last saw them, so no other move was lost.
    /// </summary>
    [Test]
    public async Task No_sequence_of_moves_loses_one_or_sends_one_that_does_not_fit()
    {
        var walk = new Walk();
        walk.Go([], 0);

        await Assert.That(walk.Wrong).IsEmpty();
        await Assert.That(walk.Ends).IsGreaterThan(10_000);
    }

    // A step: a press (item, target), the pause running out (S), Undo of the last accepted move, or the next one's answer.
    private readonly record struct Step(char Kind, int Id = 0, int Target = 0)
    {
        public override string ToString() => Kind == 'P' ? $"{Id}to{Target}" : Kind.ToString();
    }

    private sealed class Walk
    {
        private const int Moves = 3;

        private static readonly int[] _items = [1, 2, 3, 9];

        public List<string> Wrong { get; } = [];

        public int Ends { get; private set; }

        // The state is made again from its steps: the queue changes its moves in place.
        public void Go(List<Step> steps, int moves)
        {
            var state = new State();
            steps.ForEach(state.Do);

            if (Wrong.Count > 5)
            {
                return;
            }

            if (state.Wrong is { } wrong)
            {
                Wrong.Add($"{string.Join(' ', steps)}: {wrong}");
                return;
            }

            if (moves == Moves && !state.Waits)
            {
                Ends++;
                if (state.AtEnd() is { } lost)
                {
                    Wrong.Add($"{string.Join(' ', steps)}: {lost}");
                }

                return;
            }

            List<Step> next = [];
            if (state.Waits)
            {
                next.AddRange([new('A'), new('R')]);
            }

            if (moves < Moves)
            {
                // The pause matters only to a further press on the same item: any other step ends it anyway.
                var paused = steps is [.., { Kind: 'S' }];
                if (paused)
                {
                    next.Clear();
                }
                else
                {
                    if (state.CanUndo)
                    {
                        next.Add(new('U'));
                    }

                    if (state.OpenId is { } open)
                    {
                        next.Add(new('S', open));
                    }
                }

                next.AddRange(from id in paused ? [steps[^1].Id] : _items from target in state.Targets(id) select new Step('P', id, target));
            }

            foreach (var step in next)
            {
                Go([.. steps, step], moves + (step.Kind is 'P' or 'U' ? 1 : 0));
            }
        }
    }

    private sealed class State
    {
        private readonly OrderQueue _queue = new();
        private readonly HashSet<int> _about = [];
        private List<int> _server = [1, 2, 3];
        private List<int> _seen = [1, 2, 3];
        private List<int>? _seenBeforeUndo;
        private OrderChange? _undoable;
        private OrderChange? _undo;
        private bool _otherRefused;

        public string? Wrong { get; private set; }

        public int? OpenId => _queue.Open?.Id;

        public bool Waits => _queue.All.Count > 0;

        public void Do(Step step)
        {
            switch (step.Kind)
            {
                case 'P':
                    Press(step.Id, step.Target);
                    break;
                case 'U':
                    Undo();
                    break;
                case 'S':
                    _queue.Seal();
                    break;
                default:
                    Answer(step.Kind == 'A');
                    break;
            }
        }

        public bool CanUndo =>
            // Offered after the last accepted move, and refused by the board when the item waits to be moved again.
            _undo is null && _undoable is { } done && !_queue.HasUnsent(done.Id)
                && BacklogOrder.NeighboursOf(_server, done.Id) == done.To && BacklogOrder.CanGoBetween(_server, done.Id, done.From);

        public IEnumerable<int> Targets(int id)
        {
            var order = Shown(id);
            return Enumerable.Range(0, order.Ids.Count).Where(t => t != order.Index);
        }

        public string? AtEnd()
        {
            var left = _seen.Where(i => !_about.Contains(i)).ToList();
            if (!left.SequenceEqual(_server.Where(i => !_about.Contains(i))))
            {
                return $"seen {Text(_seen)}, but it became {Text(_server)}";
            }

            // An Undo that is refused changes nothing at all.
            return _seenBeforeUndo is { } before && !_otherRefused && !before.SequenceEqual(_server) ? $"seen {Text(before)}, but it became {Text(_server)}" : null;
        }

        private void Press(int id, int target)
        {
            if (_queue.Open is { } open && open.Id != id)
            {
                _queue.Seal();
            }

            var order = Shown(id);
            var made = _queue.Press(id, target, () => Shown(id), (at, after) => Change(at.IsUnplaced ? [.. at.Ids.Where(i => i != id)] : at.Ids, id, after));
            if (made?.WasUnplaced == true)
            {
                _queue.Seal();
            }

            var wanted = BacklogOrder.Moved(order.Ids, id, target);
            _seen = Overlay();
            _seenBeforeUndo = null;
            if (!_seen.SequenceEqual(wanted))
            {
                Wrong = $"put {id} at {target}: shows {Text(_seen)}, not {Text(wanted)}";
            }
        }

        private void Undo()
        {
            _seenBeforeUndo = Overlay();
            _undo = _undoable!.Reverse();
            _undoable = null;
            _queue.AddSending(_undo);
        }

        private void Answer(bool accepted)
        {
            _queue.Seal();
            var change = _queue.Next!;
            if (change.WasUnplaced == _server.Contains(change.Id)
                || (!change.WasUnplaced && BacklogOrder.NeighboursOf(_server, change.Id) != change.From)
                || !BacklogOrder.CanGoBetween(_server, change.Id, change.To))
            {
                Wrong = $"{change.Id} from {change.From} to {change.To} does not fit {Text(_server)}";
                return;
            }

            var isUndo = ReferenceEquals(change, _undo);
            if (isUndo)
            {
                _undo = null;
            }

            if (!accepted)
            {
                _about.Add(change.Id);
                _otherRefused |= !isUndo;
                _queue.TakeBack(change);
                return;
            }

            _server = [.. BacklogOrder.Put(_server.Contains(change.Id) ? _server : [.. _server, change.Id], change.Id, change.To)];
            _queue.Accept(change, 0);
            _queue.TakeShown(1);
            _undoable = change.WasUnplaced || isUndo ? null : change;
            if (isUndo)
            {
                _about.Add(change.Id);
                _seenBeforeUndo = null;
            }
        }

        private StoryOrder Shown(int id)
        {
            var ids = Overlay();
            return ids.Contains(id) ? new("backlog", ids, ids.IndexOf(id)) : new("backlog", [.. ids, id], ids.Count + 1);
        }

        // What the list shows: the moves on top of what was read, as the board does.
        private List<int> Overlay() => _queue.All.Aggregate(
            _server, (ids, change) => [.. BacklogOrder.Put(ids.Contains(change.Id) ? ids : [.. ids, change.Id], change.Id, change.To)]);

        private static string Text(IEnumerable<int> ids) => string.Join('-', ids);
    }

    // Through the queue's own way in: a press on the order as given.
    private static void Add(OrderQueue queue, OrderChange change)
    {
        queue.Seal();
        queue.Press(change.Id, change.ToIndex, () => new("backlog", change.WasUnplaced ? [.. change.Before, change.Id] : change.Before, 0), (_, _) => change);
        queue.Seal();
    }

    // An item that is not in the order has no place yet.
    private static OrderChange Change(IReadOnlyList<int> order, int id, int to) =>
        Change(order, id, BacklogOrder.Moved(order, id, to));

    private static OrderChange Change(IReadOnlyList<int> order, int id, IReadOnlyList<int> after) => new()
    {
        Id = id,
        Name = $"Idea {id}",
        GroupKey = "backlog",
        ParentId = 0,
        Before = order,
        After = after,
        WasUnplaced = !order.Contains(id),
        IsUnanswered = !order.Contains(id),
    };
}
