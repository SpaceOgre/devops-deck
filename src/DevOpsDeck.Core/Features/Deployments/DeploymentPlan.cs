using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// A deployment as chosen now, before anything is sent: what it does and replaces, what is wrong with it, what it warns of and
/// what must be typed first. Worked out from the choices and the targets that were read, the same for every app that offers it;
/// another choice is another plan. It sends nothing and reads nothing.
/// <para>
/// The plan a person was shown and confirmed is the one to look at again and to send. It is never built again from targets read
/// since: that one would be compared with itself, and what the person did not see would be sent.
/// </para>
/// </summary>
/// <param name="connection">The connection it was started with.</param>
/// <param name="target">The target it was started on.</param>
public abstract class DeploymentPlan(ActiveConnection connection, TargetDeployments target)
{
    public ActiveConnection Connection { get; } = connection ?? throw new ArgumentNullException(nameof(connection));

    public TargetDeployments Target { get; } = target ?? throw new ArgumentNullException(nameof(target));

    /// <summary>The action to start again when nothing was sent: <c>Deploy</c>.</summary>
    public abstract string ActionName { get; }

    /// <summary>What goes where, in a line.</summary>
    public abstract string Subject { get; }

    /// <summary>What is missing or wrong, so that it cannot be checked or sent (<see cref="DeployLastLook"/> refuses it too); null when nothing is.</summary>
    public abstract string? Problem { get; }

    /// <summary>What it does, line by line: what each environment runs now and gets, approvals, who requests it.</summary>
    public abstract IReadOnlyList<string> Facts { get; }

    /// <summary>What to look at before it is sent, a line each; null for nothing.</summary>
    public abstract string? Warning { get; }

    /// <summary>Whether it may take something back.</summary>
    public abstract bool IsDestructive { get; }

    /// <summary>The production environments whose names must be typed first; null for none.</summary>
    public abstract TypedNames? Names { get; }

    /// <summary>Whether it deploys a production environment, or may.</summary>
    public abstract bool IsOnProduction { get; }

    /// <summary>The targets that are compared again right before the send (<see cref="DeployLastLook"/>).</summary>
    public abstract IEnumerable<TargetDeployments> Compared { get; }

    /// <summary>What is not known when the send had no clear answer: <c>It is not known whether orders-api Deploy started a run</c>.</summary>
    public abstract string NotKnownText { get; }

    /// <summary>Where to look then, before it is sent again.</summary>
    public abstract string LookText { get; }

    /// <summary>
    /// Looks at what is deployed again, right before the send: a branch's latest commit. Asked of every plan by
    /// <see cref="DeployLastLook"/>, and only by it. Nothing changed for a plan of something that cannot have moved.
    /// </summary>
    internal virtual Task<LastLook> LookAtSourceAsync(IDeploymentReads reads, CancellationToken cancellationToken) =>
        Task.FromResult<LastLook>(new NothingChanged());

    /// <summary>Whether an environment is production, or is not known not to be.</summary>
    public bool MayBeProduction(string environment) =>
        Connection.Profile.IsProduction(environment) || Connection.Profile.Environment(environment) is null || !Connection.Profile.EnvironmentList.Any(e => e.Production);

    /// <summary>Whether the target's own environment is production.</summary>
    protected bool IsProduction => Connection.Profile.IsProduction(Target.Target.Environment);

    /// <summary>Who Azure DevOps records as requesting it: the token's user.</summary>
    protected string RequesterLine =>
        $"Azure DevOps records it as requested by {Connection.UserName ?? "the token's user"} (the token's user).";

    /// <summary>What an environment runs now and what it gets: <c>Prod (production): v2.7.1 (run 9119) → v2.8.0</c>.</summary>
    protected static string ReplacesLine(DeployEnvironment environment, string what)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return $"{environment.Environment}{(environment.IsProduction ? " (production)" : string.Empty)}: {DeploymentPresenter.NowText(environment.Target)} → {what}";
    }

    /// <summary>
    /// A line for each environment something waits or runs on already, or may: a run whose stages could not be read is named
    /// too, one that has finished as what it may have deployed (nothing of it is on its way).
    /// </summary>
    /// <param name="places">The environments.</param>
    /// <param name="also">What this one does beside it.</param>
    protected static IEnumerable<string> OnTheWay(IReadOnlyList<DeployEnvironment> places, string also) =>
        places.SelectMany(e => new[] { AsWell(InFlight(e), also), AsWell(NotKnown(e, finished: false), also), NotKnown(e, finished: true) is { } line ? $"{line}." : null })
            .OfType<string>();

    private static string? AsWell(string? line, string also) => line is null ? null : $"{line}: {also}.";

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

    /// <summary>A deployment by its label and run: <c>v2.8.0 (run 9131)</c>.</summary>
    internal static string RunText(Deployment deployment) => $"{deployment.Label} (run {Number(deployment.RunId)})";

    internal static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
