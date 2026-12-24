using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// The deploy targets for the Pipelines slice's guards (<see cref="IDeployTargetSource"/>): part of the slice's public
/// contract. What a rerun or an approval deploys is compared with targets read at most <see cref="DeploymentLists.MaxAge"/>
/// ago, at Confirm on production with targets read right then, by a lease held only while they are read.
/// </summary>
public sealed class DeployTargetSource(SyncEngine sync, SettingsStore settings) : IDeployTargetSource
{
    public IApprovalTargetsLease? ApprovalsOf(ActiveConnection connection) => DeploymentApprovalTargets.For(connection, sync, settings);

    public async Task<RunDeploys> DeploysOfAsync(ActiveConnection connection, PipelineRunSnapshot run, bool readNow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        var profile = connection.Profile;
        if (profile.Targets.Count == 0)
        {
            return new RunDeploys([]);
        }

        using var lease = DeploymentLists.Acquire(connection, sync);
        var lists = lease.Value;
        try
        {
            if (await lists.ReadLatelyAsync(readNow, cancellationToken) is { } problem)
            {
                return new RunDeploys([], problem);
            }

            var list = lists.Value!;

            // The run itself, for its parameters (a target's "when") and a redeploy's source: an old run is in no list.
            var deployRun = list.Runs.FirstOrDefault(r => r.Id == run.Id)
                ?? LoadDeployments.Map(await connection.Builds.GetRunAsync(connection.Project, run.Id, cancellationToken));
            if (DeploymentRules.SourceRunOf(deployRun, profile.Deployments?.RedeployFor(deployRun.DefinitionId)) is { } source
                && list.Runs.All(r => r.Id != source) && list.Sources?.Any(s => s.Id == source) != true)
            {
                var build = LoadDeployments.Map(await connection.Builds.GetRunAsync(connection.Project, source, cancellationToken));
                list = list with { Sources = [.. list.Sources ?? [], new SourceRunSnapshot(build.Id, build.DefinitionId, build.SourceBranch, build.Commit)] };
            }

            return new RunDeploys(
                DeployGuards.RerunDeploys(deployRun, run.Stages ?? [], lists.Targets, list, profile),
                Unmatched: DeployGuards.UnmatchedStages(deployRun, run.Stages ?? [], profile));
        }
        catch (AdoApiException ex)
        {
            return new RunDeploys([], ex.Message);
        }
    }

    public async Task<IReadOnlyList<RunDeploy>> DeploysOfTagAsync(
        ActiveConnection connection, IReadOnlyList<Build> started, string tag, string commit, bool readNow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(started);
        var profile = connection.Profile;
        var runs = started.Select(LoadDeployments.Map).ToList();
        if (!runs.Any(r => DeployGuards.TargetsOf(r, profile).Any()))
        {
            return [];
        }

        using var lease = DeploymentLists.Acquire(connection, sync);
        var problem = await lease.Value.ReadLatelyAsync(readNow, cancellationToken);
        return DeployGuards.TagDeploys(runs, tag, commit, problem is null ? lease.Value.Targets : [], profile);
    }

    public async Task RequireSameAsync(ActiveConnection connection, ApprovalSnapshot approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(approval);
        // An approval that no target waited for took the stage's name: what it replaces was said to be not known.
        if (approval.Targets.Count == 0)
        {
            return;
        }

        using var lease = DeploymentLists.Acquire(connection, sync);
        var lists = lease.Value;
        var isProduction = lists.Targets.Any(t => t.Environment?.Production == true && t.Deployments.Any(d => d.HasApproval(approval.Id)));
        if (await lists.ReadLatelyAsync(isProduction, cancellationToken) is { } problem)
        {
            throw new ActionNotSentException($"Nothing was sent: what runs now where it deploys could not be read again: {problem}");
        }

        if (DeploymentRules.ApprovalVerdictOf(lists.Targets, approval.Id) is not { } verdict)
        {
            throw new ActionNotSentException("Nothing was sent: no deploy target waits for this approval any more. It may have been answered.");
        }

        var guard = DeployGuards.ApprovalGuardOf(lists.Targets, approval.Id, lists.Value!, connection.Profile);
        if ((guard is not null && guard != approval.Guard) || (verdict.Newer is not null && verdict.Newer != approval.Newer))
        {
            var now = string.Join(' ', new[] { verdict.Newer?.Warning, guard?.Warning }.OfType<string>()).Replace('\n', ' ');
            throw new ActionNotSentException($"Nothing was sent: what runs where it deploys changed since the dialog opened. {now} Approve again if it is still right.");
        }
    }
}
