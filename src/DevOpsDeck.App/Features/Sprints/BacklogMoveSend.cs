using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// What is checked when a move of <see cref="BacklogBoard"/> is sent: that the list still has room for it, and the
/// story's project and parent as they are now.
/// </summary>
internal static class BacklogMoveSend
{
    /// <summary>
    /// Sends <paramref name="change"/> with the parent read now, never the one of the last poll: an old one in the request
    /// could put it back. The same read says which project it is in: another one, or none said, sends nothing. Nor does an
    /// Undo of a story with another parent. Fails with the words for the person.
    /// </summary>
    public static async Task SendAsync(ActiveConnection connection, OrderChange change, CancellationToken cancellationToken)
    {
        int parent;
        try
        {
            var read = await connection.WorkItems.GetBatchAsync([change.Id], [WorkItem.ParentField, WorkItem.TeamProjectField], cancellationToken);
            var story = read.FirstOrDefault(i => i.Id == change.Id) ?? throw NotMoved(change, "It can no longer be read.");
            if (!await connection.WorkItems.IsOwnProjectAsync(story.TeamProject, cancellationToken))
            {
                throw NotMoved(change, WorkItemRules.NotOwnReason(story.TeamProject));
            }

            parent = story.Parent ?? 0;
        }
        catch (AdoApiException ex)
        {
            throw new ActionFailedException($"{change.Name} was not moved. {ex.Message}", ex);
        }

        if (change.IsUndo && parent != change.ParentId)
        {
            throw NotMoved(change, "Its parent changed since it was moved.");
        }

        change.ParentId = parent;
        try
        {
            await ReorderBacklogStory.SendAsync(connection, ReorderBacklogStory.Operation(change), change.IterationId, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            throw new ActionFailedException(ReorderBacklogStory.Failure(change.Name, ex), ex);
        }
    }

    /// <summary>
    /// Whether the story can still go where <paramref name="change"/> says, in the list as last read with
    /// <paramref name="moves"/> made: those before this one, and itself. A later one may stand between its neighbours; a
    /// failed one before it leaves them apart.
    /// </summary>
    public static bool StillFits(BacklogList read, DateOnly today, IEnumerable<OrderChange> moves, OrderChange change)
    {
        var list = read with { Stories = WithOrder(read.Stories, moves) };
        return BacklogOrder.GroupOf(list, today, change.Id) is { } order
            && order.Key == change.GroupKey
            && BacklogOrder.CanGoBetween(order.Ids, change.Id, change.To);
    }

    /// <summary>The stories with <paramref name="moves"/> made, one after the other.</summary>
    public static IReadOnlyList<WorkItemSnapshot> WithOrder(IReadOnlyList<WorkItemSnapshot> stories, IEnumerable<OrderChange> moves) =>
        moves.Aggregate(stories, (placed, change) => BacklogOrder.Place(placed, change.Id, change.To));

    private static ActionFailedException NotMoved(OrderChange change, string why) => new($"{change.Name} was not moved. {why}");
}
