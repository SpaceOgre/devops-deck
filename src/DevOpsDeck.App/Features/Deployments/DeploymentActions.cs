using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The deploy target actions, named once: <see cref="DeploymentTargetDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="DeploymentsKeyboard"/>) and the detail pane's buttons read them. The order is the palette's. Deploy, Redeploy
/// and Roll back have no key: each only opens its dialog, and they are reached by the button or the palette, so no single
/// keypress starts anything that deploys (no D, Shift+D or Shift+B).
/// </summary>
public static class DeploymentActions
{
    /// <summary>Deploy…: a version to the environments of a deploy mode (<see cref="DeployToTarget"/>).</summary>
    public static ActionDescriptor Deploy { get; } =
        new("deploy", "Deploy target: deploy…", "Deploy…", string.Empty) { ToolTipLabel = "Deploy a version: opens the dialog, sends nothing yet", Icon = KindIcons.Deployment, Main = 1 };

    /// <summary>Redeploy…: an earlier run's artifacts to this environment again (<see cref="RedeployTarget"/>).</summary>
    public static ActionDescriptor Redeploy { get; } =
        new("redeploy", "Deploy target: redeploy…", "Redeploy…", string.Empty) { ToolTipLabel = "Deploy a run's artifacts again: opens the dialog, sends nothing yet", Icon = "Icon.Refresh", Main = 2 };

    /// <summary>Roll back…: rerun the deploy stage of an earlier run (<see cref="RollBackTarget"/>).</summary>
    public static ActionDescriptor RollBack { get; } =
        new("roll-back", "Deploy target: roll back…", "Roll back…", string.Empty) { ToolTipLabel = "Go back to an earlier run: opens the dialog, sends nothing yet", Icon = "Icon.Undo", Main = 3 };

    /// <summary>O: the current deployment's run in the browser.</summary>
    public static ActionDescriptor Open { get; } =
        new("open", "Deploy target: open the current run in browser", "Open in browser", "O") { ToolTipLabel = "Open the current deployment's run in the browser", Icon = "Icon.External" };

    /// <summary>Ctrl+C: the current deployment's label (<c>v2.7.1</c>), what people say a target has.</summary>
    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Deploy target", "the current deployment's version or label");

    /// <summary>Ctrl+Shift+C: the link to the current deployment's run.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Deploy target", "the current deployment's run");

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Deploy, Redeploy, RollBack, Open, CopyId, CopyLink];
}
