using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// One work item list that some page of a connection holds now, for "which list holds this item, its sprint or its parent":
/// no lease, no request. The backlog is not one of them: an item is never looked up in it.
/// </summary>
/// <param name="List">What was read.</param>
/// <param name="Sprints">Its sprints, with their phase.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="FetchedAt">When it was read, as of this look.</param>
/// <param name="IsMine">Whether it is my list, not the team's.</param>
internal sealed record RunningWorkItems(
    WorkItemList List,
    IReadOnlyList<SprintInPhase> Sprints,
    SyncSource<WorkItemList> Source,
    DateTimeOffset? FetchedAt,
    bool IsMine)
{
    /// <summary>The running lists of <paramref name="connection"/> that hold a value: mine, then the team's.</summary>
    public static List<RunningWorkItems> Of(ActiveConnection connection)
    {
        var running = new List<RunningWorkItems>();
        if (WorkItemLists.Peek(connection) is { Value: { } mine } lists)
        {
            running.Add(new(mine, [.. lists.Sections.Select(s => s.Sprint)], lists.Source, lists.Source.LastUpdated, IsMine: true));
        }

        if (TeamWorkItemLists.Peek(connection) is { Value: { } team } teamLists)
        {
            running.Add(new(team, teamLists.Sprints, teamLists.Source, teamLists.Source.LastUpdated, IsMine: false));
        }

        return running;
    }
}
