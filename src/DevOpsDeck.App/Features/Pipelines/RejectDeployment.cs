using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Rejects a deployment waiting for me: <c>PATCH {project}/_apis/pipelines/approvals</c> with
/// <c>[{ "approvalId", "status": "rejected", "comment" }]</c>, with an optional comment typed in the dialog. A danger
/// action: the stage fails and the stages after it are skipped. Shortcut: X.
/// </summary>
public static class RejectDeployment
{
    public static ActionAvailability Check(ApprovalSnapshot approval) => AnswerApproval.Check(approval);

    public static ActionRequest Create(ActiveConnection connection, ApprovalSnapshot approval, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return AnswerApproval.Create(
            connection,
            approval,
            ApprovalStatus.Rejected,
            approval.ForOthers ? $"Reject for {ApprovalRules.Asked(approval)}?" : $"Reject {approval.StageOf}?",
            approval.ForOthers ? $"{ApprovalAnswerRules.OwnName} {Consequence(approval)}" : Consequence(approval),
            "Reject",
            "Why, for the requester and the run's history",
            $"Rejected {approval.StageOf}.",
            refresh) with
        {
            IsDestructive = true,
        };
    }

    /// <summary>What it does (<see cref="ApprovalAnswerRules.Reject"/>).</summary>
    public static string Consequence(ApprovalSnapshot approval) => ApprovalAnswerRules.Reject(approval);
}
