using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What the profile's deploy targets say about an approval (<see cref="IApprovalTargets"/>), worked out from targets that
/// were read: the one place for it, on the desktop and on the phone. How lately they were read is the caller's to know.
/// </summary>
public static class ApprovalTargetRules
{
    /// <summary>Whether a deploy target of the profile is deployed by the pipeline.</summary>
    public static bool Covers(ConnectionProfile profile, int pipelineId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Targets.Any(t => t.Pipelines.Contains(pipelineId));
    }

    /// <summary>A pending approval of a deploy pipeline that no target waits for: the targets may have been read before it came.</summary>
    public static bool IsUnmatched(ApprovalSnapshot approval, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Status == ApproverStatus.Pending && approval.Run is { } run && Covers(profile, run.PipelineId) && !IsWaitedFor(targets, approval.Id);
    }

    /// <summary>What approving needs typed first and warns of, or null for neither.</summary>
    public static ApprovalGuard? GuardOf(
        ApprovalSnapshot approval, IReadOnlyList<TargetDeployments> targets, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (IsWaitedFor(targets, approval.Id))
        {
            return DeployGuards.ApprovalGuardOf(targets, approval.Id, list, profile);
        }

        // A deploy pipeline's approval that no target waits for: where it deploys and what it replaces is not known, whatever
        // its resource is called. As a rerun: the stage's name, or the pipeline's for the stage that is never shown.
        return approval.Run is { } run && Covers(profile, run.PipelineId)
            ? new ApprovalGuard(
                approval.IsAtImplicitStage || approval.Stage is null ? approval.Pipeline : approval.Stage,
                "None of the profile's deploy targets waits for this approval, so what it replaces is not known. It may put an older version back.",
                approval.IsAtImplicitStage || approval.Stage is null ? "pipeline" : "stage")
            : null;
    }

    /// <summary>What the approval's stage deploys, a target each: what runs there now and what comes.</summary>
    /// <param name="list">What the targets were worked out from; with it each also says when the profile does not allow what comes.</param>
    public static IReadOnlyList<ApprovalTarget> TargetsOf(
        Guid approvalId, IReadOnlyList<TargetDeployments> targets, ConnectionProfile profile, DeploymentList? list = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(profile);
        return
        [
            .. targets
                .Where(t => t.Deployments.Any(d => d.WaitsFor(approvalId)))
                .Select(t => Target(t, t.Deployments.First(d => d.WaitsFor(approvalId)), profile, list)),
        ];
    }

    /// <summary><paramref name="shown"/> with what runs there by a later read, for an approval that no target waits for any more.</summary>
    public static ApprovalTarget WithNow(ApprovalTarget shown, TargetDeployments target)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(target);
        return shown with { Now = Version(target.Current), LastKnown = Version(target.LastKnown), NotKnownSince = DeploymentPresenter.NotKnownSince(target) };
    }

    /// <summary>
    /// Just before it is approved, with targets read again: why nothing may be sent, because they say something that was not
    /// said when the user confirmed; null when it still holds.
    /// </summary>
    /// <param name="approval">The approval as it was confirmed, with what its targets said then.</param>
    public static string? WhyNotSame(
        ApprovalSnapshot approval, IReadOnlyList<TargetDeployments> targets, DeploymentList list, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (DeploymentRules.ApprovalVerdictOf(targets, approval.Id) is not { } verdict)
        {
            return "Nothing was sent: no deploy target waits for this approval any more. It may have been answered.";
        }

        var guard = DeployGuards.ApprovalGuardOf(targets, approval.Id, list, profile);
        if ((guard is not null && guard != approval.Guard) || (verdict.Newer is not null && verdict.Newer != approval.Newer))
        {
            var now = string.Join(' ', new[] { verdict.Newer?.Warning, guard?.Warning }.OfType<string>()).Replace('\n', ' ');
            return $"Nothing was sent: what runs where it deploys changed since the dialog opened. {now} Approve again if it is still right.";
        }

        return null;
    }

    private static bool IsWaitedFor(IReadOnlyList<TargetDeployments> targets, Guid approvalId) =>
        targets.Any(t => t.Deployments.Any(d => d.WaitsFor(approvalId)));

    private static ApprovalVersion? Version(Deployment? deployed) =>
        deployed is null ? null : new ApprovalVersion(deployed.Label, deployed.Version is not null, deployed.Time);

    private static ApprovalTarget Target(TargetDeployments target, Deployment waiting, ConnectionProfile profile, DeploymentList? list) => new(target.Target.App, target.Target.Environment)
    {
        Now = Version(target.Current),
        LastKnown = Version(target.LastKnown),
        NotKnownSince = DeploymentPresenter.NotKnownSince(target),
        NotAllowed = list?.Runs.FirstOrDefault(r => r.Id == waiting.RunId) is { } run ? DeployGuards.NotAllowed(run, target.Target, list, profile) : null,
        Comes = new ApprovalVersion(waiting.Label, waiting.Version is not null),
        Change = DeployGuards.ChangeOf(waiting, target),
        PartsNote = waiting.PartsNote,
        HasContents = profile.Versioning is { } versioning
            && string.Equals(target.Target.App, versioning.Repository, StringComparison.OrdinalIgnoreCase),
    };
}
