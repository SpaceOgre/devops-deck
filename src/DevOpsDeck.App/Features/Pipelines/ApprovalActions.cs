using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The deploy approval actions, named once: <see cref="ApprovalDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="ApprovalKeyboard"/>) and the detail pane's buttons read them. The order is the palette's. A and X match
/// the pull request vote keys (approve, reject); the keys only clash across kinds, never within one.
/// </summary>
public static class ApprovalActions
{
    /// <summary>A: approves the deployment, with an optional comment.</summary>
    public static ActionDescriptor Approve { get; } =
        new("approve-deployment", "Deploy approval: approve", "Approve", "A") { ToolTipLabel = "Approve the deployment", Icon = "Icon.Check", Main = 1 };

    /// <summary>X: rejects the deployment, with an optional comment (a danger action).</summary>
    public static ActionDescriptor Reject { get; } =
        new("reject-deployment", "Deploy approval: reject", "Reject", "X") { ToolTipLabel = "Reject the deployment: the stage fails", Icon = "Icon.Failed", Main = 2 };

    /// <summary>O: opens the run waiting in the browser.</summary>
    public static ActionDescriptor Open { get; } =
        new("open", "Deploy approval: open the run in browser", "Open in browser", "O") { ToolTipLabel = "Open the run in the browser", Icon = "Icon.External", Main = 3 };

    /// <summary>Copies the waiting run's build id (an approval's own id is a GUID nobody writes).</summary>
    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Deploy approval", "the run's build id");

    /// <summary>Copies the link to the waiting run.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Deploy approval", "the run's results");

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Approve, Reject, Open, CopyId, CopyLink];
}
