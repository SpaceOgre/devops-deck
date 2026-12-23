using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// Where a story stands among the stories of its group: the one before it and the one after, 0 at an end. It is also what
/// the reorder request says (<c>previousId</c>, <c>nextId</c>).
/// </summary>
/// <param name="PreviousId">The story before, or 0 when it is first.</param>
/// <param name="NextId">The story after, or 0 when it is last.</param>
public sealed record StoryNeighbours(int PreviousId, int NextId);

/// <summary>Where a dragged story would land, and where the line that shows it goes.</summary>
/// <param name="StoryId">The dragged story.</param>
/// <param name="TargetStoryId">The story of its group it goes beside.</param>
/// <param name="Below">After that story (the line under the end of its block), else before it.</param>
/// <param name="LineRowId">The row the line is drawn at.</param>
public sealed record StoryDrop(int StoryId, int TargetStoryId, bool Below, int LineRowId);

/// <summary>
/// The rules of rearranging the backlog: a story moves among the stories of its own group (the backlog, or one sprint),
/// never into another, and takes its tasks and bugs with it, so only the stories' order is worked with here. Plain
/// functions.
/// </summary>
public static class BacklogOrder
{
    /// <summary>One place up, one down, and to the top or bottom (Alt+Up, Alt+Down, Alt+Home, Alt+End).</summary>
    public const int Up = -1;

    public const int Down = 1;

    public const int Top = int.MinValue;

    public const int Bottom = int.MaxValue;

    /// <summary>The group that lists story <paramref name="id"/> and its stories' ids in order, or null.</summary>
    public static (string Key, IReadOnlyList<int> Ids)? GroupOf(BacklogList list, DateOnly today, int id)
    {
        foreach (var section in BacklogRules.Group(list, today, null))
        {
            var ids = section.Entries.Where(e => e.Kind == WorkItemRowKind.Story).Select(e => e.Item.Id).ToList();
            if (ids.Contains(id))
            {
                return (section.Key, ids);
            }
        }

        return null;
    }

    /// <summary>The place <paramref name="step"/> gives the story at <paramref name="index"/>; the same at an end.</summary>
    public static int Target(int index, int count, int step) => step switch
    {
        Top => 0,
        Bottom => count - 1,
        _ => Math.Clamp(index + step, 0, count - 1),
    };

    /// <summary><paramref name="ids"/> with <paramref name="id"/> at <paramref name="index"/>.</summary>
    public static IReadOnlyList<int> Moved(IReadOnlyList<int> ids, int id, int index)
    {
        var moved = ids.Where(i => i != id).ToList();
        moved.Insert(Math.Clamp(index, 0, moved.Count), id);
        return moved;
    }

    /// <summary>The neighbours of <paramref name="id"/> in <paramref name="ids"/>, which holds it.</summary>
    public static StoryNeighbours NeighboursOf(IReadOnlyList<int> ids, int id)
    {
        var at = ids.ToList().IndexOf(id);
        return new(at > 0 ? ids[at - 1] : 0, at >= 0 && at + 1 < ids.Count ? ids[at + 1] : 0);
    }

    /// <summary>
    /// Whether <paramref name="id"/> can go back between <paramref name="neighbours"/> in the group <paramref name="ids"/>:
    /// they are still there and still follow each other (the moved story aside), or the one still is at its end.
    /// </summary>
    public static bool CanGoBetween(IReadOnlyList<int> ids, int id, StoryNeighbours neighbours)
    {
        ArgumentNullException.ThrowIfNull(neighbours);
        var others = ids.Where(i => i != id).ToList();
        var previous = neighbours.PreviousId == 0 ? -1 : others.IndexOf(neighbours.PreviousId);
        var next = neighbours.NextId == 0 ? others.Count : others.IndexOf(neighbours.NextId);
        return (neighbours.PreviousId == 0 || previous >= 0) && next >= 0 && next == previous + 1;
    }

    /// <summary>
    /// The stories with <paramref name="id"/> between its new neighbours: after the one before it, else before the one
    /// after it, else where it was.
    /// </summary>
    public static IReadOnlyList<WorkItemSnapshot> Place(IReadOnlyList<WorkItemSnapshot> stories, int id, StoryNeighbours to)
    {
        ArgumentNullException.ThrowIfNull(stories);
        ArgumentNullException.ThrowIfNull(to);
        var list = stories.ToList();
        var at = list.FindIndex(s => s.Id == id);
        if (at < 0)
        {
            return stories;
        }

        var story = list[at];
        list.RemoveAt(at);
        var previous = to.PreviousId == 0 ? -1 : list.FindIndex(s => s.Id == to.PreviousId);
        var next = to.NextId == 0 ? -1 : list.FindIndex(s => s.Id == to.NextId);
        list.Insert(previous >= 0 ? previous + 1 : next >= 0 ? next : at, story);
        return list;
    }

    /// <summary>
    /// The notice of a move: <c>Moved User Story 4165 up 1 place, now 2 of 5.</c>, of its Undo <c>Moved User Story 4165
    /// back, now 4 of 5.</c>
    /// </summary>
    public static string Notice(string name, int from, int to, int count, bool isUndo)
    {
        var now = string.Create(CultureInfo.InvariantCulture, $"now {to + 1} of {count}.");
        if (isUndo)
        {
            return $"Moved {name} back, {now}";
        }

        var places = Math.Abs(to - from);
        var moved = string.Create(CultureInfo.InvariantCulture, $"{(to < from ? "up" : "down")} {places} {(places == 1 ? "place" : "places")}");
        return $"Moved {name} {moved}, {now}";
    }
}
