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
    private readonly Func<int, DeployRunSnapshot?> _runs;

    public RedeployForm(ActiveConnection connection, TargetDeployments target, Func<int, DeployRunSnapshot?> runs, Func<IItemOpener?> opener, Func<ActiveConnection?>? current = null)
        : base(connection, target, opener, current)
    {
        var redeploy = DeploymentActionRules.RedeployOf(target.Target, connection.Profile)
            ?? throw new InvalidOperationException("The profile says nothing Redeploy queues for this target.");
        _runs = runs ?? throw new ArgumentNullException(nameof(runs));
        var options = DeploymentActionRules.Sources(target)
            .Select(s => new FormChoice(
                $"{s.Deployment.Label} · run {Number(s.RunId)}",
                DeploymentActionRules.SourceNote(s, target),
                s,
                Number(s.RunId)))
            .ToList();
        var first = DeploymentActionRules.FirstSource(target);
        Source = new FormChoiceGroup("source", "Source run", options, first is null ? null : options.FirstOrDefault(o => ((RedeploySource)o.Value).RunId == first.RunId), Changed);
        Groups = [Source];
        Parts = [.. (redeploy.Parts ?? []).Select(p => new FormPart(p, p.Default ?? true, Changed))];
        Changed();
    }

    public FormChoiceGroup Source { get; }

    /// <inheritdoc />
    public override RedeployPlan Plan => new(Connection, Target, _runs, Source.Selected?.Value as RedeploySource, [.. Parts.Select(p => (p.Part, p.IsOn))]);

    /// <inheritdoc />
    protected override string MissingText => "(pick the source run above)";

    private void Changed()
    {
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Subject));
        ChoicesChanged();
    }
}
