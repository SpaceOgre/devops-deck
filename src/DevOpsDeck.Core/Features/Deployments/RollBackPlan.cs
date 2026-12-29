using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Roll back: the target's deploy stage, with all its jobs, again on an earlier successful run. Always destructive. On
/// production the environment's name is typed, also when only another target reached deploys to it: one that shares the stage,
/// or one of a stage after it, which Azure DevOps may run again. When the run's stages are not known, every target its
/// pipeline may deploy counts as reached.
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="target">The target.</param>
/// <param name="targets">Every target, with what runs there now: those the rollback may reach are compared again too.</param>
/// <param name="runs">Finds a run read (whether it has finished, and its stages).</param>
/// <param name="run">The run to go back to, one of <see cref="DeploymentActionRules.RollbackRuns"/>; null while none is chosen.</param>
public sealed class RollBackPlan(
    ActiveConnection connection,
    TargetDeployments target,
    IReadOnlyList<TargetDeployments> targets,
    Func<int, DeployRunSnapshot?> runs,
    Deployment? run) : DeploymentPlan(connection, target)
{
    /// <inheritdoc />
    public override string ActionName => "Roll back";

    /// <summary>The run to go back to, or null while none is chosen.</summary>
    public Deployment? Run => run;

    /// <summary>That run as it was read, or null when it was not.</summary>
    public DeployRunSnapshot? RunRead { get; } = run is null ? null : runs(run.RunId);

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
        : DeploymentActionRules.CannotRetry(run.RunId, RunRead, Target.Target.Stage)
            ?? DeploymentActionRules.RollbackCheck(Target).Reason
            ?? (Reached.FirstOrDefault(t => StateOf(t) is null) is { } missing
                ? $"What {DeploymentPresenter.KeyText(missing.Key)} runs now is not known, and the rollback may reach it too."
                : null);

    /// <inheritdoc />
    public override bool IsDestructive => true;

    /// <summary>
    /// The stages of the chosen run after the target's, which Azure DevOps may run again too (it is not known for this
    /// request: see "Quirks found"), each with the targets it deploys; null when they are not known: the run or its stages
    /// were not read, or the target's stage is not one of them.
    /// </summary>
    private IReadOnlyList<(DeployStageSnapshot Stage, IReadOnlyList<DeployTarget> Targets)>? Later
    {
        get
        {
            if (RunRead?.Stages is not { } stages || !stages.Any(s => IsStage(s, Target.Target)))
            {
                return null;
            }

            return
            [
                .. stages
                    .SkipWhile(s => !IsStage(s, Target.Target))
                    .Skip(1)
                    .Select(s => (s, (IReadOnlyList<DeployTarget>)[.. Connection.Profile.Targets.Where(t => IsStage(s, t) && MayDeploy(t))])),
            ];

            static bool IsStage(DeployStageSnapshot stage, DeployTarget target) =>
                string.Equals(stage.Identifier, target.Stage, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The other targets it reaches, or may, once a run is chosen: those that share the stage, and those of the stages after it (not known: every one of the run's pipeline).</summary>
    private IReadOnlyList<DeployTarget> Reached
    {
        get
        {
            if (run is null)
            {
                return [];
            }

            return [.. Sharing.Concat(IsWithoutStages ? [] : Later?.SelectMany(l => l.Targets) ?? Others.Where(MayDeploy)).DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase)];
        }
    }

    // Those the stage takes back for sure; before a run is chosen, every one that shares it.
    private IReadOnlyList<DeployTarget> Sharing =>
        [.. Others.Where(t => Target.SharesStageWith.Contains(t.Key, StringComparer.OrdinalIgnoreCase) && (run is null || MayDeploy(t)))];

    private IEnumerable<DeployTarget> Others =>
        Connection.Profile.Targets.Where(t => !string.Equals(t.Key, Target.Key, StringComparison.OrdinalIgnoreCase));

    // Whether the chosen run can have deployed it; for one that was not read, whether its pipeline can.
    private bool MayDeploy(DeployTarget other) => RunRead is { } read
        ? DeploymentRules.Counts(other, read, Connection.Profile.Deployments)
        : other.Pipelines.Contains(run!.PipelineId);

    private TargetDeployments? StateOf(DeployTarget other) =>
        targets.FirstOrDefault(t => string.Equals(t.Key, other.Key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Production by the target itself and by every other one it reaches, or may.</summary>
    public override TypedNames? Names => TypedNames.For(
        Reached.Select(t => t.Environment).Prepend(Target.Target.Environment).Where(Connection.Profile.IsProduction));

    /// <summary>
    /// The names to type, each by itself, where every roll back that reaches production, or may, asks for them, as
    /// <see cref="QueuedRunPlan.NamesAlways"/> does: an environment that is not known not to be production counts as it. So does a stage after
    /// the target's of which it is not known what it deploys: with no name to type for it, the target's own is typed.
    /// </summary>
    public IReadOnlyList<string> NamesAlways
    {
        get
        {
            if (run is null)
            {
                return [];
            }

            IReadOnlyList<string> names =
                [.. Reached.Select(t => t.Environment).Prepend(Target.Target.Environment).Where(MayBeProduction).Distinct(StringComparer.OrdinalIgnoreCase)];
            return names.Count > 0 || IsAllKnown ? names : [Target.Target.Environment];
        }
    }

    /// <summary>Whether the profile says of each stage after the target's what it deploys.</summary>
    public bool IsAllKnown => IsWithoutStages || run is null
        || Later is { } later && later.All(l => Connection.Profile.Targets.Any(t =>
            t.Pipelines.Contains(run!.PipelineId) && string.Equals(t.Stage, l.Stage.Identifier, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The other targets it takes back, with what runs there now: for sure (they share the stage), or perhaps (a stage after it).</summary>
    public IReadOnlyList<(TargetDeployments Target, bool IsSure)> AlsoReached =>
        [.. Reached.Select(StateOf).OfType<TargetDeployments>().Select(t => (Target: t, IsSure: Sharing.Any(s => string.Equals(s.Key, t.Key, StringComparison.OrdinalIgnoreCase))))];

    /// <summary>
    /// What to look at first, a line each: what is on its way to a target it reaches, which targets share the stage, which stages may run
    /// again after it, and what it does not undo.
    /// </summary>
    public IReadOnlyList<string> Warnings =>
    [
        .. OnTheWay(
            [.. Compared.Select(t => new DeployEnvironment(DeploymentPresenter.KeyText(t.Key), t, Connection.Profile.IsProduction(t.Target.Environment)))],
            "the roll back runs as well"),
        .. ForwardLines,
        .. Warning is { } shared ? [shared] : Array.Empty<string>(),
        .. run is null || IsWithoutStages || Later is [] ? Array.Empty<string>() : [LaterLine],
        NotUndoneLine,
    ];

    // Where what comes back is the higher version, by what each target runs itself: that is not a way back. Only versions say so.
    private IEnumerable<string> ForwardLines =>
        run?.Version is not { } comes ? []
        : from reached in AlsoReached.Prepend((Target, IsSure: true))
          where reached.Target.Current?.Version is { } now && comes > now
          select $"{DeploymentPresenter.KeyText(reached.Target.Key)} runs {reached.Target.Current!.Label}, and {run.Label} is newer: this {(reached.IsSure ? "takes" : "may take")} {reached.Target.Target.Environment} forward, not back.";

    private const string NotUndoneLine = "Database migrations and anything else the deploy did outside its artifacts are not undone.";

    /// <summary>What runs again: <c>deploy_prod of run 9109</c>; null while no run is chosen.</summary>
    public string? RunsAgainText => run is null ? null : $"{SentStage} of run {Number(run.RunId)}";

    /// <inheritdoc />
    public override bool IsOnProduction => Names is not null;

    /// <summary>The target and every other one it reaches, or may.</summary>
    public override IEnumerable<TargetDeployments> Compared => Reached.Select(StateOf).OfType<TargetDeployments>().Prepend(Target);

    private string LaterLine => (run, Later) switch
    {
        (null, _) => "Azure DevOps may run the stages after it again.",
        (_, []) => "That run has no stage after it.",
        (_, { } later) => $"Azure DevOps may run the stages after it again: {WordText.Join([.. later.Select(l => l.Targets.Count == 0
            ? l.Stage.Name
            : $"{l.Stage.Name} ({WordText.Join([.. l.Targets.Select(TargetText)])})")])}. They would go back to that run too.",
        (_, null) => $"Azure DevOps may run the stages after it again, and which those are is not known: {WhyNotKnown}.{(Others.Where(MayDeploy).ToList() is { Count: > 0 } may
            ? $" They may take {WordText.Join([.. may.Select(TargetText)])} back to that run too."
            : string.Empty)}",
    };

    private string WhyNotKnown => RunRead?.Stages is null
        ? $"the stages of run {Number(run!.RunId)} could not be read"
        : $"run {Number(run!.RunId)} shows no stage {SentStage}";

    private string TargetText(DeployTarget other) =>
        $"{DeploymentPresenter.KeyText(other.Key)}{(Connection.Profile.IsProduction(other.Environment) ? ", production" : string.Empty)}";

    /// <inheritdoc />
    public override string? Warning => Sharing is { Count: > 0 } sharing
        ? $"{string.Join(", ", sharing.Select(t => DeploymentPresenter.KeyText(t.Key)))} share{(sharing.Count == 1 ? "s" : string.Empty)} {(IsWithoutStages ? SentStage : $"the stage {SentStage}")}: they go back to what that run deployed too (the profile allows it: rollback: true)."
        : null;

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        ReplacesLine(new DeployEnvironment(Target.Target.Environment, Target, IsProduction), run?.Label ?? "?"),
        IsWithoutStages
            ? "Nothing is rebuilt: the jobs deploy that run's artifacts again."
            : "Nothing is rebuilt: the stage deploys that run's artifacts again.",
        .. ForwardLines,
        NotUndoneLine,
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
        StartedRuns.For(Connection).AddRetry(held, Target.Target.Stage, AttemptBefore, [Target.Target.Environment, .. Sharing.Select(t => t.Environment)]);
    }

    /// <summary>The newest attempt of the stage before this one: a newer one is this one. The last look finds it the same, or nothing is sent.</summary>
    public int AttemptBefore => StageAt is { } at ? RunRead!.Stages![at].Attempt : run!.LatestAttempt;

    /// <summary>Where the stage is among those of the run, which never change their order; null when it is not known.</summary>
    public int? StageAt => RunRead?.Stages is { } stages && stages.ToList().FindIndex(IsOwn) is >= 0 and var at ? at : null;

    private bool IsOwn(DeployStageSnapshot stage) => string.Equals(stage.Identifier, Target.Target.Stage, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The run and its stages once more: finished still, with the same stages in the same order, each at the attempt and with the result that
    /// was shown. A stage that somebody else started again since, or stages that were not known, end it.
    /// </summary>
    internal override async Task<LastLook> LookAtSourceAsync(IDeploymentReads reads, CancellationToken cancellationToken)
    {
        if (run is null)
        {
            return SomethingChanged.Because("no run was picked.");
        }

        var name = $"run {Number(run.RunId)}";
        RunAgain now;
        try
        {
            now = await reads.RunAsync(run.RunId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return SomethingChanged.Because("it was cancelled first.");
        }

        return now switch
        {
            RunNotRead(var problem) => SomethingChanged.Because($"{name} could not be read again just before the send. {problem}"),
            RunGone => SomethingChanged.Because($"Azure DevOps does not have {name} any more."),
            RunAt(var read) => ChangeOf(name, read) is { } change ? SomethingChanged.Because($"{change} Look at it, then start Roll back again.") : new NothingChanged(),
        };
    }

    private string? ChangeOf(string name, DeployRunSnapshot now)
    {
        if (!now.IsCompleted)
        {
            return $"{name} was run again meanwhile, and has not finished.";
        }

        if (RunRead?.Stages is not { } shown || StageAt is null)
        {
            return $"which stages {name} has was not known when this was opened.";
        }

        if (now.Stages is not { } stages || !stages.Select(s => s.Identifier).SequenceEqual(shown.Select(s => s.Identifier), StringComparer.OrdinalIgnoreCase))
        {
            return $"{name} does not have the stages any more that were shown.";
        }

        return shown.Zip(stages).FirstOrDefault(s => s.First.Attempt != s.Second.Attempt || s.First.State != s.Second.State) is { First: not null } other
            ? $"{name} was run again meanwhile: {other.Second.Name} is not as it was shown."
            : null;
    }

    /// <summary>What was started, for the message after it.</summary>
    public string StartedText =>
        $"Rolling back {DeploymentPresenter.KeyText(Target.Key)} to {run!.Label}: {SentStage} of run {Number(run.RunId)} runs again with all its jobs.";
}
