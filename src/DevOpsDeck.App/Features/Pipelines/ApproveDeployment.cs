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

    /// <summary>The name to type (<see cref="ApprovalAnswerRules.TakesBack"/>), or null.</summary>
    public static string? TakesBack(ActiveConnection connection, ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ApprovalAnswerRules.TakesBack(connection.Profile, approval);
    }

    /// <summary>What it does for an approval that waits for others (<see cref="ApprovalAnswerRules.ApproveForOthers"/>).</summary>
    public static string ForOthersConsequence(ApprovalSnapshot approval) => ApprovalAnswerRules.ApproveForOthers(approval);

    /// <summary>What it does (<see cref="ApprovalAnswerRules.Approve"/>).</summary>
    public static string Consequence(ApprovalSnapshot approval) => ApprovalAnswerRules.Approve(approval);
}
