using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Roll back: the target's deploy stage, with all its jobs, again on an earlier successful run. Always destructive. On
/// production the environment's name is typed, also when only a stage after the target's deploys to it: Azure DevOps may run
/// that one again.
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="target">The target.</param>
/// <param name="runs">Finds a run read (whether it has finished, and its stages).</param>
/// <param name="run">The run to go back to, one of <see cref="DeploymentActionRules.RollbackRuns"/>; null while none is chosen.</param>
public sealed class RollBackPlan(ActiveConnection connection, TargetDeployments target, Func<int, DeployRunSnapshot?> runs, Deployment? run)
    : DeploymentPlan(connection, target)
{
    /// <inheritdoc />
    public override string ActionName => "Roll back";

    /// <summary>The run to go back to, or null while none is chosen.</summary>
    public Deployment? Run => run;

    /// <summary>That run as it was read, or null when it was not.</summary>
    public DeployRunSnapshot? RunRead => run is null ? null : runs(run.RunId);

    // The stage the request names (the target's), in words; a pipeline without stages has only its jobs.
    private string SentStage => IsWithoutStages ? "the pipeline's jobs" : Target.Target.Stage;

    private bool IsWithoutStages => DeploymentPresenter.IsImplicitStage(Target.Target.Stage);

    /// <inheritdoc />
    public override string Subject => run is not null
        ? $"{DeploymentPresenter.KeyText(Target.Key)} · back to {run.Label} · {DeploymentPresenter.RunName(run)} (run {Number(run.RunId)}) · {SentStage}"
        : $"{DeploymentPresenter.KeyText(Target.Key)} · no run picked yet";

    /// <inheritdoc />
    public override string? Problem => run is null
        ? "Pick the run to go back to: Roll back has no default."
        : DeploymentActionRules.CannotRetry(RunRead) ?? DeploymentActionRules.RollbackCheck(Target).Reason;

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
            if (RunRead is not { Stages: { } stages } read)
            {
                return [];
            }

            return
            [
                .. stages
                    .SkipWhile(s => !IsStage(s, Target.Target))
                    .Skip(1)
                    .Select(s => (s, (IReadOnlyList<DeployTarget>)[.. Connection.Profile.Targets.Where(t => IsStage(s, t) && DeploymentRules.Counts(t, read, Connection.Profile.Deployments))])),
            ];

            static bool IsStage(DeployStageSnapshot stage, DeployTarget target) =>
                string.Equals(stage.Identifier, target.Stage, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Production by the target itself and by every stage after it that may run again.</summary>
    public override TypedNames? Names => TypedNames.For(
        Later.SelectMany(l => l.Targets).Select(t => t.Environment).Prepend(Target.Target.Environment).Where(Connection.Profile.IsProduction));

    /// <inheritdoc />
    public override bool IsOnProduction => Names is not null;

    /// <summary>The target alone.</summary>
    public override IEnumerable<TargetDeployments> Compared => [Target];

    private string LaterLine
    {
        get
        {
            var later = Later;
            return later.Count > 0
                ? $"Azure DevOps may run the stages after it again: {WordText.Join([.. later.Select(l => l.Targets.Count == 0
                    ? l.Stage.Name
                    : $"{l.Stage.Name} ({WordText.Join([.. l.Targets.Select(t => $"{DeploymentPresenter.KeyText(t.Key)}{(Connection.Profile.IsProduction(t.Environment) ? ", production" : string.Empty)}")])})")])}. They would go back to that run too."
                : RunRead?.Stages is not null
                    ? "That run has no stage after it."
                    : "Azure DevOps may run the stages after it again.";
        }
    }

    /// <inheritdoc />
    public override string? Warning => Target.SharesStageWith.Count > 0
        ? $"{string.Join(", ", Target.SharesStageWith.Select(DeploymentPresenter.KeyText))} share{(Target.SharesStageWith.Count == 1 ? "s" : string.Empty)} {(IsWithoutStages ? SentStage : $"the stage {SentStage}")}: they go back to what that run deployed too (the profile allows it: rollback: true)."
        : null;

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        ReplacesLine(new DeployEnvironment(Target.Target.Environment, Target, IsProduction), run?.Label ?? "?"),
        IsWithoutStages
            ? "Nothing is rebuilt: the jobs deploy that run's artifacts again."
            : "Nothing is rebuilt: the stage deploys that run's artifacts again.",
        "Database migrations and anything else the deploy did outside its artifacts are not undone.",
        .. IsWithoutStages ? Array.Empty<string>() : [LaterLine],
        $"The stage's checks run again: an approval {Target.Target.Environment} asks for is asked for again.",
        RequesterLine,
    ];

    /// <inheritdoc />
    public override string NotKnownText => $"It is not known whether the rollback of {DeploymentPresenter.KeyText(Target.Key)} started";

    /// <inheritdoc />
    public override string LookText => $"Look at run {(run is null ? "?" : Number(run.RunId))} before sending it again.";

    /// <summary>Shows the stage as asked to run again on its targets at once.</summary>
    /// <param name="held">The run as it was read before the send.</param>
    public void Announce(DeployRunSnapshot held)
    {
        ArgumentNullException.ThrowIfNull(held);
        var sharing = Target.SharesStageWith
            .Select(key => Connection.Profile.Targets.FirstOrDefault(t => t.Key == key)?.Environment)
            .OfType<string>();
        StartedRuns.For(Connection).AddRetry(held, Target.Target.Stage, run!.LatestAttempt, [Target.Target.Environment, .. sharing]);
    }

    /// <summary>What was started, for the message after it.</summary>
    public string StartedText =>
        $"Rolling back {DeploymentPresenter.KeyText(Target.Key)} to {run!.Label}: {SentStage} of run {Number(run.RunId)} runs again with all its jobs.";
}
