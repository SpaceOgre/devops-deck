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
    /// What <paramref name="run"/> deploys when <paramref name="stages"/> of it run again, and what is there now. Never throws for a
    /// failed read: <see cref="RunDeploys.NotRead"/> then says why nothing could be compared.
    /// </summary>
    /// <param name="stages">The stages the rerun reaches, for sure or perhaps.</param>
    /// <param name="readNow">Reads the targets now, however lately they were read: at Confirm on production.</param>
    Task<RunDeploys> DeploysOfAsync(ActiveConnection connection, PipelineRunSnapshot run, StagesRunAgain stages, bool readNow, CancellationToken cancellationToken);

    /// <summary>
    /// Reads <paramref name="run"/> and its stages once more, right before one stage of it is asked to run
    /// again. Throws <see cref="Shared.Actions.ActionNotSentException"/> when it is not as it was shown, or could not be read.
    /// </summary>
    /// <param name="stages">The one stage, and those that may run after it.</param>
    /// <param name="deploys">What the rerun deploys, as the dialog said.</param>
    /// <returns>To call once it was sent: the Deployments page then knows that the stage runs again, before a list says so.</returns>
    Task<Action> RequireSameRunAsync(ActiveConnection connection, PipelineRunSnapshot run, StagesRunAgain stages, RunDeploys deploys, CancellationToken cancellationToken);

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

/// <summary>What a rerun of a run deploys, or that this could not be read.</summary>
public closed record RunDeploys
{
    /// <summary>The targets were read.</summary>
    /// <param name="Targets">Each deploy target the stages that run again, or those that may after them, deploy; empty when none is known.</param>
    /// <param name="Unmatched">The stages that run again and deploy none of <paramref name="Targets"/>, by name: what they replace is not known.</param>
    public sealed record Read(IReadOnlyList<RunDeploy> Targets, IReadOnlyList<string>? Unmatched = null) : RunDeploys
    {
        /// <summary>The stages that only may run after them and deploy none of the profile's targets, by name.</summary>
        public IReadOnlyList<string> UnmatchedAfter { get; init; } = [];
    }


    /// <summary>The targets could not be read, so nothing is known of what the rerun replaces.</summary>
    /// <param name="Problem">Why (a safe message).</param>
    public sealed record NotRead(string Problem) : RunDeploys;
}
