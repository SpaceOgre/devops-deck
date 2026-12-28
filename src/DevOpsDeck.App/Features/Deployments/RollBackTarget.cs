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

    private Deployment? Chosen => Run.Selected?.Value as Deployment;

    /// <inheritdoc />
    public override IReadOnlyList<WriteRequest> Requests => Chosen is { } run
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

    // The stage the request names (the target's), in words; a pipeline without stages has only its jobs.
    private string SentStage => DeploymentPresenter.IsImplicitStage(Target.Target.Stage) ? "the pipeline's jobs" : Target.Target.Stage;

    /// <inheritdoc />
    public override string Subject => Chosen is { } run
        ? $"{DeploymentPresenter.KeyText(Target.Key)} · back to {run.Label} · {OpenDeployTarget.RunName(run)} (run {Number(run.RunId)}) · {SentStage}"
        : $"{DeploymentPresenter.KeyText(Target.Key)} · no run picked yet";

    /// <inheritdoc />
    public override string? Problem => Chosen is not { } run
        ? "Pick the run to go back to: Roll back has no default."
        : DeploymentActionRules.CannotRetry(_runs(run.RunId));

    /// <inheritdoc />
    public override string NoDryRunNote =>
        "Roll back has no dry run: Azure DevOps offers none for a stage retry. Check the facts above before confirming.";

    /// <inheritdoc />
    public override bool IsDestructive => true;

    /// <summary>
    /// The stages of the chosen run after the target's, which Azure DevOps may run again too (it is not known for this
    /// request: see "Quirks found"), each with the targets it deploys; empty when none is known.
    /// </summary>
    private IReadOnlyList<(DeployStageSnapshot Stage, IReadOnlyList<DeployTarget> Targets)> Later
    {
        get
        {
            if (Chosen is not { } chosen || _runs(chosen.RunId) is not { Stages: { } stages } run)
            {
                return [];
            }

            return
            [
                .. stages
                    .SkipWhile(s => !IsStage(s, Target.Target))
                    .Skip(1)
                    .Select(s => (s, (IReadOnlyList<DeployTarget>)[.. Connection.Profile.Targets.Where(t => IsStage(s, t) && DeploymentRules.Counts(t, run, Connection.Profile.Deployments))])),
            ];

            static bool IsStage(DeployStageSnapshot stage, DeployTarget target) =>
                string.Equals(stage.Identifier, target.Stage, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Production by the target itself and by every stage after it that may run again.
    private TypedNames? Production => TypedNames.For(
        Later.SelectMany(l => l.Targets).Select(t => t.Environment).Prepend(Target.Target.Environment).Where(Connection.Profile.IsProduction));

    private string LaterLine
    {
        get
        {
            var later = Later;
            return later.Count > 0
                ? $"Azure DevOps may run the stages after it again: {WordText.Join([.. later.Select(l => l.Targets.Count == 0
                    ? l.Stage.Name
                    : $"{l.Stage.Name} ({WordText.Join([.. l.Targets.Select(t => $"{DeploymentPresenter.KeyText(t.Key)}{(Connection.Profile.IsProduction(t.Environment) ? ", production" : string.Empty)}")])})")])}. They would go back to that run too."
                : Chosen is { } run && _runs(run.RunId)?.Stages is not null
                    ? "That run has no stage after it."
                    : "Azure DevOps may run the stages after it again.";
        }
    }

    /// <inheritdoc />
    public override bool ConfirmsOnEnter => Production is null;

    /// <inheritdoc />
    public override string? RequiredName => Production?.Text;

    /// <inheritdoc />
    public override string RequiredNameOf => Production?.Of ?? base.RequiredNameOf;

    /// <inheritdoc />
    public override string? Warning => Target.SharesStageWith.Count > 0
        ? $"{string.Join(", ", Target.SharesStageWith.Select(DeploymentPresenter.KeyText))} share{(Target.SharesStageWith.Count == 1 ? "s" : string.Empty)} {(DeploymentPresenter.IsImplicitStage(Target.Target.Stage) ? "the pipeline's jobs" : $"the stage {Target.Target.Stage}")}: they go back to what that run deployed too (the profile allows it: rollback: true)."
        : null;

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        $"{Target.Target.Environment}{(IsProduction ? " (production)" : string.Empty)}: {Now(Target)} → {Chosen?.Label ?? "?"}",
        DeploymentPresenter.IsImplicitStage(Target.Target.Stage)
            ? "Nothing is rebuilt: the jobs deploy that run's artifacts again."
            : "Nothing is rebuilt: the stage deploys that run's artifacts again.",
        "Database migrations and anything else the deploy did outside its artifacts are not undone.",
        .. DeploymentPresenter.IsImplicitStage(Target.Target.Stage) ? Array.Empty<string>() : [LaterLine],
        $"The stage's checks run again: an approval {Target.Target.Environment} asks for is asked for again.",
        RequesterLine,
    ];

    /// <inheritdoc />
    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        var run = Chosen!;
        var held = _runs(run.RunId);
        await RequireSameRunningAsync([Target], Production is not null, cancellationToken);
        await SendWriteAsync(
            () => Connection.Builds.RetryStageAsync(Connection.Project, run.RunId, Target.Target.Stage, allJobs: true, cancellationToken),
            $"It is not known whether the rollback of {DeploymentPresenter.KeyText(Target.Key)} started",
            $"Look at run {Number(run.RunId)} before sending it again.");
        if (held is not null)
        {
            var sharing = Target.SharesStageWith
                .Select(key => Connection.Profile.Targets.FirstOrDefault(t => t.Key == key)?.Environment)
                .OfType<string>();
            StartedRuns.For(Connection).AddRetry(held, Target.Target.Stage, run.LatestAttempt, [Target.Target.Environment, .. sharing]);
            DeploymentLists.Peek(Connection)?.ShowStarted();
        }

        SuccessMessage = $"Rolling back {DeploymentPresenter.KeyText(Target.Key)} to {run.Label}: {SentStage} of run {Number(run.RunId)} runs again with all its jobs.";
        OfferRun(run.RunId);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Subject));
        ChoicesChanged();
    }
}
