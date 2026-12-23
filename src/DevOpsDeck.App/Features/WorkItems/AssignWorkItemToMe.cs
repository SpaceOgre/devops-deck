using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Assigns a work item to me: <c>PATCH _apis/wit/workitems/{id}</c> with a JSON Patch that tests <c>/rev</c> and sets
/// <c>/fields/System.AssignedTo</c> to my unique name. Shortcut: M. Direct: sent at
/// once, and Undo gives the item back to whoever had it (by their unique name; <c>remove</c> when nobody had it), testing
/// the revision Azure DevOps answered with, so a change made by someone else in between is never overwritten. When the
/// earlier assignee's unique name is not known (an item cached before it was kept), the app could not give it back, so
/// that assignment asks first, as before.
/// </summary>
public static class AssignWorkItemToMe
{
    public static ActionAvailability Check(WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.IsMine ? ActionAvailability.Unavailable("It is already assigned to you.") : ActionAvailability.Available;
    }

    /// <param name="connection">The active connection.</param>
    /// <param name="item">The work item.</param>
    /// <param name="me">My unique (sign-in) name, as <c>connectionData</c> gives it.</param>
    /// <param name="refresh">What to refresh after it was sent.</param>
    public static ActionRequest Create(ActiveConnection connection, WorkItemSnapshot item, string me, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(item);
        return At(connection, item, item.Rev, me, refresh);
    }

    // Assigns item (as it was before: its assignee is the one Undo gives it back to) to me at revision rev.
    private static ActionRequest At(ActiveConnection connection, WorkItemSnapshot item, int rev, string me, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(me);
        var name = item.Name;
        var patch = WorkItemsClient.AssignPatch(rev, me);
        var request = WorkItemPatch.Request(connection, item.Id, patch);
        var about = item.About;
        if (item.IsAssigned && item.AssignedToUniqueName is null)
        {
            var current = item.AssignedTo ?? "someone the app cannot name";
            // The app could not give it back to them: asked first, as before.
            return ActionRequest.ForWrite(
                $"Assign {name} to yourself?",
                $"The work item is assigned from {current} to you in Azure DevOps. The app does not know {current}'s sign-in "
                    + $"name, so it could not give it back afterwards. If someone changed it since it was loaded (revision "
                    + $"{rev.ToString(CultureInfo.InvariantCulture)}), nothing changes and you are told.",
                request,
                about,
                "Assign to me",
                async ct => await WorkItemUndo.UpdateAsync(connection, item.Id, patch, refresh, ct)) with
            {
                Name = WorkItemActions.AssignToMe.Name,
                SuccessMessage = $"Assigned {name} to you.",
                Refresh = refresh,
            };
        }

        var after = rev;
        var done = item.IsAssigned ? $"Assigned {name} to you (it was {Earlier(item)}'s)." : $"Assigned {name} to you.";
        return ActionRequest.ForDirectWrite(
            WorkItemActions.AssignToMe.Name,
            done,
            request,
            about,
            async ct => after = WorkItemUndo.NewRevision((await WorkItemUndo.UpdateAsync(connection, item.Id, patch, refresh, ct)).Rev, done),
            () => Restore(connection, item, after, me, refresh)) with
        {
            Refresh = refresh,
        };
    }

    // The earlier assignee as the notice names them: the display name, else the sign-in name.
    private static string Earlier(WorkItemSnapshot item) => item.AssignedTo ?? item.AssignedToUniqueName ?? "someone";

    // Undo: gives item back to its earlier assignee (or leaves it unassigned) at revision rev; its own Undo assigns it to
    // me again.
    private static ActionRequest Restore(ActiveConnection connection, WorkItemSnapshot item, int rev, string me, Action? refresh)
    {
        var name = item.Name;
        // Only reached for an item nobody had, or one whose assignee's sign-in name is known (At asks first otherwise).
        var patch = item.AssignedToUniqueName is { } earlier ? WorkItemsClient.AssignPatch(rev, earlier) : WorkItemsClient.UnassignPatch(rev);
        var after = rev;
        var done = item.IsAssigned ? $"Gave {name} back to {Earlier(item)}." : $"Left {name} unassigned again.";
        return ActionRequest.ForDirectWrite(
            WorkItemActions.RestoreAssignee,
            done,
            WorkItemPatch.Request(connection, item.Id, patch),
            item.About,
            async ct => after = WorkItemUndo.NewRevision((await WorkItemUndo.UpdateAsync(connection, item.Id, patch, refresh, ct)).Rev, done),
            () => At(connection, item, after, me, refresh)) with
        {
            Refresh = refresh,
        };
    }
}
