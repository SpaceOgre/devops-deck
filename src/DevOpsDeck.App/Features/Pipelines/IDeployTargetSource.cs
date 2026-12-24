using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What the profile's deploy targets run now, for the guards of this slice (an approval shown beside, a rerun of a deploy
/// run). The Deployments slice reads them; the window hands it over (<c>AppServices.DeployTargets</c>).
/// </summary>
public interface IDeployTargetSource
{
    /// <summary>The targets that judge approvals, for a caller that keeps and disposes them; null when the profile has none.</summary>
    IApprovalTargetsLease? ApprovalsOf(ActiveConnection connection);

    /// <summary>
    /// What <paramref name="run"/> deploys when its failed stages run again, and what is there now. Never throws for a
    /// failed read: <see cref="RunDeploys.Problem"/> then says why nothing could be compared.
    /// </summary>
    /// <param name="readNow">Reads the targets now, however lately they were read: at Confirm on production.</param>
    Task<RunDeploys> DeploysOfAsync(ActiveConnection connection, PipelineRunSnapshot run, bool readNow, CancellationToken cancellationToken);

    /// <summary>
    /// Compares <paramref name="approval"/> again with what its targets run now, just before it is approved. Throws
    /// <see cref="Shared.Actions.ActionNotSentException"/> when they say something the dialog did not, or could not be read.
    /// </summary>
    Task RequireSameAsync(ActiveConnection connection, ApprovalSnapshot approval, CancellationToken cancellationToken);

    /// <summary>What new tags deploy, for a dialog that keeps and disposes it. Nothing is read before it is asked.</summary>
    ITagDeploys TagDeploysOf(ActiveConnection connection);
}

/// <summary>What a new tag deploys. The targets' lists are held from the first question to the end, so they are read once for all of them.</summary>
public interface ITagDeploys : IDisposable
{
    /// <summary>
    /// What a new tag deploys, when it starts what <paramref name="started"/> did, and what is there now. When that is not
    /// all and the profile deploys tags to production, also every target it deploys tags
    /// to: not known is never taken for harmless. Never throws for a failed read: what runs there is then said to be not known.
    /// </summary>
    /// <param name="started">The runs an earlier tag started by itself.</param>
    /// <param name="isAll">Whether they say all that a tag deploys.</param>
    /// <param name="tag">The new tag's name.</param>
    /// <param name="commit">The commit it is put on.</param>
    /// <param name="readNow">Reads the targets now, however lately they were read: right before the tag is created.</param>
    Task<IReadOnlyList<RunDeploy>> ReadAsync(
        IReadOnlyList<Build> started, bool isAll, string tag, string commit, bool readNow, CancellationToken cancellationToken);
}

/// <summary>What a rerun of a run deploys.</summary>
/// <param name="Targets">Each deploy target its failed stages, or the stages after them, deploy; empty when none is known.</param>
/// <param name="Problem">Why the targets could not be read (a safe message), or null when they were.</param>
/// <param name="Unmatched">The failed stages that deploy none of <paramref name="Targets"/>, by name: what they replace is not known.</param>
public sealed record RunDeploys(IReadOnlyList<RunDeploy> Targets, string? Problem = null, IReadOnlyList<string>? Unmatched = null);

/// <summary>One deploy target a rerun reaches.</summary>
/// <param name="Target">The target as it is shown: <c>orders-api · Prod</c>.</param>
/// <param name="Environment">Its environment's name in the profile.</param>
/// <param name="IsProduction">Whether the profile marks that environment as production.</param>
/// <param name="Now">What it runs now: <c>v2.8.0 (run 9128)</c>.</param>
/// <param name="Deploys">What the run deploys: <c>v2.7.1</c>.</param>
/// <param name="Age">Whether that is older than what runs now.</param>
/// <param name="InFlight">What waits or runs there already: <c>v2.8.0 waiting for approval (run 9131)</c>, or null.</param>
/// <param name="After">The stage that deploys it when that stage did not fail itself but comes after one that did; else null.</param>
/// <param name="NotAllowed">That the profile does not allow the run's branch there, as a sentence; null when it does, or does not say.</param>
public sealed record RunDeploy(
    string Target, string Environment, bool IsProduction, string Now, string Deploys, RunDeployAge Age, string? InFlight = null, string? After = null,
    string? NotAllowed = null);

/// <summary>Whether a run deploys something older than what a target runs now.</summary>
public enum RunDeployAge
{
    /// <summary>The same, or newer.</summary>
    NotOlder,

    /// <summary>Older: it takes the environment back.</summary>
    Older,

    /// <summary>It cannot be compared.</summary>
    Unknown,
}
