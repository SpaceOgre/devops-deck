using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// When a deploy approval can be answered, what each answer does, and what has to be typed first: the one place for it, for
/// the desktop's dialogs and the phone's.
/// </summary>
public static class ApprovalAnswerRules
{
    /// <summary>What an answer for others starts its consequence with.</summary>
    public const string OwnName = "Your answer is recorded in your own name.";

    /// <summary>
    /// Whether the approval an update answered with shows <paramref name="sent"/> as the answer of <paramref name="me"/>. Its
    /// steps say who answered what, so with several approvers it may still be pending. An answer without steps says it only as
    /// a whole, and one with a hole in them says nothing. The phone app's send step has the same rule.
    /// </summary>
    public static bool Shows(Approval? updated, ApprovalStatus sent, Guid me) => updated is not null
        && (updated.Steps is { Count: > 0 } steps
            ? steps.All(s => s is not null) && steps.Any(s => s.Status == sent && PersonKey.IsSame(s.ActualApprover?.Id, me))
            : updated.Status == sent);

    /// <summary>Whether it can be answered, or why not.</summary>
    public static ActionAvailability Check(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.IsSending)
        {
            return ActionAvailability.Unavailable("Your answer is being sent.");
        }

        if (approval.Answer is { } accepted)
        {
            return ActionAvailability.Unavailable(accepted.Text);
        }

        if (approval.MyAnswer is { } answer)
        {
            var ended = answer == ApproverStatus.Rejected ? null : ApprovalRules.EndedText(approval.Status, approval.Approvers);
            return ActionAvailability.Unavailable($"You already answered it: {PipelineRunRules.StatusText(answer)}.{(ended is null ? string.Empty : " " + ended)}");
        }

        if (approval.Status != ApproverStatus.Pending)
        {
            return ActionAvailability.Unavailable($"It is no longer pending: {PipelineRunRules.StatusText(approval.Status)}.");
        }

        if (approval.IAmBlocked)
        {
            return ActionAvailability.Unavailable("You may not answer it: this approval does not let the run's requester approve.");
        }

        if (!approval.CanAnswer)
        {
            return ActionAvailability.Unavailable("Azure DevOps does not let you answer it: your permissions on this approval do not include approving.");
        }

        // The dialog must name the stage, the environment and any newer run: none is shown blind, mine or for others.
        return ApprovalRules.NotReadReason(approval) is { } reason
            ? ActionAvailability.Unavailable(reason)
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The name to type: the production environment approving takes back to an older version, or may (it cannot be compared),
    /// or the stage when no target waits for it; or null. It is what
    /// the deploy targets say, and without their verdict a newer run that deployed (or is deploying) to a resource the profile marks as production.
    /// </summary>
    public static string? TakesBack(ConnectionProfile profile, ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Guard?.Name
            ?? (approval.Newer is { Warning: null, Progress: NewerRunProgress.Deployed or NewerRunProgress.Running }
                && profile.IsProduction(approval.Resource) ? approval.Resource : null);
    }

    /// <summary>
    /// For an approval that waits for others: how my answer counts is Azure DevOps' decision (not documented), so only that
    /// it is mine and what completing it starts is said.
    /// </summary>
    public static string ApproveForOthers(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var where = approval.Resource is { } resource ? $" on {resource}" : string.Empty;
        var starts = approval.GatesRunsJobs ? "the run's jobs start" : $"{approval.StageText} starts";
        return $"{OwnName} If it completes the approval of {approval.StageOf}, {starts}{where}, unless another check still waits.";
    }

    /// <summary>
    /// What approving does: the stage starts (on the resource) when mine completes the approval, else it is recorded and
    /// the stage waits for the others.
    /// </summary>
    public static string Approve(ApprovalSnapshot approval)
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

    /// <summary>What rejecting does, whoever else approved.</summary>
    public static string Reject(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.IsAtImplicitStage)
        {
            var runs = approval.GatesRunsJobs ? "The run's jobs do not run" : $"{approval.StageText} does not run";
            return $"{runs} and the run ends as failed. "
                + "One rejection is enough, whatever the other approvers answer. The run can only continue if someone retries it, which asks for approval again.";
        }

        return $"{approval.StageText} fails without running its jobs, the stages after it are skipped and the run ends as failed. "
            + "One rejection is enough, whatever the other approvers answer. The run can only continue if someone reruns the stage, which asks for approval again.";
    }
}
