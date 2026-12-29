using System.Collections.Frozen;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The one list of the actions sent without a dialog (<see cref="ActionKind.Direct"/>), compiled in: the pipeline refuses a
/// direct request whose name is not here, so a new direct action is a change to this list, made in review. It is
/// allowed only for a write the same person undoes in one step (no run started or cancelled, no
/// merge, no vote, nothing whose way back the app cannot send); what a write sets off by itself (a notification Azure DevOps
/// sent, a history entry) stays, and each action's file says what its Undo cannot restore. <c>DirectActionsTests</c> checks
/// that every direct request built in the source is one of these. <c>restore-assignee</c> and <c>move-to-state</c> have no
/// button of their own: they name Undo of Assign to me and a move to a state the palette names.
/// </summary>
public static class DirectActions
{
    /// <summary>The names, as <c>ActionDescriptor.Name</c> and <c>--action</c> have them.</summary>
    public static FrozenSet<string> Names { get; } = new[]
    {
        // Pull request comments: a like and its removal.
        "like-comment", "remove-like",

        // A reaction on a work item's comment, mine: each is the other's undo.
        "add-reaction", "remove-reaction",

        // A thread's status, a work item's assignee and state (not to a completed or
        // removed state, which stays confirmed), and the merge queue's priority label.
        "resolve-thread", "reactivate-thread",
        "assign-to-me", "restore-assignee",
        "next-state", "move-to-state",
        "make-priority", "remove-priority",

        // A pull request's reviewer flag, mine: Flag and Remove flag (Flag asks first when it would add me as a reviewer).
        "flag", "remove-flag",
        // The Backlog view's step 1: a story moved to another sprint or the backlog when no open child follows it (with
        // open children it asks first); its Undo is the same move back.
        "move-to-sprint",

        // A story's place in the backlog or a sprint: Undo puts it back between the
        // stories it was between, and is named restore-order.
        "move-up", "move-down", "move-top", "move-bottom", "restore-order",

        // Tags on a pull request or a work item: adding a tag that exists and removing
        // one are each other's undo. Creating a tag asks first (create-tag).
        "add-tag", "remove-tag",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is a direct action's name.</summary>
    public static bool IsDirect(string? name) => name is not null && Names.Contains(name);

    /// <summary>
    /// Whether an <c>--action</c> argument (<c>like-comment:9:1</c>: the name, then its own arguments after a colon) starts a
    /// direct action. Outside fixture mode such an argument is refused: an <c>--action</c> never sends a write without Confirm
    /// to a real organisation.
    /// </summary>
    public static bool IsDirectArgument(string? argument)
    {
        if (argument is null)
        {
            return false;
        }

        // state:<name> moves a work item to that state, direct unless it is a completed or removed one: refused as a whole.
        var name = argument.Split(':', 2)[0].Trim();
        return IsDirect(name) || string.Equals(name, StateArgument, StringComparison.OrdinalIgnoreCase);
    }

    // The work item slice's state:<name> argument (WorkItemActions.StatePrefix without its colon).
    private const string StateArgument = "state";
}
