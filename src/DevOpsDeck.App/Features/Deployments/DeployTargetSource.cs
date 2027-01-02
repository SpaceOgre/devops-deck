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

    public async Task<RunDeploys> DeploysOfAsync(ActiveConnection connection, PipelineRunSnapshot run, StagesRunAgain stages, bool readNow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        var profile = connection.Profile;
        if (profile.Targets.Count == 0)
        {
            return new RunDeploys.Read([]);
        }

        using var lease = DeploymentLists.Acquire(connection, sync);
        var lists = lease.Value;
        try
        {
            if (await lists.ReadLatelyAsync(readNow, cancellationToken) is { } problem)
            {
                return new RunDeploys.NotRead(problem);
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

            return new RunDeploys.Read(
                DeployGuards.RerunDeploys(deployRun, stages, lists.Targets, list, profile),
                Unmatched: DeployGuards.UnmatchedStages(deployRun, stages.Again, profile))
            {
                UnmatchedAfter = DeployGuards.UnmatchedStages(deployRun, stages.MayFollow, profile),
            };
        }
        catch (AdoApiException ex)
        {
            return new RunDeploys.NotRead(ex.Message);
        }
    }

    public async Task<Action> RequireSameRunAsync(
        ActiveConnection connection, PipelineRunSnapshot run, StagesRunAgain stages, RunDeploys deploys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        var stage = stages.Again[0];
        DeployRunSnapshot? now;
        try
        {
            now = await LoadDeployments.RunAgainAsync(connection, run.Id, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            throw new ActionNotSentException($"Nothing was sent: the run could not be read again just before: {ex.Message}");
        }

        if (RunAsShown.Change(run, now) is { } changed)
        {
            throw new ActionNotSentException($"Nothing was sent. {changed} Look at it, then start the rerun again.");
        }

        // Those it may reach too: they show as what may go there.
        IReadOnlyList<string> environments = deploys switch
        {
            RunDeploys.Read read => [.. read.Targets.Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase)],
            RunDeploys.NotRead => [.. DeployGuards.TargetsOf(now!, connection.Profile).Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase)],
        };
        var attempt = now!.Stages!.First(s => string.Equals(s.Identifier, stage.RefName, StringComparison.OrdinalIgnoreCase)).Attempt;
        return () =>
        {
            StartedRuns.For(connection).AddRetry(now, stage.RefName, attempt, environments, [.. stages.MayFollow.Select(s => s.RefName)]);
            DeploymentLists.Peek(connection)?.ShowStarted();
        };
    }

    public ITagDeploys TagDeploysOf(ActiveConnection connection) => new TagDeploysReader(connection ?? throw new ArgumentNullException(nameof(connection)), sync);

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

        if (ApprovalTargetRules.WhyNotSame(approval, lists.Targets, lists.Value!, connection.Profile) is { } changed)
        {
            throw new ActionNotSentException(changed);
        }
    }
}
