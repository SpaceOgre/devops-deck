using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Redeploy: queues the profile's redeploy pipeline (<c>POST {project}/_apis/pipelines/{redeploy}/runs</c>)
/// with the target's environment, a run of the target's history as the source (a redeploy in the history resolved to the
/// run it deployed again) and the parts ticked. It deploys that run's artifacts again with today's configuration; nothing is
/// rebuilt. A dry run of exactly that body must pass before Confirm enables.
/// </summary>
public static class RedeployTarget
{
    public static ActionAvailability Check(TargetDeployments target, ConnectionProfile profile) => DeploymentActionRules.RedeployCheck(target, profile);

    /// <summary>The dialog for <paramref name="target"/>; <paramref name="runs"/> finds a run read (its parameters and tags), <paramref name="current"/> the connection as it is now.</summary>
    public static ActionRequest Create(
        ActiveConnection connection,
        TargetDeployments target,
        Func<int, DeployRunSnapshot?> runs,
        Func<IItemOpener?> opener,
        Action? refresh,
        Func<ActiveConnection?> current)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(target);
        var form = new RedeployForm(connection, target, runs, opener, current);
        return ActionRequest.ForForm(
            $"Redeploy to {DeploymentPresenter.KeyText(target.Key)}?",
            $"Queues a run of {form.PipelineText} that deploys the chosen run's artifacts to {target.Target.Environment} again, with today's configuration. Nothing is rebuilt, and no other environment changes.",
            form,
            "Redeploy") with
        {
            Refresh = refresh,
            SendingMessage = "Queuing the run…",
        };
    }
}

/// <summary>The Redeploy dialog's choices: the source run (the current one at first) and the parts.</summary>
public sealed class RedeployForm : QueuedRunForm
{
    private readonly RedeploySettings _redeploy;
    private readonly Func<int, DeployRunSnapshot?> _runs;

    public RedeployForm(ActiveConnection connection, TargetDeployments target, Func<int, DeployRunSnapshot?> runs, Func<IItemOpener?> opener, Func<ActiveConnection?>? current = null)
        : base(connection, target, opener, current)
    {
        _redeploy = DeploymentActionRules.RedeployOf(target.Target, connection.Profile)
            ?? throw new InvalidOperationException("The profile says nothing Redeploy queues for this target.");
        _runs = runs ?? throw new ArgumentNullException(nameof(runs));
        PipelineText = PipelineName(_redeploy.Pipeline, [target]);
        var running = target.Current is { } now ? now.RedeployOf ?? now.RunId : (int?)null;
        var options = DeploymentActionRules.Sources(target)
            .Select(s => new FormChoice(
                $"{s.Deployment.Label} · run {Number(s.RunId)}",
                s.RunId == running ? $"now on {target.Target.Environment}" : DeploymentPresenter.DeploymentNote(s.Deployment),
                s,
                Number(s.RunId)))
            .ToList();
        Source = new FormChoiceGroup("source", "Source run", options, running is null ? null : options.FirstOrDefault(o => ((RedeploySource)o.Value).RunId == running) ?? options.FirstOrDefault(), Changed);
        Groups = [Source];
        Parts = [.. (_redeploy.Parts ?? []).Select(p => new FormPart(p, p.Default ?? true, Changed))];
        Changed();
    }

    /// <inheritdoc />
    protected override string ActionName => "Redeploy";

    /// <inheritdoc />
    public override int Pipeline => _redeploy.Pipeline;

    /// <inheritdoc />
    public override string PipelineText { get; }

    public FormChoiceGroup Source { get; }

    private RedeploySource? Chosen => Source.Selected?.Value as RedeploySource;

    /// <summary>The body sent: the redeploy pipeline at the main branch with the environment, the source run and the parts.</summary>
    public override RunPipelineParameters? Body => Chosen is { } source
        ? PipelinesClient.RunBody(
            DeploymentActionRules.RedeployRef(Connection.Profile),
            DeploymentActionRules.RedeployParameters(_redeploy, Target.Target.Environment, source.RunId, [.. Parts.Select(p => (p.Part, p.IsOn))]))
        : null;

    /// <inheritdoc />
    protected override string MissingText => "(pick the source run above)";

    /// <summary>The target's environment alone.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments => [new DeployEnvironment(Target.Target.Environment, Target, IsProduction)];

    /// <inheritdoc />
    public override string Subject => $"{DeploymentPresenter.KeyText(Target.Key)} · {Chosen?.Deployment.Label ?? "?"} from run {(Chosen is { } s ? Number(s.RunId) : "?")}";

    /// <inheritdoc />
    public override string? Problem
    {
        get
        {
            if (Chosen is not { } source)
            {
                return MayBeOlder
                    ? $"Pick the run to deploy again: none is chosen for you, as what {Target.Target.Environment} runs now is {DeploymentPresenter.NotKnownText(Target)}."
                    : "Pick the run to deploy again.";
            }

            if (Parts.Count > 0 && !Parts.Any(p => p.IsOn))
            {
                return "Tick at least one part to deploy again.";
            }

            var original = _runs(source.RunId);
            return Parts.Where(p => p.IsOn)
                .Select(p => DeploymentActionRules.PartOffInSource(p.Part, original, original is null ? null : Connection.Profile.Deployments?.DefaultsFor(original.DefinitionId)))
                .FirstOrDefault(p => p is not null);
        }
    }

    private bool IsOlderSource => DeploymentActionRules.IsOlderSource(Chosen, Target);

    // What it runs now is not known: any source may be older, and none is chosen at first.
    private bool MayBeOlder => Target.Current is null;

    /// <inheritdoc />
    public override bool IsDestructive => IsOlderSource || MayBeOlder;

    /// <inheritdoc />
    public override string? RequiredName => IsProduction && (MayBeOlder || IsOlderSource) ? Target.Target.Environment : null;

    /// <inheritdoc />
    public override string? Warning
    {
        get
        {
            var lines = new List<string>();
            if (IsOlderSource)
            {
                var newest = DeploymentActionRules.Sources(Target)[0];
                lines.Add($"{Chosen!.Deployment.Label} (run {Number(Chosen.RunId)}) is not the newest run {(MayBeOlder ? "known to have deployed" : "deployed")} to {Target.Target.Environment}: {newest.Deployment.Label} (run {Number(newest.RunId)}) is. The parts you tick go back to run {Number(Chosen.RunId)}'s.");
            }

            if (MayBeOlder && Chosen is not null)
            {
                lines.Add($"What {Target.Target.Environment} runs now is {DeploymentPresenter.NotKnownText(Target)}: {Chosen.Deployment.Label} may be older.");
            }

            lines.AddRange(QueuedAsWell);

            if (_runs(Chosen?.RunId ?? 0) is null && Chosen is not null)
            {
                lines.Add($"Run {Number(Chosen.RunId)}'s parameters were not read, so whether it built every part ticked is not known: the redeploy pipeline's own first stage checks it.");
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        $"{Target.Target.Environment}{(IsProduction ? " (production)" : string.Empty)}: {Now(Target)} → {Chosen?.Deployment.Label ?? "?"} (the artifacts of run {(Chosen is { } s ? Number(s.RunId) : "?")})",
        Target.Waiting.Count > 0
            ? $"Approvals: {Target.Target.Environment} asks for one now on an earlier run; expect the redeploy's stage to ask too. It shows on the Deployments page, under Waiting for you or Waiting for others."
            : $"Approvals: {Target.Target.Environment}'s checks decide whether the redeploy's stage waits for one; the app cannot know in advance.",
        $"Queued at {DeploymentActionRules.RedeployRef(Connection.Profile)}: the redeploy pipeline's own YAML; the artifacts come from the source run.",
        RequesterLine,
    ];

    /// <inheritdoc />
    protected override QueuedRun Queued => new(
        DeploymentActionRules.RedeployRef(Connection.Profile),
        DeploymentActionRules.RedeployParameters(_redeploy, Target.Target.Environment, Chosen!.RunId, [.. Parts.Select(p => (p.Part, p.IsOn))]),
        $"{Chosen.Deployment.Label} to {Target.Target.Environment} again");

    private void Changed()
    {
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Subject));
        ChoicesChanged();
    }
}
