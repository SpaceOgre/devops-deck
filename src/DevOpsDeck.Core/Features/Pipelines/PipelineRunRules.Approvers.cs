using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>An approval's approvers and their answers, as a stopped stage and the approval's detail pane list them.</summary>
public static partial class PipelineRunRules
{
    /// <summary>Every approver of an approval with their own answer, in the approval's order.</summary>
    public static IReadOnlyList<ApproverSnapshot> Approvers(Approval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return [.. (approval.Steps ?? []).OrderBy(s => s.Order).Select(step =>
        {
            var assigned = step.AssignedApprover;
            var actual = step.ActualApprover;
            var answered = step.Status is not (ApprovalStatus.Pending or ApprovalStatus.Uninitiated);
            var forGroup = actual is not null && !string.Equals(actual.Id, assigned?.Id, StringComparison.OrdinalIgnoreCase);
            return new ApproverSnapshot(
                assigned?.DisplayName ?? assigned?.UniqueName ?? actual?.DisplayName ?? "An approver",
                assigned?.Id,
                assigned?.IsContainer == true,
                Map(step.Status),
                string.IsNullOrWhiteSpace(step.Comment) ? null : step.Comment.Trim(),
                answered ? step.LastModifiedOn : null,
                forGroup ? actual!.DisplayName ?? actual.UniqueName : null,
                actual?.Id,
                assigned?.Descriptor,
                actual?.Descriptor);
        })];
    }

    /// <summary>An approval step's status as the app shows it.</summary>
    public static ApproverStatus Map(ApprovalStatus status) => status switch
    {
        ApprovalStatus.Pending => ApproverStatus.Pending,
        ApprovalStatus.Uninitiated => ApproverStatus.NotYet,
        ApprovalStatus.Approved => ApproverStatus.Approved,
        ApprovalStatus.Rejected => ApproverStatus.Rejected,
        ApprovalStatus.Skipped => ApproverStatus.Skipped,
        ApprovalStatus.Canceled => ApproverStatus.Canceled,
        ApprovalStatus.TimedOut => ApproverStatus.TimedOut,
        _ => ApproverStatus.Unknown,
    };

    /// <summary>An approver's answer in words: <c>pending</c>, <c>approved</c>.</summary>
    public static string StatusText(ApproverStatus status) => status switch
    {
        ApproverStatus.Pending => "pending",
        ApproverStatus.NotYet => "not their turn yet",
        ApproverStatus.Approved => "approved",
        ApproverStatus.Rejected => "rejected",
        ApproverStatus.Skipped => "skipped",
        ApproverStatus.Canceled => "cancelled",
        ApproverStatus.TimedOut => "timed out",
        ApproverStatus.Unknown => "a status the app does not know",
    };

    /// <summary>An approver's dot: approved succeeded, rejected neutral (a decision), pending waiting.</summary>
    public static StatusKind Status(ApproverStatus status) => status switch
    {
        ApproverStatus.Approved => StatusKind.Succeeded,
        ApproverStatus.Pending or ApproverStatus.NotYet => StatusKind.Waiting,
        ApproverStatus.Rejected or ApproverStatus.Skipped or ApproverStatus.Canceled or ApproverStatus.TimedOut or ApproverStatus.Unknown => StatusKind.Neutral,
    };

    /// <summary>
    /// One approver as the detail pane lists them: <c>Robin Sample · pending</c>,
    /// <c>Release approvers (Robin Sample) · approved · 14 Dec 10:12: Looks fine.</c>
    /// </summary>
    public static string ApproverLine(ApproverSnapshot approver)
    {
        ArgumentNullException.ThrowIfNull(approver);
        var who = approver.AnsweredBy is { } member ? $"{approver.Name} ({member})" : approver.Name;
        var at = approver.At is { } time ? $" · {At(time)}" : string.Empty;
        var comment = approver.Comment is { } text ? $": {text}" : string.Empty;
        return $"{who} · {StatusText(approver.Status)}{at}{comment}";
    }

    /// <summary>
    /// Every approver as one list of lines with a dot, as both the stopped stage and the approval's detail pane show
    /// them: whoever rejected first (the reason the stage stopped), then the others in the approval's order. Each
    /// line's dot is <see cref="Status(ApproverStatus)"/>: approved succeeded, pending waiting, rejected neutral (a
    /// decision, as a rejected run and stage are), skipped, cancelled and timed out neutral with their own words.
    /// </summary>
    public static IReadOnlyList<ApproverRow> ApproverRows(IReadOnlyList<ApproverSnapshot> approvers)
    {
        ArgumentNullException.ThrowIfNull(approvers);
        return [.. approvers
            .OrderBy(a => a.Status == ApproverStatus.Rejected ? 0 : 1)
            .Select(a => new ApproverRow(Status(a.Status), ApproverLine(a), ApproverPerson(a)))];
    }

    /// <summary>
    /// Whose avatar an approver's line shows: the member who answered for a group (the line names them), else the
    /// approver, a group showing its icon.
    /// </summary>
    public static PersonKey ApproverPerson(ApproverSnapshot approver)
    {
        ArgumentNullException.ThrowIfNull(approver);
        return approver is { IsGroup: true, AnsweredBy: { } member }
            ? new PersonKey(approver.AnsweredById, member, Descriptor: approver.AnsweredByDescriptor)
            : new PersonKey(approver.Id, approver.Name, approver.IsGroup, approver.Descriptor);
    }
}
