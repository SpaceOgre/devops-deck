namespace DevOpsDeck.App.Features.Sprints;

/// <summary>A place the plan moves stories between: the backlog, a current or coming sprint, or (source only) the latest finished one.</summary>
/// <param name="Key">Its key: <see cref="BacklogRules.BacklogKey"/> or <see cref="BacklogRules.KeyOf"/>.</param>
/// <param name="Name">How it is named: <c>Backlog</c>, <c>Sprint 25</c>.</param>
/// <param name="Path">The iteration path a move there sends.</param>
/// <param name="SprintId">The sprint's id (its order goes to the sprint); null for the backlog.</param>
/// <param name="IsBacklog">Whether it is the backlog.</param>
/// <param name="IsFinished">Whether it is over: stories leave it, none goes in.</param>
public sealed record PlanPlace(string Key, string Name, string Path, Guid? SprintId = null, bool IsBacklog = false, bool IsFinished = false)
{
    /// <summary>How a sentence names it: <c>Sprint 25</c>, <c>the backlog</c>.</summary>
    public string Words => IsBacklog ? "the backlog" : Name;
}

/// <summary>A story as the plan first saw it: what the draft needs to name it when a later read no longer holds it.</summary>
/// <param name="Id">The work item.</param>
/// <param name="Type">Its type.</param>
/// <param name="Title">Its title.</param>
/// <param name="Path">Its iteration path as last read.</param>
/// <param name="Place">The place it is listed in.</param>
/// <param name="Person">Who it is assigned to, or null.</param>
public sealed record PlanStory(int Id, string Type, string Title, string Path, PlanPlace Place, string? Person = null);

/// <summary>One story the user changed: where it came from, where it goes, and whether they placed it.</summary>
/// <param name="Story">The story as it was when the user first changed it (its origin).</param>
/// <param name="Target">Where it goes; the origin's place when only its order changes.</param>
/// <param name="IsPlaced">Whether the user chose its place in the order (only then is an order request sent).</param>
public sealed record PlanItem(PlanStory Story, PlanPlace Target, bool IsPlaced = false)
{
    public int Id => Story.Id;

    /// <summary><c>User Story 4165</c>.</summary>
    public string Name => $"{Story.Type} {Story.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>Whether it leaves its place (else only its order changes).</summary>
    public bool IsMove => !string.Equals(Target.Key, Story.Place.Key, StringComparison.Ordinal);
}

/// <summary>
/// The Plan view's unsent changes, all sprints in one: which stories go where, and the order the user chose. A plain
/// model: nothing here is sent or saved. A story moved back to where it was leaves the draft.
/// </summary>
public sealed class PlanDraft
{
    private readonly List<PlanItem> _items = [];

    // Per place, the order the user saw after placing a story there.
    private readonly Dictionary<string, List<int>> _orders = new(StringComparer.Ordinal);

    /// <summary>Raised after any change.</summary>
    public event EventHandler? Changed;

    private int _held;
    private bool _pending;

    /// <summary>The changed stories, in the order they were first changed.</summary>
    public IReadOnlyList<PlanItem> Items => _items;

    public int Count => _items.Count;

    public bool IsEmpty => _items.Count == 0;

    public PlanItem? Find(int id) => _items.FirstOrDefault(i => i.Id == id);

    /// <summary>
    /// Moves <paramref name="story"/> (as it is listed now) to <paramref name="target"/>, without choosing its place in the
    /// order. Back to where it came from: it leaves the draft. A story someone else moved since it was drafted is rebased
    /// on where it is now: the user has decided again.
    /// </summary>
    public void Move(PlanStory story, PlanPlace target)
    {
        ArgumentNullException.ThrowIfNull(story);
        ArgumentNullException.ThrowIfNull(target);
        if (target.IsFinished)
        {
            return;
        }

        if (Apply(story, target))
        {
            Raise();
        }
    }

    /// <summary>
    /// Puts <paramref name="story"/> at <paramref name="index"/> of <paramref name="target"/>, whose stories are listed now
    /// as <paramref name="shown"/> (which may or may not hold it already).
    /// </summary>
    /// <param name="story">The story.</param>
    /// <param name="target">Where it goes (its own place for a change of order only).</param>
    /// <param name="index">Its place among the others.</param>
    /// <param name="shown">The ids listed there now, in order.</param>
    /// <param name="baseline">The ids of the place with nothing placed by hand, this one included (<see cref="PlanRules.Baseline"/>).</param>
    public void Place(PlanStory story, PlanPlace target, int index, IReadOnlyList<int> shown, IReadOnlyList<int> baseline)
    {
        ArgumentNullException.ThrowIfNull(story);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(baseline);
        if (target.IsFinished)
        {
            return;
        }

        var order = BacklogOrder.Moved(shown, story.Id, index).ToList();
        if (shown.SequenceEqual(order))
        {
            return;
        }

        Apply(story, target);
        _orders[target.Key] = order;
        var item = Find(story.Id) ?? new PlanItem(story, target);
        SetItem(item with { Target = target, IsPlaced = true });

        Settle(target.Key, story.Id, order, baseline);
        Raise();
    }

    // A placed story that stands where it would without being placed needs no order request, and leaves the draft when it
    // does not move either. The one just put is tried first; then the others, which it may have put back too.
    private void Settle(string placeKey, int first, List<int> order, IReadOnlyList<int> baseline)
    {
        bool again;
        do
        {
            again = false;
            foreach (var item in _items.Where(i => i.IsPlaced && i.Target.Key == placeKey).OrderByDescending(i => i.Id == first).ToList())
            {
                SetItem(item with { IsPlaced = false });
                if (!Order(placeKey, baseline).Ids.SequenceEqual(order))
                {
                    SetItem(item);
                    continue;
                }

                if (!item.IsMove)
                {
                    _items.RemoveAll(i => i.Id == item.Id);
                }

                again = true;
            }
        }
        while (again);
    }

    /// <summary>
    /// The places as last read: a sprint renamed or moved keeps its key, so the draft takes its name and path from there.
    /// No change to what is planned, so nothing is raised.
    /// </summary>
    public void Rebase(IReadOnlyList<PlanPlace> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var target = places.FirstOrDefault(p => p.Key == item.Target.Key) ?? item.Target;
            var story = item.Story;
            if (places.FirstOrDefault(p => p.Key == story.Place.Key) is { } origin && origin != story.Place)
            {
                var path = string.Equals(story.Path, story.Place.Path, StringComparison.OrdinalIgnoreCase) ? origin.Path : story.Path;
                story = story with { Place = origin, Path = path };
            }

            if (target != item.Target || story != item.Story)
            {
                _items[i] = item with { Target = target, Story = story };
            }
        }
    }

    /// <summary>Holds <see cref="Changed"/> until disposed, then raises it once: for many changes made together.</summary>
    public IDisposable Batch()
    {
        _held++;
        return new Hold(this);
    }

    private void Raise()
    {
        if (_held > 0)
        {
            _pending = true;
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Hold(PlanDraft draft) : IDisposable
    {
        public void Dispose()
        {
            if (--draft._held == 0 && draft._pending)
            {
                draft._pending = false;
                draft.Raise();
            }
        }
    }

    /// <summary>
    /// Takes out a story there is nothing left to do for (sent, or already there). Unlike <see cref="Remove"/> it stays a
    /// neighbour in the orders, so the stories placed beside it keep their place.
    /// </summary>
    public void Leave(int id)
    {
        if (_items.RemoveAll(i => i.Id == id) > 0)
        {
            Raise();
        }
    }

    /// <summary>Drops one story from the draft, as if it had never been placed: the user takes the change back.</summary>
    public void Remove(int id)
    {
        if (_items.RemoveAll(i => i.Id == id) > 0)
        {
            foreach (var order in _orders.Values)
            {
                order.Remove(id);
            }

            Raise();
        }
    }

    /// <summary>A story that was moved but not placed: it now comes from where it went, and its place is still to be sent.</summary>
    public void Arrived(int id, string path)
    {
        if (Find(id) is { } item)
        {
            SetItem(item with { Story = item.Story with { Place = item.Target, Path = path } });
            Raise();
        }
    }

    public void Clear()
    {
        if (_items.Count == 0 && _orders.Count == 0)
        {
            return;
        }

        _items.Clear();
        _orders.Clear();
        Raise();
    }

    /// <summary>
    /// The stories of a place in the order the draft shows them: <paramref name="members"/> (Azure DevOps's order, with the
    /// stories moving in at the end), with each placed story after the nearest story that was before it and is still
    /// there, else before the nearest one after it. A placed story with neither is at the end and in <c>Lost</c>.
    /// </summary>
    public (IReadOnlyList<int> Ids, IReadOnlySet<int> Lost) Order(string placeKey, IReadOnlyList<int> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        var lost = new HashSet<int>();
        if (!_orders.TryGetValue(placeKey, out var order))
        {
            return (members, lost);
        }

        var placed = order
            .Where(id => members.Contains(id) && Find(id) is { IsPlaced: true } item && item.Target.Key == placeKey)
            .ToList();
        var result = members.Where(id => !placed.Contains(id)).ToList();
        foreach (var id in placed)
        {
            var at = order.IndexOf(id);
            var previous = order.Take(at).LastOrDefault(result.Contains);
            var next = order.Skip(at + 1).FirstOrDefault(result.Contains);
            if (previous != 0)
            {
                result.Insert(result.IndexOf(previous) + 1, id);
            }
            else if (next != 0)
            {
                result.Insert(result.IndexOf(next), id);
            }
            else if (at == 0)
            {
                result.Insert(0, id);
            }
            else
            {
                result.Add(id);
                lost.Add(id);
            }
        }

        return (result, lost);
    }

    // The move itself; true when something changed.
    private bool Apply(PlanStory story, PlanPlace target)
    {
        var item = Find(story.Id);
        if (item is not null && !string.Equals(item.Story.Path, story.Path, StringComparison.OrdinalIgnoreCase))
        {
            // Someone else moved it: from here on it comes from where it is now.
            _items.Remove(item);
            item = null;
        }

        if (item is null)
        {
            if (string.Equals(target.Key, story.Place.Key, StringComparison.Ordinal))
            {
                return false;
            }

            _items.Add(new PlanItem(story, target));
            return true;
        }

        if (string.Equals(item.Target.Key, target.Key, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(target.Key, item.Story.Place.Key, StringComparison.Ordinal))
        {
            _items.Remove(item);
        }
        else
        {
            SetItem(item with { Target = target, IsPlaced = false });
        }

        return true;
    }

    private void SetItem(PlanItem item)
    {
        var at = _items.FindIndex(i => i.Id == item.Id);
        if (at < 0)
        {
            _items.Add(item);
        }
        else
        {
            _items[at] = item;
        }
    }
}
