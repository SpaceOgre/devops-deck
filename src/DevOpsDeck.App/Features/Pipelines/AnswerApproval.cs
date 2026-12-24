using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What approving and rejecting share: when an answer applies (<see cref="Check"/>), and the request
/// (<c>PATCH {project}/_apis/pipelines/approvals</c> with <c>[{ "approvalId", "status", "comment" }]</c>) with the comment
/// typed in the dialog.
/// </summary>
internal static class AnswerApproval
{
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

    public static ActionRequest Create(
        ActiveConnection connection,
        ApprovalSnapshot approval,
        ApprovalStatus status,
        string title,
        string consequence,
        string confirm,
        string placeholder,
        string success,
        Action? refresh,
        Func<CancellationToken, Task>? check = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(approval);
        return ActionRequest.ForWriteWithComment(
            title,
            ApprovalRules.DeploysSentence(approval) is { } deploys ? $"{consequence}\n\n{deploys}" : consequence,
            comment => WriteRequest.Json(
                connection.Http,
                "PATCH",
                ApprovalsClient.ApprovalsPath(connection.Project),
                ApprovalsClient.UpdateBody(approval.Id, status, comment),
                AdoJsonContext.Default.IReadOnlyListApprovalUpdateParameters),
            Subject(approval),
            confirm,
            "Comment (optional)",
            placeholder,
            (comment, ct) => SendAsync(connection, approval, status, comment, check, ct)) with
        {
            Warning = ApprovalRules.NewerWarning(approval),
            SuccessMessage = success,
            Refresh = refresh,
        };
    }

    // Once, from any view: nothing goes while it is being sent or after Azure DevOps accepted it, and every view shows
    // that at once (AnsweredApprovals).
    private static async Task SendAsync(
        ActiveConnection connection,
        ApprovalSnapshot approval,
        ApprovalStatus status,
        string? comment,
        Func<CancellationToken, Task>? check,
        CancellationToken cancellationToken)
    {
        var answered = AnsweredApprovals.For(connection);
        if (!answered.TryStart(approval.Id))
        {
            throw new ActionNotSentException(
                answered.Answer(approval.Id)?.Text ?? "Your answer is being sent, so nothing more was sent.");
        }

        var accepted = false;
        try
        {
            if (approval.ForOthers)
            {
                await EnsureStillAllowedAsync(connection, approval.Id, cancellationToken);
            }

            if (check is not null)
            {
                await check(cancellationToken);
            }

            IReadOnlyList<Approval> updated;
            try
            {
                updated = await connection.Approvals.UpdateAsync(
                    connection.Project, ApprovalsClient.UpdateBody(approval.Id, status, comment), cancellationToken);
            }
            catch (AdoApiException ex) when (ex.WriteWasAccepted)
            {
                // It went through, though the answer could not be read. A sign-in page (203) is no such answer.
                Accept(null);
                throw;
            }
            catch (AdoApiException ex) when (ex.WriteMayHaveArrived)
            {
                // Not sent again (AdoHttp.PatchOnceAsync): Azure DevOps may have recorded it before it failed.
                throw new ActionFailedException(
                    $"It is not known whether your answer was recorded: {RunPipelineRules.WhyNotKnown(ex)}. It may have been. Look at the run before answering again.", ex)
                { ReadAgain = true };
            }

            Accept(updated.FirstOrDefault(a => a.Id == approval.Id));
        }
        finally
        {
            if (!accepted)
            {
                answered.Failed(approval.Id);
            }
        }

        void Accept(Approval? updated)
        {
            answered.Accepted(approval.Id, AnsweredApprovals.From(updated, status, answered.Time.GetUtcNow()) with
            {
                IsJudged = approval.IsJudged,
                OwnNewer = approval.OwnNewer,
                Newer = approval.Newer,
                Guard = approval.Guard,
            });
            accepted = true;
        }
    }

    /// <summary>What an answer for others starts its consequence with.</summary>
    public const string OwnName = "Your answer is recorded in your own name.";

    // An answer for others goes only if the approval is still pending and my permission is still there, read just before.
    private static async Task EnsureStillAllowedAsync(ActiveConnection connection, Guid approvalId, CancellationToken cancellationToken)
    {
        var me = await connection.GetUserIdAsync(cancellationToken);
        var latest = await connection.Approvals.GetWithPermissionsAsync(connection.Project, approvalId, cancellationToken);
        if (latest.Status != ApprovalStatus.Pending)
        {
            throw new ActionNotSentException($"It is no longer pending ({PipelineRunRules.StatusText(PipelineRunRules.Map(latest.Status))}), so nothing was sent.");
        }

        if (!ApprovalRules.CanApproveForOthers(latest, me))
        {
            throw new ActionNotSentException("Azure DevOps no longer lets you answer it, so nothing was sent.");
        }
    }

    /// <summary>What the dialog's details end with: <c>web Deploy · release-20261214.2 · main · Deploy to Prod · Prod</c>.</summary>
    public static string Subject(ApprovalSnapshot approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var branch = approval.Run is { } run ? $" · {PipelineRunRules.BranchText(run.SourceBranch, run.PullRequestId)}" : string.Empty;
        return $"{approval.Pipeline} · {approval.RunName}{branch} · {approval.Waiting}";
    }
}
