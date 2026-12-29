using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// A deployment dialog that queues a run of a pipeline (Deploy, an app's own-pipeline Deploy, Redeploy): its request, its
/// dry run, the send, and the run shown on its targets at once. What it queues and says is its <see cref="QueuedRunPlan"/>'s;
/// how a run is sent is here alone.
/// </summary>
/// <param name="connection">The connection the dialog was opened with.</param>
/// <param name="target">The target it was opened on.</param>
/// <param name="opener">Opens the started run beside.</param>
/// <param name="current">The connection as it is now (a profile applied meanwhile replaces it): a run is sent only while it still
/// is <paramref name="connection"/>. Null: it never changes.</param>
public abstract class QueuedRunForm(ActiveConnection connection, TargetDeployments target, Func<IItemOpener?> opener, Func<ActiveConnection?>? current)
    : DeploymentForm(connection, target, opener)
{
    private readonly Func<ActiveConnection?> _current = current ?? (() => connection);

    /// <inheritdoc />
    public abstract override QueuedRunPlan Plan { get; }

    /// <summary>The pipeline queued.</summary>
    public int Pipeline => Plan.Pipeline;

    /// <summary>The pipeline as the runs read name it: <c>orders-api Deploy</c>, else <c>pipeline 51</c>.</summary>
    public string PipelineText => Plan.PipelineText;

    /// <summary>The body sent, by the dry run and the run alike; null while a choice is missing.</summary>
    public RunPipelineParameters? Body => Plan.Body;

    /// <summary>The environments the run deploys, with what each runs now.</summary>
    public IReadOnlyList<DeployEnvironment> Environments => Plan.Environments;

    /// <summary>What stands for the body in the request shown while a choice is missing.</summary>
    protected abstract string MissingText { get; }

    /// <inheritdoc />
    public sealed override IReadOnlyList<WriteRequest> Requests => [RunPipelineRules.Request(Connection, Pipeline, Body, MissingText)];

    /// <inheritdoc />
    public sealed override string DryRunText => "Check (dry run)";

    /// <inheritdoc />
    protected sealed override Task DryRunAsync(CancellationToken cancellationToken)
    {
        var plan = Plan;
        return Connection.Pipelines.PreviewRunAsync(Connection.Project, plan.Pipeline, plan.Body!, cancellationToken);
    }

    /// <inheritdoc />
    protected sealed override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        // Taken before anything is awaited: what is sent is what was checked, and what is announced is what was sent.
        var plan = Plan;
        var body = plan.Body!;
        await LookAgainAsync(plan, _current, cancellationToken);
        var started = await SendRunAsync(plan, body, cancellationToken);

        plan.Announce(started);
        DeploymentLists.Peek(Connection)?.ShowStarted();
        SuccessMessage = plan.StartedText(started);
        OfferRun(started.Run.Id);
    }

    private async Task<RunStarted> SendRunAsync(QueuedRunPlan plan, RunPipelineParameters body, CancellationToken cancellationToken)
    {
        PipelineRun? answer = null;
        await SendWriteAsync(plan, async () => answer = await Connection.Pipelines.RunAsync(Connection.Project, plan.Pipeline, body, cancellationToken));
        return RunAnswer.Of(answer, plan) switch
        {
            RunStarted started => started,
            MayHaveStarted unclear => throw Unclear(unclear, null),
        };
    }
}
