using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What a <see cref="QueuedRunPlan"/> queues.</summary>
/// <param name="Branch">The ref it is queued at, or <c>default branch</c> when none is sent.</param>
/// <param name="Parameters">The parameters sent.</param>
/// <param name="What">What goes where, for the message after it: <c>v2.8.0 to Test, Prod</c>.</param>
/// <param name="Commit">The commit it is queued at, when the request names one.</param>
public sealed record QueuedRun(string Branch, IReadOnlyList<KeyValuePair<string, string>> Parameters, string What, string? Commit = null);

/// <summary>
/// A deployment that queues a run of a pipeline (Deploy, an app's own-pipeline Deploy, Redeploy): its body, what its answer
/// means, and the run shown on its targets at once.
/// </summary>
public abstract class QueuedRunPlan(ActiveConnection connection, TargetDeployments target) : DeploymentPlan(connection, target)
{
    /// <inheritdoc />
    public override string ActionName => "Deploy";

    /// <summary>The pipeline queued.</summary>
    public abstract int Pipeline { get; }

    /// <summary>The pipeline as the runs read name it: <c>orders-api Deploy</c>, else <c>pipeline 51</c>.</summary>
    public abstract string PipelineText { get; }

    /// <summary>
    /// The body sent, by the dry run and the run alike; null while a choice is missing or is not one that is offered. It can be
    /// there beside a <see cref="DeploymentPlan.Problem"/> (no part ticked), to be shown: it is not sent then.
    /// </summary>
    public abstract RunPipelineParameters? Body { get; }

    /// <summary>The environments the run deploys, in promotion order, with what each runs now.</summary>
    public abstract IReadOnlyList<DeployEnvironment> Environments { get; }

    /// <summary>What is queued; only for a plan with a <see cref="Body"/>.</summary>
    protected abstract QueuedRun Queued { get; }

    /// <inheritdoc />
    public sealed override bool IsOnProduction => Environments.Any(e => e.IsProduction);

    /// <inheritdoc />
    public sealed override IEnumerable<TargetDeployments> Compared => Environments.Select(e => e.Target).OfType<TargetDeployments>();

    /// <summary>
    /// The names to type, each by itself, where every deployment to production asks for them, whatever it puts there: a rule stricter than
    /// <see cref="DeploymentPlan.Names"/>, for an app where a finger slips more easily. An environment the profile does not list
    /// counts as production, and so does every one of a profile that marks none: which it is, is not known then.
    /// </summary>
    /// <param name="others">The other apps' targets it deploys (<see cref="OtherTargets"/>): theirs are typed too.</param>
    public IReadOnlyList<string> NamesAlways(IReadOnlyList<TargetDeployments> others) =>
        [.. Environments.Select(e => e.Environment).Concat(others.Select(o => o.Target.Environment)).Where(MayBeProduction).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Whether an environment is production, or is not known not to be.</summary>
    public bool MayBeProduction(string environment) =>
        Connection.Profile.IsProduction(environment) || Connection.Profile.Environment(environment) is null || !Connection.Profile.EnvironmentList.Any(e => e.Production);

    /// <summary>
    /// What <see cref="DeploymentPlan.Warning"/> says of the app's own environments, for the other apps' targets the run deploys too
    /// (<see cref="OtherTargets"/>): older than what runs there, not to be compared, on its way already. A line each.
    /// </summary>
    public IReadOnlyList<string> WarningsFor(IReadOnlyList<TargetDeployments> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        return [.. LinesOn([.. others.Select(o => new DeployEnvironment($"{o.Target.App} on {o.Target.Environment}", o, Connection.Profile.IsProduction(o.Target.Environment)))])];
    }

    /// <summary>What to look at on these, each named by its <see cref="DeployEnvironment.Environment"/>.</summary>
    protected abstract IEnumerable<string> LinesOn(IReadOnlyList<DeployEnvironment> places);

    /// <summary>
    /// What else the profile says this run deploys, beside <see cref="Environments"/>: the other apps' targets of its pipeline there
    /// whose conditions its parameters meet, or may meet. None without a <see cref="Body"/>.
    /// </summary>
    /// <param name="targets">Every target, with what runs there now.</param>
    public IReadOnlyList<TargetDeployments> OtherTargets(IReadOnlyList<TargetDeployments> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (Body is not { } body)
        {
            return [];
        }

        var sent = body.TemplateParameters ?? new Dictionary<string, string>();
        return
        [
            .. targets.Where(t => t.Target.Pipelines.Contains(Pipeline)
                && Environments.Any(e => string.Equals(e.Environment, t.Target.Environment, StringComparison.OrdinalIgnoreCase))
                && Compared.All(c => !string.Equals(c.Key, t.Key, StringComparison.OrdinalIgnoreCase))
                && DeploymentRules.MayMeetWhen(t.Target.When, sent, Connection.Profile.Deployments?.DefaultsFor(Pipeline))),
        ];
    }

    /// <inheritdoc />
    public sealed override string NotKnownText => $"It is not known whether {PipelineText} started a run";

    /// <inheritdoc />
    public sealed override string LookText => "Look at the pipeline's runs before you send it again; it needs a new dry run first.";

    /// <summary>
    /// Shows <paramref name="started"/> on its targets at once, from Azure DevOps's answer and what was chosen; at the commit the
    /// answer says it builds.
    /// </summary>
    public void Announce(RunStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        var run = started.Run;
        var queued = Queued;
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
        StartedRuns.For(Connection).AddRun(sent, [.. Environments.Select(e => e.Environment)]);
    }

    /// <summary>What was started, for the message after it, and that it builds another commit than the one sent.</summary>
    public string StartedText(RunStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        var run = started.Run;
        var queued = Queued;
        return $"Started {run.Pipeline?.Name ?? PipelineText} run {run.Name ?? Number(run.Id)} (run {Number(run.Id)}): {queued.What}.{OtherCommit(queued, run)}";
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

    /// <summary>
    /// A line for each environment something waits or runs on already, or may: a run whose stages could not be read is named
    /// too, one that has finished as what it may have deployed (nothing of it is on its way).
    /// </summary>
    protected static IEnumerable<string> QueuedAsWell(IReadOnlyList<DeployEnvironment> places) =>
        places.SelectMany(e => new[] { AsWell(InFlight(e)), AsWell(NotKnown(e, finished: false)), NotKnown(e, finished: true) is { } line ? $"{line}." : null })
            .OfType<string>();

    /// <summary>The warning for a production environment whose current run is not known: whatever is sent there may put an older version back.</summary>
    protected static string NotKnownLine(DeployEnvironment environment, string what)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return $"{environment.Environment} is production. What it runs now is {DeploymentPresenter.NowText(environment.Target)}, so {what} may be older.";
    }

    /// <summary>The pipeline's name as the runs read name it, else <c>pipeline 51</c>.</summary>
    protected static string PipelineName(int pipeline, IEnumerable<TargetDeployments> targets) =>
        targets.SelectMany(t => t.Deployments).FirstOrDefault(d => d.PipelineId == pipeline)?.PipelineName
            ?? $"pipeline {Number(pipeline)}";

    private static string? AsWell(string? line) => line is null ? null : $"{line}: this run is queued as well.";

    // What waits or runs on an environment already, in a sentence's start: "Test has v2.8.0 waiting for approval (run 9131)
    // already", or for a run that only may go there "v2.8.0 (run 9131) may go to Test"; null for nothing.
    private static string? InFlight(DeployEnvironment environment)
    {
        var incoming = environment.Target?.Incoming ?? [];
        return incoming.FirstOrDefault(d => d.MayGoTo is null) is { } sure
            ? $"{environment.Environment} has {DeploymentPresenter.InFlightRun(sure)} already"
            : incoming is [var unsure, ..] ? $"{RunText(unsure)} {DeploymentPresenter.InFlightText(unsure)}" : null;
    }

    // The runs of an environment's target whose stages could not be read: "Whether run 9131 deploys Test is not known (its
    // stages could not be read)", and "deployed" for those that have finished; null for none.
    private static string? NotKnown(DeployEnvironment environment, bool finished)
    {
        var runs = (environment.Target?.UnknownRuns ?? []).Where(r => r.IsFinished == finished).ToList();
        return runs.Count > 0
            ? $"Whether {(runs.Count == 1 ? "run" : "runs")} {WordText.Join([.. runs.Select(r => Number(r.RunId))])} {(finished ? "deployed" : runs.Count == 1 ? "deploys" : "deploy")} {environment.Environment} is not known ({(runs.Count == 1 ? "its" : "their")} stages could not be read)"
            : null;
    }
}
