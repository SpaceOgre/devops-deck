using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Moves a work item to another state its type allows: <c>PATCH _apis/wit/workitems/{id}</c> with a JSON Patch that
/// tests <c>/rev</c> and sets <c>/fields/System.State</c>. Shortcut: T moves to the next state in the workflow; the
/// detail pane and the palette offer every allowed state. Direct, except a move to a completed or removed state
/// (<see cref="AsksFirst"/>).
/// </summary>
public static class ChangeWorkItemState
{
    /// <inheritdoc cref="WorkItemStateRules.Check"/>
    public static ActionAvailability Check(WorkItemSnapshot item, IReadOnlyList<WorkItemState> states, string? target) =>
        WorkItemStateRules.Check(item, states, target);

    /// <inheritdoc cref="WorkItemStateRules.AsksFirst"/>
    public static bool AsksFirst(WorkItemState target) => WorkItemStateRules.AsksFirst(target);

    /// <summary>
    /// The state change as an action. A move to a completed or removed state, or from a state the type's states do not name
    /// (no way back is known), shows the dialog as before; every other move is direct: sent at once, and Undo moves the
    /// item back to the state it had, testing the revision Azure DevOps answered with (a change made by someone else in
    /// between is never overwritten; the process may refuse the way back, and the toast then says so). Undo back to a
    /// completed or removed state asks first too.
    /// </summary>
    /// <param name="connection">The active connection.</param>
    /// <param name="item">The work item.</param>
    /// <param name="states">The states its type allows (for the way back).</param>
    /// <param name="target">The state it moves to.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    /// <param name="name">The action's name: <c>next-state</c> (T) or <c>move-to-state</c> (a named state, and Undo).</param>
    public static ActionRequest Create(
        ActiveConnection connection,
        WorkItemSnapshot item,
        IReadOnlyList<WorkItemState> states,
        WorkItemState target,
        Action? refresh,
        string name)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(target);
        var label = item.Name;
        var patch = WorkItemsClient.StatePatch(item.Rev, target.Name);
        var request = WorkItemPatch.Request(connection, item.Id, patch);
        var about = item.About;
        var back = WorkItemStateRules.Named(states, item.State);
        if (AsksFirst(target) || back is null)
        {
            return ActionRequest.ForWrite(
                $"Move {label} to {target.Name}?",
                $"The state changes from {item.State} to {target.Name} in Azure DevOps, for everyone on the team. If someone changed "
                    + $"the work item since it was loaded (revision {item.Rev.ToString(CultureInfo.InvariantCulture)}), nothing changes and you are told.",
                request,
                about,
                $"Move to {target.Name}",
                async ct => await WorkItemUndo.UpdateAsync(connection, item.Id, patch, refresh, ct)) with
            {
                Name = name,
                IsDestructive = target.Category == WorkItemStateCategory.Removed,
                SuccessMessage = $"Moved {label} to {target.Name}.",
                Refresh = refresh,
            };
        }

        var after = item.Rev;
        var done = $"Moved {label} from {item.State} to {target.Name}.";
        return ActionRequest.ForDirectWrite(
            name,
            done,
            request,
            about,
            async ct => after = WorkItemUndo.NewRevision((await WorkItemUndo.UpdateAsync(connection, item.Id, patch, refresh, ct)).Rev, done),
            () => Create(connection, item with { Rev = after, State = target.Name }, states, back, refresh, WorkItemActions.MoveToState)) with
        {
            Refresh = refresh,
        };
    }
}
