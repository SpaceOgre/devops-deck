using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Roll back: reruns the target's deploy stage, with all its jobs, on an earlier successful run of its history
/// (<c>PATCH {project}/_apis/build/builds/{run}/stages/{stage}</c> with <c>{ "state": "retry", "forceRetryAllJobs": true,
/// "retryDependencies": false }</c>). Nothing is rebuilt. Refused where the profile does not allow it (a stage
/// shared with another target, or <c>rollback: false</c>). Always a danger action; it has no default run and no dry run
/// (Azure DevOps offers none for a stage retry). On production the environment's name must be typed, also when only a stage
/// after the target's deploys to it: Azure DevOps may run that one again.
/// </summary>
public static class RollBackTarget
{
    public static ActionAvailability Check(TargetDeployments target) => DeploymentActionRules.RollbackCheck(target);

    /// <summary>The dialog for <paramref name="target"/>; <paramref name="runs"/> finds a run read (whether it has finished).</summary>
    public static ActionRequest Create(
        ActiveConnection connection,
        TargetDeployments target,
        Func<int, DeployRunSnapshot?> runs,
        Func<IItemOpener?> opener,
        Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(target);
        var form = new RollBackForm(connection, target, runs, opener);
        return ActionRequest.ForForm(
            $"Roll back {DeploymentPresenter.KeyText(target.Key)}?",
            $"Reruns {(DeploymentPresenter.IsImplicitStage(target.Target.Stage) ? "the pipeline's jobs" : $"{target.Target.Stage}, with all its jobs,")} on the earlier run you pick: {target.Target.Environment} gets that run's artifacts again. Nothing is rebuilt.",
            form,
            "Roll back") with
        {
            Refresh = refresh,
            SendingMessage = DeploymentPresenter.IsImplicitStage(target.Target.Stage) ? "Asking Azure DevOps to rerun the jobs…" : "Asking Azure DevOps to rerun the stage…",
        };
    }
}

/// <summary>The Roll back dialog's choice: the earlier run to go back to (none at first).</summary>
public sealed class RollBackForm : DeploymentForm
{
    private readonly Func<int, DeployRunSnapshot?> _runs;

    public RollBackForm(ActiveConnection connection, TargetDeployments target, Func<int, DeployRunSnapshot?> runs, Func<IItemOpener?> opener)
        : base(connection, target, opener)
    {
        _runs = runs ?? throw new ArgumentNullException(nameof(runs));
        var options = DeploymentActionRules.RollbackRuns(target)
            .Select(d => new FormChoice($"{d.Label} · run {Number(d.RunId)}", DeploymentPresenter.DeploymentNote(d), d, Number(d.RunId)))
            .ToList();
        Run = new FormChoiceGroup("run", "Run to go back to", options, null, Changed);
        Groups = [Run];
        Changed();
    }

    public FormChoiceGroup Run { get; }

    /// <inheritdoc />
    public override RollBackPlan Plan => new(Connection, Target, _runs, Run.Selected?.Value as Deployment);

    /// <inheritdoc />
    public override IReadOnlyList<WriteRequest> Requests => Plan.Run is { } run
        ?
        [
            WriteRequest.Json(
                Connection.Http,
                "PATCH",
                BuildClient.StagePath(Connection.Project, run.RunId, Target.Target.Stage),
                BuildClient.RetryStage(allJobs: true),
                AdoJsonContext.Default.UpdateStageParameters),
        ]
        : [new WriteRequest("PATCH", Connection.Http.BuildUri(BuildClient.BuildsPath(Connection.Project)), "(pick the run above: the request names it, then its stage)")];

    /// <inheritdoc />
    public override string NoDryRunNote =>
        "Roll back has no dry run: Azure DevOps offers none for a stage retry. Check the facts above before confirming.";

    /// <inheritdoc />
    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        var plan = Plan;
        var run = plan.Run!;
        var held = plan.RunRead;

        // The connection is not compared here: the dialog is not told of another one.
        await LookAgainAsync(plan, () => Connection, _ => Task.FromResult<LastLook>(new NothingChanged()), cancellationToken);
        await SendWriteAsync(plan, () => Connection.Builds.RetryStageAsync(Connection.Project, run.RunId, Target.Target.Stage, allJobs: true, cancellationToken));
        if (held is not null)
        {
            plan.Announce(held);
            DeploymentLists.Peek(Connection)?.ShowStarted();
        }

        SuccessMessage = plan.StartedText;
        OfferRun(run.RunId);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Subject));
        ChoicesChanged();
    }
}
