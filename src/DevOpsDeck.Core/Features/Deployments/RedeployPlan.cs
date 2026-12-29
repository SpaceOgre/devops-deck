using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>Redeploy: an earlier run's artifacts to the target's environment again, through the profile's redeploy pipeline.</summary>
/// <param name="connection">The connection.</param>
/// <param name="target">The target.</param>
/// <param name="runs">Finds a run read (its parameters and tags).</param>
/// <param name="source">The run to deploy again, one of <see cref="DeploymentActionRules.Sources"/>; null while none is chosen.</param>
/// <param name="parts">The parts of <see cref="DeploymentActionRules.RedeployOf"/>, on or off.</param>
public sealed class RedeployPlan(
    ActiveConnection connection,
    TargetDeployments target,
    Func<int, DeployRunSnapshot?> runs,
    RedeploySource? source,
    IReadOnlyList<(DeployPart Part, bool IsOn)> parts) : QueuedRunPlan(connection, target)
{
    private readonly RedeploySettings _redeploy = DeploymentActionRules.RedeployOf(target.Target, connection.Profile)
        ?? throw new InvalidOperationException("The profile says nothing Redeploy queues for this target.");

    /// <summary>The run deployed again; null while none is chosen.</summary>
    public RedeploySource? Source => source;

    /// <inheritdoc />
    public override string ActionName => "Redeploy";

    /// <inheritdoc />
    public override int Pipeline => _redeploy.Pipeline;

    /// <inheritdoc />
    public override string PipelineText => PipelineName(Pipeline, [Target]);

    private bool AreItsParts => DeploymentActionRules.AreTheParts(_redeploy.Parts ?? [], parts);

    private string Ref => DeploymentActionRules.RedeployRef(Connection.Profile);

    /// <summary>The body sent: the redeploy pipeline at the main branch with the environment, the source run and the parts.</summary>
    public override RunPipelineParameters? Body => source is null || !AreItsParts ? null : PipelinesClient.RunBody(Ref, ParametersOf(source));

    private IReadOnlyList<KeyValuePair<string, string>> ParametersOf(RedeploySource chosen) =>
        DeploymentActionRules.RedeployParameters(_redeploy, Target.Target.Environment, chosen.RunId, parts);

    /// <summary>The target's environment alone.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments => [new DeployEnvironment(Target.Target.Environment, Target, IsProduction)];

    private string SourceRunText => source is null ? "?" : Number(source.RunId);

    /// <inheritdoc />
    public override string Subject => $"{DeploymentPresenter.KeyText(Target.Key)} · {source?.Deployment.Label ?? "?"} from run {SourceRunText}";

    /// <inheritdoc />
    public override string? Problem
    {
        get
        {
            if (source is null)
            {
                return MayBeOlder
                    ? $"Pick the run to deploy again: none is chosen for you, as what {Target.Target.Environment} runs now is {DeploymentPresenter.NotKnownText(Target)}."
                    : "Pick the run to deploy again.";
            }

            if (!AreItsParts)
            {
                return "The parts are not those the profile's redeploy has, so what the run would deploy is not known.";
            }

            if (parts.Count > 0 && !parts.Any(p => p.IsOn))
            {
                return "Choose at least one part to deploy again.";
            }

            var original = runs(source.RunId);
            return parts.Where(p => p.IsOn)
                .Select(p => DeploymentActionRules.PartOffInSource(p.Part, original, original is null ? null : Connection.Profile.Deployments?.DefaultsFor(original.DefinitionId)))
                .FirstOrDefault(p => p is not null)
                ?? DeploymentActionRules.RedeployCheck(Target, Connection.Profile).Reason;
        }
    }

    private bool IsOlderSource => DeploymentActionRules.IsOlderSource(source, Target);

    // What it runs now is not known: any source may be older, and none is chosen at first.
    private bool MayBeOlder => Target.Current is null;

    /// <inheritdoc />
    public override bool IsDestructive => IsOlderSource || MayBeOlder;

    /// <inheritdoc />
    public override TypedNames? Names => TypedNames.For(IsProduction && IsDestructive ? [Target.Target.Environment] : []);

    /// <inheritdoc />
    public override string? Warning
    {
        get
        {
            var lines = new List<string>();
            if (source is not null && IsOlderSource)
            {
                var newest = DeploymentActionRules.Sources(Target)[0];
                lines.Add($"{source.Deployment.Label} (run {Number(source.RunId)}) is not the newest run {(MayBeOlder ? "known to have deployed" : "deployed")} to {Target.Target.Environment}: {newest.Deployment.Label} (run {Number(newest.RunId)}) is. The parts you choose go back to run {Number(source.RunId)}'s.");
            }

            if (source is not null && MayBeOlder)
            {
                lines.Add($"What {Target.Target.Environment} runs now is {DeploymentPresenter.NotKnownText(Target)}: {source.Deployment.Label} may be older.");
            }

            lines.AddRange(QueuedAsWell(Environments));

            if (source is not null && runs(source.RunId) is null)
            {
                lines.Add($"Run {Number(source.RunId)}'s parameters were not read, so whether it built every part chosen is not known: the redeploy pipeline's own first stage checks it.");
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }

    // Another app has other runs behind it, so what it gets is compared by its version.
    /// <inheritdoc />
    protected override IEnumerable<string> LinesOn(IReadOnlyList<DeployEnvironment> places)
    {
        if (source?.Deployment is { } again)
        {
            foreach (var env in places)
            {
                if (env.Target?.Current is not { } now)
                {
                    yield return $"What {env.Environment} runs now is {DeploymentPresenter.NotKnownText(env.Target)}: {again.Label} may be older.";
                    continue;
                }

                var age = DeployGuards.AgeOf(new RunSource(again.Label, again.Version, source.RunId, again.SourceRef, again.Commit), env.Target);
                if (age == RunDeployAge.Older)
                {
                    yield return $"{again.Label} is older than what {env.Environment} runs now ({now.Label}): this takes {env.Environment} back.";
                }
                else if (age == RunDeployAge.Unknown && env.IsProduction)
                {
                    yield return $"{env.Environment} is production. It runs {DeploymentPresenter.NowText(env.Target)}, which {again.Label} replaces. Whether that is older or newer cannot be told.";
                }
            }
        }

        foreach (var line in QueuedAsWell(places))
        {
            yield return line;
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        ReplacesLine(Environments[0], $"{source?.Deployment.Label ?? "?"} (the artifacts of run {SourceRunText})"),
        Target.Waiting.Count > 0
            ? $"Approvals: {Target.Target.Environment} asks for one now on an earlier run; expect the redeploy's stage to ask too. It shows on the Deployments page, under Waiting for you or Waiting for others."
            : $"Approvals: {Target.Target.Environment}'s checks decide whether the redeploy's stage waits for one; the app cannot know in advance.",
        $"Queued at {Ref}: the redeploy pipeline's own YAML; the artifacts come from the source run.",
        RequesterLine,
    ];

    /// <inheritdoc />
    protected override QueuedRun Queued => new(Ref, ParametersOf(source!), $"{source!.Deployment.Label} to {Target.Target.Environment} again");
}
