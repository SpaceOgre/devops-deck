using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// The merge queue page's own actions, named once: the detail pane's buttons, the palette and <c>--action</c> read them.
/// No key: the selection is a pull request, whose kind's keys are the pull request slice's (home, the side pane), and a
/// key this page alone gave it would be refused everywhere else; both are buttons and palette commands.
/// </summary>
public static class MergeQueueActions
{
    public static ActionDescriptor MakePriority { get; } =
        new("make-priority", "Merge queue: make priority", "Make priority", string.Empty)
        {
            ToolTipLabel = "Add the priority label to the pull request",
            Kind = ActionKind.Direct,
            Icon = "Icon.ChevronUp",
        };

    public static ActionDescriptor RemovePriority { get; } =
        new("remove-priority", "Merge queue: remove priority", "Remove priority", string.Empty)
        {
            ToolTipLabel = "Remove the priority label",
            Kind = ActionKind.Direct,
            Icon = "Icon.ChevronDown",
        };

    /// <summary>Opens the queue run that posted the selected pull request's status (its target address) in the browser.</summary>
    public static ActionDescriptor OpenQueueRun { get; } =
        new("open-queue-run", "Merge queue: open the last queue run", "Last queue run", string.Empty)
        {
            ToolTipLabel = "Open the queue run that posted this status in the browser",
            Icon = "Icon.External",
        };

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [MakePriority, RemovePriority, OpenQueueRun];
}
