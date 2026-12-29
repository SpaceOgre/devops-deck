using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Deploy of an app with its own pipeline (<c>deployments.appDeploys</c>): no mode, version or parts to choose. It queues the
/// pipeline as it is (<see cref="PipelinesClient.PlainRunBody"/>: no ref, no template parameters) and says so. There is no
/// version to compare; what production runs not being known takes its name.
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="target">The target it was started on.</param>
/// <param name="app">The app's entry of the profile.</param>
/// <param name="targets">Every target, with what runs there now.</param>
public sealed class AppDeployPlan(ActiveConnection connection, TargetDeployments target, AppDeploySettings app, IReadOnlyList<TargetDeployments> targets)
    : QueuedRunPlan(connection, target)
{
    /// <inheritdoc />
    public override string PipelineText { get; } = PipelineName(app.Pipeline, targets);

    /// <inheritdoc />
    public override int Pipeline => app.Pipeline;

    /// <summary>The environments a run of the app's pipeline deploys (the entry's, else every one), with what each runs now.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments { get; } = DeploymentActionRules.EnvironmentsOf(app, targets, connection.Profile);

    /// <summary>The body sent: <c>{}</c> (<see cref="PipelinesClient.PlainRunBody"/>).</summary>
    public override RunPipelineParameters Body { get; } = PipelinesClient.PlainRunBody();

    /// <inheritdoc />
    public override string Subject => $"{Target.Target.App} · {PipelineText} as it is · {string.Join(", ", Environments.Select(e => e.Environment))}";

    /// <inheritdoc />
    public override string? Problem => Environments.Count == 0
        ? "The app's own pipeline deploys no environment the profile lists."
        : DeploymentActionRules.DeployCheck(Target, Connection.Profile).Reason;

    /// <inheritdoc />
    public override TypedNames? Names => TypedNames.For(NotKnownOn(Environments).Select(e => e.Environment));

    /// <inheritdoc />
    public override bool IsDestructive => Names is not null;

    /// <inheritdoc />
    public override string? Warning =>
        LinesOn(Environments).ToList() is { Count: > 0 } lines
            ? string.Join("\n", lines)
            : null;

    // The production environments whose current run is not known: whatever is sent there may put an older version back.
    private static IEnumerable<DeployEnvironment> NotKnownOn(IReadOnlyList<DeployEnvironment> places) => places.Where(e => e.IsProduction && e.Target?.Current is null);

    /// <inheritdoc />
    protected override IEnumerable<string> LinesOn(IReadOnlyList<DeployEnvironment> places) =>
        NotKnownOn(places).Select(e => NotKnownLine(e, "what the pipeline's default branch has")).Concat(QueuedAsWell(places));

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts =>
    [
        $"Queues {PipelineText} as it is: no ref, so Azure DevOps runs the pipeline's default branch, and no parameters, so each takes its default. The pipeline decides what it builds and deploys; the app cannot say which version that is.",
        .. Environments.Select(e => ReplacesLine(e, "what the pipeline's default branch has now")),
        "Approvals: each environment's checks decide whether its stage waits for one; the app cannot know in advance. Any approval shows on the Deployments page, under Waiting for you or Waiting for others.",
        RequesterLine,
    ];

    /// <summary>No ref is sent: the pipeline's default branch, whatever that is.</summary>
    protected override QueuedRun Queued =>
        new("default branch", [], $"{Target.Target.App} to {string.Join(", ", Environments.Select(e => e.Environment))}");
}
