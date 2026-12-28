using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Open in browser, Copy id and Copy link on a deploy target. A target has no page of its own in Azure DevOps, so each
/// acts on its current deployment: the browser opens that run's results page (where its stage shows), the id is its label
/// (<c>v2.7.1</c>, or <c>main @ 1a2b3c4</c>: what people say an environment has) and the link is that run's results page.
/// Without a current deployment they are off with the reason. Nothing is sent to Azure DevOps.
/// </summary>
public static class OpenDeployTarget
{
    public static ActionAvailability Check(TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var what = $"What {DeploymentPresenter.KeyText(target.Key)} runs now is {DeploymentPresenter.NotKnownText(target)}";
        return target.Now switch
        {
            RunsThere => ActionAvailability.Available,
            NotKnownSinceRerun or NotKnownRunUnread => ActionAvailability.Unavailable($"{what}."),
            NotKnownRunsMissed => ActionAvailability.Unavailable($"{what}: later runs were not all read."),
            NoSuccessRead => ActionAvailability.Unavailable($"{what}: no deployment in the runs read succeeded."),
        };
    }

    /// <summary>The results page of <paramref name="deployment"/>'s run: the link Azure DevOps gave, else one built from its id.</summary>
    public static Uri Url(ActiveConnection connection, Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return PipelineRunAddress.Url(connection, deployment.WebUrl, deployment.RunId);
    }

    public static ActionRequest Open(ActiveConnection connection, TargetDeployments target, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(launcher);
        var current = target.Current!;
        return ActionRequest.OpenInBrowser(RunName(current), "the run's results", Url(connection, current), launcher.OpenAsync);
    }

    /// <summary>Opens <paramref name="deployment"/>'s run in the browser (a link's browser gesture).</summary>
    public static ActionRequest OpenRun(ActiveConnection connection, Deployment deployment, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(RunName(deployment), "the run's results", Url(connection, deployment), launcher.OpenAsync);
    }

    public static ActionRequest CopyId(TargetDeployments target, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(clipboard);
        var label = target.Current!.Label;
        return ActionRequest.Copy($"what {DeploymentPresenter.KeyText(target.Key)} has", label, $"Copied {label}", clipboard.SetTextAsync);
    }

    public static ActionRequest CopyLink(ActiveConnection connection, TargetDeployments target, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(clipboard);
        var current = target.Current!;
        return ActionRequest.Copy(
            $"the link to {RunName(current)}", Url(connection, current).AbsoluteUri, $"Copied the link to {RunName(current)}", clipboard.SetTextAsync);
    }

    /// <summary>The run as the app names it: <c>orders-api Deploy 20261209.1</c>.</summary>
    public static string RunName(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return $"{deployment.PipelineName} {deployment.RunName}";
    }
}
