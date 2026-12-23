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
    /// <summary>Whether <paramref name="item"/> can move to <paramref name="target"/>.</summary>
    public static ActionAvailability Check(WorkItemSnapshot item, IReadOnlyList<WorkItemState> states, string? target)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(states);
        if (states.Count == 0)
        {
            return ActionAvailability.Unavailable($"The states of {item.Type} are not loaded yet.");
        }

        if (target is null)
        {
            return ActionAvailability.Unavailable($"{item.State} is the last state of {item.Type}.");
        }

        if (string.Equals(target, item.State, StringComparison.OrdinalIgnoreCase))
        {
            return ActionAvailability.Unavailable($"It is already {item.State}.");
        }

        return states.Any(s => string.Equals(s.Name, target, StringComparison.OrdinalIgnoreCase))
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"{item.Type} has no state {target}.");
    }

    /// <summary>
    /// Whether a move to <paramref name="target"/> asks first: a completed state (Closed, Done) or a removed one, and a
    /// state whose category the app does not know (it could be either). Only a move to a
    /// proposed, in-progress or resolved state is direct.
    /// </summary>
    public static bool AsksFirst(WorkItemState target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Category is not (WorkItemStateCategory.Proposed or WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved);
    }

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
        var back = states.FirstOrDefault(s => string.Equals(s.Name, item.State, StringComparison.OrdinalIgnoreCase));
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
