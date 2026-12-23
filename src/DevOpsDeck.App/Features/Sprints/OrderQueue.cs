namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The moves of a <see cref="BacklogBoard"/>, in the order they are sent, each until a read shows it. Every move was made on
/// top of the ones before it; only an Undo goes ahead of moves made before it. When a move is taken back, or an Undo is
/// accepted, the later ones not sent yet are reworked: from the orders the moves themselves kept, never from a list read
/// since, so that what someone else changed is still found when a move is checked.
/// </summary>
internal sealed class OrderQueue
{
    private readonly List<OrderChange> _changes = [];

    public bool IsEmpty => _changes.Count == 0;

    /// <summary>All of them: what the list shows on top of what was read.</summary>
    public IReadOnlyList<OrderChange> All => _changes;

    /// <summary>Those Azure DevOps accepted that no read shows yet.</summary>
    public IEnumerable<OrderChange> Accepted => _changes.Where(o => o.SentAfter is not null);

    /// <summary>What is not yet accepted, in words: <c>the move of User Story 4165</c>; null for nothing. A move whose question is not answered is none.</summary>
    public string? Unsent => _changes.Where(o => o is { SentAfter: null, IsUnanswered: false }).Select(o => o.Name).Distinct().ToList() is { Count: > 0 } names
        ? $"the move of {string.Join(" and ", names)}"
        : null;

    /// <summary>The move further presses still change.</summary>
    public OrderChange? Open => _changes.Find(o => !o.IsSealed);

    /// <summary>The next to send.</summary>
    public OrderChange? Next => _changes.Find(o => o.IsSealed && o.SentAfter is null);

    /// <summary>The first place of item <paramref name="id"/> that waits for its question.</summary>
    public OrderChange? Placement(int id) => _changes.Find(o => o.Id == id && o.IsUnanswered);

    public bool HasUnsent(int id) => _changes.Any(o => o.Id == id && o.SentAfter is null);

    public bool Contains(OrderChange change) => _changes.Contains(change);

    /// <summary>
    /// A press or a drop puts item <paramref name="id"/> at <paramref name="target"/> of the order <paramref name="shown"/>
    /// gives. It changes the open move of the item, or is a new one made with <paramref name="make"/>. Returns that move, or
    /// null when it came to nothing and is gone.
    /// </summary>
    public OrderChange? Press(int id, int target, Func<StoryOrder> shown, Func<StoryOrder, IReadOnlyList<int>, OrderChange> make)
    {
        var order = shown();
        if (Placement(id) is { } placement)
        {
            // Not asked about yet: it is made anew where the item is put now, after the moves made since, which go without it.
            var previous = BacklogOrder.NeighboursOf(BacklogOrder.Moved(order.Ids, id, target), id).PreviousId;
            TakeBack(placement);
            order = shown();
            target = BacklogOrder.PlaceBeside(order.Ids, id, previous, below: true);
        }

        var after = BacklogOrder.Moved(order.Ids, id, target);
        if (Open is not { } open)
        {
            open = make(order, after);
            _changes.Add(open);
        }

        open.After = after;
        if (!open.WasUnplaced && open.To == open.From)
        {
            // Back where this one started; an earlier move of the item stays.
            _changes.Remove(open);
            return null;
        }

        return open;
    }

    /// <summary>
    /// Adds an Undo that is being sent, ahead of the moves that wait. They were made without it, and a press on one of their
    /// items is from now on a move of its own, made on top of it.
    /// </summary>
    public void AddSending(OrderChange undo)
    {
        Seal();
        undo.Ahead = [.. _changes.Where(o => o.SentAfter is null)];
        _changes.Insert(_changes.Count - undo.Ahead.Count, undo);
    }

    public void Seal() => _changes.ForEach(o => o.IsSealed = true);

    /// <summary>
    /// Azure DevOps accepted it: a read numbered above <paramref name="after"/> shows it. The moves an Undo went ahead of are
    /// made again on the order it leaves.
    /// </summary>
    public void Accept(OrderChange change, long after)
    {
        change.SentAfter = after;
        if (change.Ahead.Count > 0 && Later(change) is [var first, ..] later)
        {
            Rework(later, BacklogOrder.Put(first.Before, change.Id, change.To), change.Id);
        }
    }

    /// <summary>
    /// Takes a move back that was not made, with the moves of the same item made after it: they start from where it would have
    /// put it. The later moves of other items are reworked without it, but for those an Undo only went ahead of. False when it
    /// was gone.
    /// </summary>
    public bool TakeBack(OrderChange change)
    {
        var at = _changes.IndexOf(change);
        if (at < 0)
        {
            return false;
        }

        _changes.RemoveAll(o => o.Id == change.Id && o.SentAfter is null && _changes.IndexOf(o) > at);
        var later = Later(change);
        _changes.Remove(change);
        if (change.WasUnplaced)
        {
            // It had no place: it is only left out of what each later move saw.
            later.ForEach(o => Rework([o], [.. o.Before.Where(i => i != change.Id)], change.Id));
            return true;
        }

        var ahead = later.Where(change.Ahead.Contains).ToList();
        var built = later.Except(ahead).ToList();
        if (built.Count > 0)
        {
            Rework(built, ahead.Count > 0 ? ahead[^1].After : BacklogOrder.Put(built[0].Before, change.Id, change.From), change.Id);
        }

        return true;
    }

    // The moves of the same group sent after this one.
    private List<OrderChange> Later(OrderChange change) =>
        [.. _changes.Skip(_changes.IndexOf(change) + 1).Where(o => o.SentAfter is null && o.GroupKey == change.GroupKey)];

    // Makes the moves again one after the other, the first on `before`; one that then changes nothing goes.
    private void Rework(List<OrderChange> moves, IReadOnlyList<int> before, int moved)
    {
        foreach (var move in moves)
        {
            move.Rework(BacklogOrder.WithItemsOf(before, move.Before, moved), moved);
            before = move.After;
            if (!move.WasUnplaced && move.After.SequenceEqual(move.Before))
            {
                _changes.Remove(move);
            }
        }
    }

    /// <summary>Removes and returns the accepted moves that a read numbered <paramref name="applied"/> shows.</summary>
    public IReadOnlyList<OrderChange> TakeShown(long applied)
    {
        var shown = _changes.Where(o => o.SentAfter is { } after && applied > after).ToList();
        _changes.RemoveAll(shown.Contains);
        return shown;
    }

    /// <summary>The lists were leased anew, so their reads are numbered from the start again.</summary>
    public void Restart() => _changes.ForEach(o => o.SentAfter = o.SentAfter is null ? null : 0);
}
