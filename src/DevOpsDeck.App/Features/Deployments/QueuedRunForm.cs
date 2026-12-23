using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What a <see cref="QueuedRunForm"/> queues, as chosen when it is sent.</summary>
/// <param name="Branch">The ref it is queued at, or <c>default branch</c> when none is sent.</param>
/// <param name="Parameters">The parameters sent.</param>
/// <param name="What">What goes where, for the toast: <c>v2.8.0 to Test, Prod</c>.</param>
/// <param name="Commit">The commit it is queued at, when the request names one.</param>
public sealed record QueuedRun(string Branch, IReadOnlyList<KeyValuePair<string, string>> Parameters, string What, string? Commit = null);

/// <summary>
/// A deployment dialog that queues a run of a pipeline (Deploy, an app's own-pipeline Deploy, Redeploy): its request, its
/// dry run, the send, and the run shown on its targets at once. A form says which pipeline, which body and which
/// environments; how a run is sent, and what a failure means, is here alone.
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

    /// <summary>The action to start again when nothing was sent: <c>Deploy</c>.</summary>
    protected virtual string ActionName => "Deploy";

    /// <summary>The pipeline queued.</summary>
    public abstract int Pipeline { get; }

    /// <summary>The pipeline as the runs read name it: <c>orders-api Deploy</c>, else <c>pipeline 51</c>.</summary>
    public abstract string PipelineText { get; }

    /// <summary>The body sent, by the dry run and the run alike; null while a choice is missing.</summary>
    public abstract RunPipelineParameters? Body { get; }

    /// <summary>The environments the run deploys, with what each runs now.</summary>
    public abstract IReadOnlyList<DeployEnvironment> Environments { get; }

    /// <summary>What stands for the body in the request shown while a choice is missing.</summary>
    protected abstract string MissingText { get; }

    /// <summary>What is queued as chosen now; asked once, just before the send.</summary>
    protected abstract QueuedRun Queued { get; }

    /// <inheritdoc />
    public sealed override IReadOnlyList<WriteRequest> Requests => [RunPipelineRules.Request(Connection, Pipeline, Body, MissingText)];

    /// <inheritdoc />
    public sealed override string DryRunText => "Check (dry run)";

    /// <summary>Enter never sends a run that deploys production.</summary>
    public sealed override bool ConfirmsOnEnter => !Environments.Any(e => e.IsProduction);

    /// <summary>
    /// A line for each environment something waits or runs on already, or may: a run whose stages could not be read is named
    /// too, one that has finished as what it may have deployed (nothing of it is on its way).
    /// </summary>
    protected IEnumerable<string> QueuedAsWell =>
        Environments.SelectMany(e => new[] { AsWell(InFlight(e)), AsWell(NotKnown(e, finished: false)), NotKnown(e, finished: true) is { } line ? $"{line}." : null })
            .OfType<string>();

    /// <summary>
    /// The production environments whose current run is not known: whatever is sent there may put an older version back, also a
    /// ref the profile chose, so the environment's name is typed.
    /// </summary>
    protected IEnumerable<DeployEnvironment> NotKnownOn => Environments.Where(e => e.IsProduction && e.Target?.Current is null);

    /// <summary>The warning for one of <see cref="NotKnownOn"/>.</summary>
    protected static string NotKnownLine(DeployEnvironment environment, string what)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return $"{environment.Environment} is production. What it runs now is {Now(environment.Target)}, so {what} may be older.";
    }

    private static string? AsWell(string? line) => line is null ? null : $"{line}: this run is queued as well.";

    /// <inheritdoc />
    protected sealed override Task DryRunAsync(CancellationToken cancellationToken) =>
        Connection.Pipelines.PreviewRunAsync(Connection.Project, Pipeline, Body!, cancellationToken);

    /// <inheritdoc />
    protected sealed override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        // Taken before anything is awaited: what is sent is what was checked, and what is announced is what was sent.
        var queued = Queued;
        var environments = Environments;
        var body = Body!;

        // The targets first: that read can take half a minute. What a form reads itself (a branch's latest commit) stays the
        // last thing before the send, and the connection is asked again after both.
        RequireSameConnection();
        await RequireSameRunningAsync(environments.Select(e => e.Target), environments.Any(e => e.IsProduction), cancellationToken);
        await BeforeSendAsync(body, cancellationToken);
        RequireSameConnection();
        var run = await SendRunAsync(body, cancellationToken);

        Announce(run, queued, environments);
        SuccessMessage = $"Started {run.Pipeline?.Name ?? PipelineText} run {run.Name ?? Number(run.Id)} (run {Number(run.Id)}): {queued.What}.{OtherCommit(queued, run)}";
        OfferRun(run.Id);
    }

    /// <summary>
    /// The last look before <paramref name="body"/> is sent, for what can have changed since its dry run (the connection and
    /// its profile are held against the dialog's for every form, before and after this). Throws
    /// <see cref="ActionNotSentException"/> to send nothing, with what to do instead.
    /// </summary>
    protected virtual Task BeforeSendAsync(RunPipelineParameters body, CancellationToken cancellationToken) => Task.CompletedTask;

    private void RequireSameConnection()
    {
        if (_current() is not { } now || !ReferenceEquals(now.Http, Connection.Http) || now.ProjectId != Connection.ProjectId
            || !ReferenceEquals(now.Profile, Connection.Profile))
        {
            throw NotSent($"the connection or its profile changed since this dialog opened. Start {ActionName} again.");
        }
    }

    /// <summary>Nothing left the app: the dry run counts no more, and the toast says <paramref name="why"/>.</summary>
    protected ActionNotSentException NotSent(string why)
    {
        RequireDryRunAgain();
        return new ActionNotSentException($"Nothing was sent: {why}");
    }

    // Azure DevOps's answer may name the commit the run builds: one other than the commit sent, or none, is said, never
    // passed over.
    private static string OtherCommit(QueuedRun queued, PipelineRun run) => (queued.Commit, run.SelfVersion) switch
    {
        (null, _) => string.Empty,
        (_, null or "") => " Azure DevOps did not say which commit it builds.",
        ({ } sent, { } built) when !string.Equals(sent, built, StringComparison.OrdinalIgnoreCase) =>
            $" Azure DevOps says it builds {DeployBranch.ShortId(built)}, not the commit checked ({DeployBranch.ShortId(sent)}): look at the run before anyone approves it.",
        _ => string.Empty,
    };

    // A failure is told by what it means: nothing was started (a refusal, a sign-in page), or it may have (SendWriteAsync);
    // so is an answer that names no run.
    private async Task<PipelineRun> SendRunAsync(RunPipelineParameters body, CancellationToken cancellationToken)
    {
        PipelineRun? run = null;
        var unknown = $"It is not known whether {PipelineText} started a run";
        const string look = "Look at the pipeline's runs before sending it again; the dialog needs a new dry run first.";
        await SendWriteAsync(
            async () => run = await Connection.Pipelines.RunAsync(Connection.Project, Pipeline, body, cancellationToken),
            unknown,
            look);
        return run is { Id: > 0 } started ? started : throw MayHaveStarted(unknown, "Azure DevOps accepted it but named no run", look, null);
    }

    // Shows the run on its targets at once, from the answer and the dialog's choices; at the commit the answer says it builds.
    private void Announce(PipelineRun run, QueuedRun queued, IReadOnlyList<DeployEnvironment> environments)
    {
        var sent = new DeployRunSnapshot(
            run.Id,
            Pipeline,
            run.Pipeline?.Name ?? PipelineText,
            run.Name ?? Number(run.Id),
            RunState.Queued,
            queued.Branch,
            queued.Commit is null || string.IsNullOrEmpty(run.SelfVersion) ? queued.Commit : run.SelfVersion,
            null,
            null,
            null,
            [],
            queued.Parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            Connection.UserName ?? "you",
            Connection.UserId?.ToString("D"),
            Connection.UserDescriptor,
            null,
            []);
        StartedRuns.For(Connection).AddRun(sent, [.. environments.Select(e => e.Environment)]);
        DeploymentLists.Peek(Connection)?.ShowStarted();
    }
}
