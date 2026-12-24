using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Which pipelines the profile deploys with.</summary>
public static class DeployPipelines
{
    /// <summary>
    /// The pipelines the profile names for deploying: <c>deploy.pipeline</c>, <c>redeploy.pipeline</c>, each
    /// <c>appDeploys</c> entry's pipeline and redeploy pipeline, and every target's <c>pipelines</c>.
    /// </summary>
    public static IReadOnlySet<int> Of(DeploymentSettings? deployments)
    {
        var ids = new HashSet<int>();
        if (deployments is null)
        {
            return ids;
        }

        if (deployments.Deploy is { } deploy)
        {
            ids.Add(deploy.Pipeline);
        }

        if (deployments.Redeploy is { } redeploy)
        {
            ids.Add(redeploy.Pipeline);
        }

        foreach (var app in deployments.AppDeploys ?? [])
        {
            ids.Add(app.Pipeline);
            if (app.Redeploy is { } own)
            {
                ids.Add(own.Pipeline);
            }
        }

        foreach (var target in deployments.Targets ?? [])
        {
            ids.UnionWith(target.Pipelines);
        }

        return ids;
    }
}
