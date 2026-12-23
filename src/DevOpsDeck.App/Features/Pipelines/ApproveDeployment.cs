using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Approves a deployment waiting for me: <c>PATCH {project}/_apis/pipelines/approvals</c> with
/// <c>[{ "approvalId", "status": "approved", "comment" }]</c>, with an optional comment typed in the dialog. The dialog
/// says what starts, and warns when a newer run of the pipeline waits at, or passed, the same stage. Shortcut: A.
/// </summary>
public static class ApproveDeployment
{
    public static ActionAvailability Check(ApprovalSnapshot approval) => AnswerApproval.Check(approval);

    /// <param name="connection">The active connection.</param>
    /// <param name="approval">The approval as it is shown.</param>
    /// <param name="refresh">Runs once sent.</param>
    /// <param name="targets">Compares it again with what runs now at Confirm; null: only what the dialog opened with.</param>
    public static ActionRequest Create(ActiveConnection connection, ApprovalSnapshot approval, Action? refresh, IDeployTargetSource? targets = null)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var takesBack = TakesBack(connection, approval);
        var request = AnswerApproval.Create(
            connection,
            approval,
            ApprovalStatus.Approved,
            approval.ForOthers ? $"Approve for {ApprovalRules.Asked(approval)}?" : $"Approve {approval.StageOf}?",
            approval.ForOthers ? ForOthersConsequence(approval) : Consequence(approval),
            "Approve",
            "Why, for the other approvers and the run's history",
            $"Approved {approval.StageOf}.",
            refresh,
            targets is null ? null : ct => targets.RequireSameAsync(connection, approval, ct));
        return request with
        {
            Warning = approval.Guard?.Warning is { } notCompared
                ? request.Warning is { } newer ? $"{newer}\n{notCompared}" : notCompared
                : request.Warning,
            // An older version onto production, or one that cannot be compared, takes a typed name, and never Enter.
            RequiredName = takesBack,
            RequiredNameOf = approval.Guard?.NameOf ?? "environment",
            ConfirmsOnEnter = takesBack is null,
        };
    }

    /// <summary>
    /// The name to type: the production environment approving takes back to an older version, or may (it cannot be compared),
    /// or the stage when no target waits for it; or null. It is what
    /// the deploy targets say, and without their verdict a newer run that deployed (or is deploying) to a resource the profile marks as production.
    /// </summary>
    public static string? TakesBack(ActiveConnection connection, ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Guard?.Name
            ?? (approval.Newer is { Warning: null, Progress: NewerRunProgress.Deployed or NewerRunProgress.Running }
                && connection.Profile.IsProduction(approval.Resource) ? approval.Resource : null);
    }

    /// <summary>
    /// For an approval that waits for others: how my answer counts is Azure DevOps' decision (not documented), so only that
    /// it is mine and what completing it starts is said.
    /// </summary>
    public static string ForOthersConsequence(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var where = approval.Resource is { } resource ? $" on {resource}" : string.Empty;
        var starts = approval.GatesRunsJobs ? "the run's jobs start" : $"{approval.StageText} starts";
        return $"{AnswerApproval.OwnName} If it completes the approval of {approval.StageOf}, {starts}{where}, unless another check still waits.";
    }

    /// <summary>
    /// What approving does: the stage starts (on the resource) when mine completes the approval, else it is recorded and
    /// the stage waits for the others.
    /// </summary>
    public static string Consequence(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var where = approval.Resource is { } resource ? $" on {resource}" : string.Empty;
        var required = approval.MinRequiredApprovers <= 0 ? approval.Approvers.Count : approval.MinRequiredApprovers;
        var approved = approval.Approvers.Count(a => a.Status == ApproverStatus.Approved);
        var left = required - approved - 1;
        var waiting = left == 1 ? "approver approves" : "approvers approve";
        if (approval.IsAtImplicitStage)
        {
            // The approval gates the run's jobs themselves (the stage is never shown): its one job, or all of them.
            var starts = approval.GatesRunsJobs ? "the run's jobs start" : $"{approval.StageText} starts";
            return left <= 0
                ? $"Your approval completes it: {starts}{where}, unless another check still waits."
                : $"Your approval is recorded; {starts}{where} once {left} more {waiting}.";
        }

        return left <= 0
            ? $"Your approval completes it: {approval.StageText} starts{where} and its jobs run, unless another check on the stage still waits."
            : $"Your approval is recorded; {approval.StageText} starts{where} once {left} more {waiting}.";
    }
}
