using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The work item actions, named once: <see cref="WorkItemDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="WorkItemKeyboard"/>) and the detail pane's buttons read them. Moving to a named state is
/// <c>state:&lt;name&gt;</c> (<see cref="StatePrefix"/>), one palette entry per state the type allows.
/// </summary>
public static class WorkItemActions
{
    /// <summary>The name Undo of Assign to me logs under: giving the item back to its earlier assignee (no button, no key).</summary>
    public const string RestoreAssignee = "restore-assignee";

    /// <summary>The name a move to a named state (and Undo of a state change) logs under.</summary>
    public const string MoveToState = "move-to-state";

    /// <summary>The prefix of the action that moves to a named state: <c>state:Active</c>.</summary>
    public const string StatePrefix = "state:";

    /// <summary>T: the next state in the type's workflow.</summary>
    public static ActionDescriptor NextState { get; } = new("next-state", "Work item: move to the next state", "Next state", "T") { Kind = ActionKind.Direct, Icon = "Icon.ChevronRight", Main = 1 };

    public static ActionDescriptor AssignToMe { get; } = new("assign-to-me", "Work item: assign to me", "Assign to me", "M") { Kind = ActionKind.Direct, Icon = "Icon.Person", Main = 2 };

    /// <summary>
    /// S: moves a requirement-level item (a story) to another current or coming sprint, or to the backlog, through a small
    /// picker of targets. Direct when no open child follows (Undo moves it back); with open children it asks first.
    /// </summary>
    public static ActionDescriptor MoveToSprint { get; } = new("move-to-sprint", "Work item: move to sprint…", "Move to sprint…", "S") { Kind = ActionKind.Direct, Icon = KindIcons.Sprint };

    /// <summary>Opens the tag picker; what it adds is sent by <c>add-tag</c> and <c>create-tag</c>.</summary>
    public static ActionDescriptor Tags { get; } = new("tags", "Work item: add a tag…", "Tag", "Shift+T") { ToolTipLabel = "Add a tag", Kind = ActionKind.Local };

    /// <summary>The palette entry that moves straight to <paramref name="target"/>: <c>Work item: move to Sprint 25</c>, <c>move to the backlog</c>.</summary>
    public static string MoveToTargetTitle(MoveTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return $"Work item: move to {target.Words}";
    }

    public static ActionDescriptor Open { get; } =
        new("open", "Work item: open in browser", "Open in browser", "O") { ToolTipLabel = "Open in the browser", Icon = "Icon.External" };

    /// <summary>N: a new comment in the work item's discussion (shows the Discussion tab first).</summary>
    public static ActionDescriptor NewComment { get; } = new("new-comment", "Work item: comment", "Comment", "N") { Icon = "Icon.CommentAdd", Main = 3 };

    /// <summary>Gives your reaction to a comment (<see cref="AddCommentReaction"/>): a chip or the face's box; <c>add-reaction:&lt;comment&gt;:&lt;kind&gt;</c>.</summary>
    public static ActionDescriptor AddReaction { get; } =
        new("add-reaction", "Work item: react to a comment", "React", string.Empty) { Kind = ActionKind.Direct };

    /// <summary>Takes your reaction back (<see cref="RemoveCommentReaction"/>): <c>remove-reaction:&lt;comment&gt;:&lt;kind&gt;</c>.</summary>
    public static ActionDescriptor RemoveReaction { get; } =
        new("remove-reaction", "Work item: take back a reaction", "Take back", string.Empty) { Kind = ActionKind.Direct };

    /// <summary>Shift+E: the item's fields and texts in one form, saved together after a review.</summary>
    public static ActionDescriptor Edit { get; } = new("edit", "Work item: edit…", "Edit…", "Shift+E") { ToolTipLabel = "Edit", Icon = "Icon.Draft" };

    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Work item", "the work item's id");

    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Work item", "the work item's");

    /// <summary>The palette entry that moves to <paramref name="state"/>.</summary>
    public static string MoveToTitle(string state) => $"Work item: move to {state}";
}
