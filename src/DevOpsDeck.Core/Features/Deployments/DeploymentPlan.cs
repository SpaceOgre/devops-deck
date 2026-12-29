using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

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

    /// <summary>A deployment by its label and run: <c>v2.8.0 (run 9131)</c>.</summary>
    internal static string RunText(Deployment deployment) => $"{deployment.Label} (run {Number(deployment.RunId)})";

    internal static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
