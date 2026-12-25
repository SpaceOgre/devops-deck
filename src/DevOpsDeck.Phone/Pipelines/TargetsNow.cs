using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>
/// What the deploy targets of one read say about an approval, by the desktop's rules (<see cref="ApprovalTargetRules"/>). How far
/// that read is, whoever read them says: they count as read only when that was begun after the approval's own read was. Until then
/// they name the targets, and say nothing of what runs there or of other runs.
/// </summary>
internal sealed class TargetsNow(IReadOnlyList<TargetDeployments> targets, DeploymentList? list, ConnectionProfile profile, ApprovalReadState state, bool isRefused) : IApprovalTargets
{
    /// <summary>
    /// Whether that read is ground for an answer: nothing of it was left out, and no run's stages failed to load that may have
    /// deployed one of the approval's targets, or that is the approval's own.
    /// </summary>
    internal static ApprovalReadState StateOf(ApprovalSnapshot approval, IReadOnlyList<TargetDeployments> targets, DeploymentList list) =>
        list is { IsCurrent: true, IsPartial: false }
        && !targets.Any(t => t.UnknownRuns.Any(u => u.RunId == approval.RunId) || t.UnknownRuns.Count > 0 && t.Deployments.Any(d => d.WaitsFor(approval.Id)))
            ? ApprovalReadState.Read
            : ApprovalReadState.Failed;

    // Of one read: another read is another one of these.
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public ApprovalReadState State => state;

    public bool IsLeftOut => isRefused;

    public bool TryNewer(Guid approvalId, out NewerRunSnapshot? newer)
    {
        var verdict = DeploymentRules.ApprovalVerdictOf(targets, approvalId);
        newer = verdict?.Newer;
        return state == ApprovalReadState.Read && verdict is not null;
    }

    public bool Covers(int pipelineId) => ApprovalTargetRules.Covers(profile, pipelineId);

    public IReadOnlyList<ApprovalTarget> TargetsOf(Guid approvalId) => ApprovalTargetRules.TargetsOf(approvalId, targets, profile, list);

    public ApprovalGuard? GuardOf(ApprovalSnapshot approval) => list is null || state != ApprovalReadState.Read ? null : ApprovalTargetRules.GuardOf(approval, targets, list, profile);
}
