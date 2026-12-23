namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The moves of a <see cref="BacklogBoard"/>, in the order they were made, each until a read shows it. Every move was made on
/// top of the ones before it. When one of those is taken back, the later ones not sent yet are reworked as if it had never been
/// made (<see cref="TakeBack"/>): from the orders the moves themselves kept, never from a list read since, so that what
/// someone else changed is still found when a move is checked.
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

    public void Add(OrderChange change) => _changes.Add(change);

    /// <summary>Adds an Undo that is being sent: ahead of the moves that wait, which are sent after it.</summary>
    public void AddSending(OrderChange change) =>
        _changes.Insert(_changes.FindIndex(o => o.SentAfter is null) is var at and >= 0 ? at : _changes.Count, change);

    public void Seal() => _changes.ForEach(o => o.IsSealed = true);

    /// <summary>
    /// Takes a move back that was not made, with the later moves of the same item: they start from where it would have put it.
    /// The later moves of other items are reworked without it; one that then changes nothing goes too. False when it was gone.
    /// </summary>
    public bool TakeBack(OrderChange change)
    {
        var at = _changes.IndexOf(change);
        if (at < 0)
        {
            return false;
        }

        _changes.RemoveAt(at);
        _changes.RemoveAll(o => o.Id == change.Id && o.SentAfter is null);
        var before = change.Before;
        foreach (var later in _changes.Skip(at).Where(o => o.SentAfter is null && o.GroupKey == change.GroupKey).ToList())
        {
            // An item that had no place is only left out of what the later move saw. One that had is back in its place, which
            // the later moves may have changed around it: they are made again on the order it was moved in.
            if (!later.Rework(change.WasUnplaced ? [.. later.Before.Where(i => i != change.Id)] : before, change))
            {
                continue;
            }

            before = later.After;
            if (!later.WasUnplaced && later.After.SequenceEqual(later.Before))
            {
                _changes.Remove(later);
            }
        }

        return true;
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
