using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What a tag dialog's tags deploy, by one lease on the deployment lists: taken at the first tag that may deploy something.</summary>
internal sealed class TagDeploysReader(ActiveConnection connection, SyncEngine sync) : ITagDeploys
{
    private ConnectionShared<DeploymentLists>.Lease? _lease;
    private bool _isDisposed;

    public async Task<IReadOnlyList<RunDeploy>> ReadAsync(
        IReadOnlyList<Build> started, bool isAll, string tag, string commit, bool readNow, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        var profile = connection.Profile;
        var targets = DeployGuards.TagTargets([.. started.Select(LoadDeployments.Map)], isAll, profile);
        if (targets.Count == 0)
        {
            return [];
        }

        var lists = (_lease ??= DeploymentLists.Acquire(connection, sync)).Value;
        var problem = await lists.ReadLatelyAsync(readNow, cancellationToken);
        return DeployGuards.TagDeploys(targets, tag, commit, problem is null ? lists.Targets : [], profile);
    }

    public void Dispose()
    {
        _isDisposed = true;
        _lease?.Dispose();
    }
}
