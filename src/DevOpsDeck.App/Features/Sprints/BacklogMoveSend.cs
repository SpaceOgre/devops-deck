using System.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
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

        // The dialog showed the request with the parent as last read.
        if (change.WasUnplaced && parent != change.ParentId)
        {
            throw NotMoved(change, "Its parent changed meanwhile: move it again.");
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
    /// Reads the level's list now and fails, with nothing sent, when <paramref name="change"/> no longer fits it: for a move
    /// whose list is not shown, or was read longer ago than a poll, so that a colleague's later order is not overwritten.
    /// Children are not read. Moves sent before are in what is read.
    /// </summary>
    public static async Task CheckNowAsync(
        ActiveConnection connection, SyncEngine sync, TimeProvider time, string? levelId, OrderChange change, CancellationToken cancellationToken)
    {
        BacklogList now;
        try
        {
            var states = WorkItemStatesCache.For(connection, sync.Store, time);
            var team = TeamReads.For(connection, time);
            now = levelId is null
                ? await LoadBacklog.RunAsync(connection, states, time, cancellationToken, childrenOf: new HashSet<int>(), team: team)
                : await LoadBacklog.RunLevelAsync(connection, states, levelId, withFinished: false, team, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            throw NotSent(change, $"the list could not be read. {ex.Message}");
        }

        if (now.MayHaveMore)
        {
            throw NotSent(change, "the list stopped at its cap, so not every item is known.");
        }

        if (WhyNot(now, SprintPhaseRules.Today(time), [], change) is { } why)
        {
            throw NotSent(change, why);
        }
    }

    /// <summary>Why an Undo is not sent.</summary>
    public const string NeighboursGone = "the items it was between are gone or have moved.";

    /// <summary>Why a move is not sent.</summary>
    public const string ListChanged = "the list has changed since.";

    /// <summary>Why a move is not sent that was made after one that was not made.</summary>
    public static string BuiltOn(string name) => $"it was made after the move of {name}, which was not made.";

    /// <summary>What a move that is not sent says.</summary>
    public static ActionNotSentException NotSent(OrderChange change, string why) =>
        new(change.IsUndo ? $"Undo is not sent: {why}" : $"The move of {change.Name} was not sent: {why}");

    /// <summary>Completes when <paramref name="actions"/> next changes (an action ends, a dialog closes).</summary>
    public static Task ChangeOfAsync(ActionPipeline actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            actions.PropertyChanged -= OnChanged;
            changed.TrySetResult();
        }

        actions.PropertyChanged += OnChanged;
        return changed.Task;
    }

    /// <summary>
    /// Why <paramref name="change"/> is not sent, or null: in the list as last read, with our own <paramref name="accepted"/>
    /// moves made, the neighbours it goes between must still follow each other, and the item must stand where the change
    /// starts from, so that a colleague's later move of the same item is not overwritten. An item that stands where it is
    /// sent to is no reason (nothing changes; the fixtures, which never change, read so after a move). A first place needs an
    /// item that still has none, and any other move one that has.
    /// </summary>
    public static string? WhyNot(BacklogList read, DateOnly today, IEnumerable<OrderChange> accepted, OrderChange change)
    {
        var list = read with { Stories = WithOrder(read.Stories, accepted) };
        if (BacklogOrder.GroupOf(list, today, change.Id) is not { } order || order.Key != change.GroupKey)
        {
            return change.IsUndo ? NeighboursGone : ListChanged;
        }

        if (order.IsUnplaced != change.WasUnplaced)
        {
            return change.WasUnplaced ? $"{change.Name} has been given a place since." : $"{change.Name} has no place in the order now.";
        }

        if (!BacklogOrder.CanGoBetween(order.Ids, change.Id, change.To))
        {
            return change.IsUndo ? NeighboursGone : ListChanged;
        }

        var stands = BacklogOrder.NeighboursOf(order.Ids, change.Id);
        return change.WasUnplaced || stands == change.From || stands == change.To
            ? null
            : $"{change.Name} has been moved since, or an item beside it has.";
    }

    /// <summary>The stories with <paramref name="moves"/> made, one after the other.</summary>
    public static IReadOnlyList<WorkItemSnapshot> WithOrder(IReadOnlyList<WorkItemSnapshot> stories, IEnumerable<OrderChange> moves) =>
        moves.Aggregate(stories, (placed, change) => BacklogOrder.Place(placed, change.Id, change.To));

    private static ActionFailedException NotMoved(OrderChange change, string why) => new($"{change.Name} was not moved. {why}");
}
