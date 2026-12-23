using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>A stage identifier seen in a deploy pipeline's runs, and its display name.</summary>
/// <param name="Pipeline">The pipeline (definition) id whose run had it.</param>
/// <param name="Identifier">The stage's identifier (<c>deploy_test</c>): what a deploy target names.</param>
/// <param name="Name">Its display name (<c>Deploy to Test</c>).</param>
public sealed record SeenStage(int Pipeline, string Identifier, string Name);

/// <summary>
/// The stages the deploy targets' runs had, from what the Deployments core last stored (its snapshot,
/// <see cref="LoadDeployments.SourceKey"/>): no request. Azure DevOps documents no read that lists a YAML pipeline's
/// stages without expanding the YAML (a preview run), so the profile editor offers the stages seen in runs the app
/// already read. A pipeline no target names yet, or one with no run read, has none. Public contract for Settings › Team profile.
/// </summary>
public static class DeploymentStagesSeen
{
    /// <summary>
    /// Each stage identifier seen per pipeline (ignoring case, the first spelling kept), in the order the runs had them;
    /// empty when nothing is stored (no targets, or the Deployments page never read).
    /// </summary>
    public static async Task<IReadOnlyList<SeenStage>> ReadAsync(ActiveConnection connection, ISnapshotStore store, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(store);
        var stored = await store.GetAsync(connection.CacheKey, LoadDeployments.SourceKey(connection), DeploymentsJsonContext.Default.DeploymentList, cancellationToken);
        return stored is null ? [] : Of(stored.Value);
    }

    /// <summary>The stages of <paramref name="list"/>'s runs, one per pipeline and identifier.</summary>
    public static IReadOnlyList<SeenStage> Of(DeploymentList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var seen = new List<SeenStage>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in list.Runs)
        {
            foreach (var stage in run.Stages ?? [])
            {
                if (!string.IsNullOrWhiteSpace(stage.Identifier) && keys.Add($"{run.DefinitionId}/{stage.Identifier}"))
                {
                    seen.Add(new SeenStage(run.DefinitionId, stage.Identifier, stage.Name));
                }
            }
        }

        return seen;
    }
}
