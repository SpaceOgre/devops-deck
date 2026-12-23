using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What every list of work items does with its kept one (<see cref="RowSelection{TRow}.Kept"/>): its read, its reason and
/// its sprint's place among the groups.
/// </summary>
public static class KeptWorkItem
{
    private const string NotMine = "No longer assigned to you";
    private const string Moved = "Moved to another sprint";

    /// <summary>
    /// Reads the item by id, one request (its type's states are cached). What it returns shows it through
    /// <paramref name="show"/>, with its parent and its type's states in the list, and says why it left as far as the read
    /// tells: it is no longer mine (<paramref name="mineOnly"/>: the list shows only mine), or it changed sprint.
    /// </summary>
    public static async Task<Func<string?>> ReadAsync(
        LinkedWorkItems links,
        WorkItemRowViewModel row,
        bool mineOnly,
        Func<WorkItemList?> list,
        Action<WorkItemEntry, WorkItemList> show,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(show);
        var read = await links.LoadWithStatesAsync([row.Id], cancellationToken);
        return () =>
        {
            if (read is not [var (item, type)] || list() is not { } known)
            {
                return null;
            }

            var wasMine = row.Snapshot?.IsMine == true || row.KeptReason == NotMine;
            var moved = row.KeptReason == Moved || !string.Equals(item.IterationPath, row.Snapshot?.IterationPath, StringComparison.OrdinalIgnoreCase);
            var parents = row.ParentSnapshot is { } parent ? known.Parents.Where(p => p.Id != parent.Id).Append(parent) : known.Parents;
            var states = type is null ? known.States : known.States.Where(s => !string.Equals(s.Type, type.Type, StringComparison.OrdinalIgnoreCase)).Append(type);
            show(new WorkItemEntry(item, row.Kind), known with { Items = [item], Parents = [.. parents], States = [.. states] });
            return mineOnly && wasMine && !item.IsMine ? NotMine : moved ? Moved : null;
        };
    }

    /// <summary>
    /// <paramref name="sections"/> with the kept row's sprint (<paramref name="sprint"/>, at <paramref name="place"/> among
    /// the groups) when it is no longer one of them, empty but for that row.
    /// </summary>
    public static IReadOnlyList<WorkItemSection> WithSprint(IReadOnlyList<WorkItemSection> sections, SprintInPhase? sprint, int place)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sprint is null || sections.Any(s => s.Sprint.Sprint.Id == sprint.Sprint.Id))
        {
            return sections;
        }

        place = Math.Min(place, sections.Count);
        return [.. sections.Take(place), new WorkItemSection(sprint, []), .. sections.Skip(place)];
    }
}
