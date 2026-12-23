using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The items Move to sprint sent that the list's last read does not show yet: each with the iteration and revision
/// Azure DevOps answered with, kept until a read that started after the move is applied (<see cref="ReadMarks"/>), so
/// a read already under way cannot put the item back, and a second move before the refresh tests the right revision.
/// The Sprints view's team list and the Backlog view each keep one.
/// </summary>
internal sealed class MovedOverlay
{
    private readonly Dictionary<int, (MovedItem Item, long After, ReadMarks? Marks)> _moved = [];

    public bool IsEmpty => _moved.Count == 0;

    /// <summary>Keeps <paramref name="items"/> until a read numbered above <paramref name="marks"/>' reads started so far.</summary>
    public void Add(IReadOnlyList<MovedItem> items, ReadMarks? marks)
    {
        ArgumentNullException.ThrowIfNull(items);
        var after = marks?.Started ?? 0;
        foreach (var item in items)
        {
            _moved[item.Id] = (item, after, marks);
        }
    }

    /// <summary>After a value was applied: drops what a read started after the move has now shown.</summary>
    public void OnApplied(ReadMarks marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        foreach (var id in _moved.Where(m => marks.Applied > m.Value.After).Select(m => m.Key).ToList())
        {
            _moved.Remove(id);
        }
    }

    /// <summary>
    /// The list was leased anew. A new list numbers its reads from the start again, so its first read confirms the moves;
    /// one that something else kept running (the same <paramref name="marks"/>) goes on with its numbers.
    /// </summary>
    public void Restart(ReadMarks marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        foreach (var (id, moved) in _moved.Where(m => !ReferenceEquals(m.Value.Marks, marks)).ToList())
        {
            _moved[id] = (moved.Item, 0, marks);
        }
    }

    /// <summary>The item as the move left it, or as read when it was not moved.</summary>
    public WorkItemSnapshot Apply(WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _moved.TryGetValue(item.Id, out var moved)
            ? item with { IterationPath = moved.Item.IterationPath, Rev = moved.Item.Rev }
            : item;
    }
}
