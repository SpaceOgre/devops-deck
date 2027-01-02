using System.Globalization;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A run's stages from its timeline: each stage's state, its failed jobs and their first errors, the check that stopped
/// it (a rejected or timed-out approval, a failed check), the jobs that never ran, and why a failure nothing explains
/// happened as far as the timeline tells.
/// </summary>
public static partial class PipelineRunRules
{
    /// <summary>
    /// The name and identifier Azure DevOps gives the one stage it makes for a pipeline whose YAML has no stages (see
    /// quirks.md, "Pipelines"). Its own pages never show it; the app shows the jobs directly.
    /// </summary>
    public const string ImplicitStageName = "__default";

    /// <summary>
    /// Whether a stage's reference name (its identifier, else its name) is the implicit stage's (<see cref="ImplicitStageName"/>,
    /// exactly).
    /// </summary>
    public static bool IsImplicitStage(string? refName) => string.Equals(refName, ImplicitStageName, StringComparison.Ordinal);

    /// <summary>A stage's dot.</summary>
    public static StatusKind Status(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.AwaitingApproval ? StatusKind.Waiting : stage.State switch
        {
            StageState.Running => StatusKind.Running,
            StageState.Pending => StatusKind.Waiting,
            StageState.Completed => stage.Result switch
            {
                StageResult.Succeeded => StatusKind.Succeeded,
                StageResult.Failed => stage.StoppedBy switch
                {
                    null => StatusKind.Failed,
                    { Outcome: StageCheckOutcome.ApprovalRejected } => StatusKind.Neutral,
                    { Outcome: StageCheckOutcome.ApprovalTimedOut or StageCheckOutcome.CheckFailed } => StatusKind.Waiting,
                },
                StageResult.SucceededWithIssues => StatusKind.Waiting,
                StageResult.None or StageResult.Canceled or StageResult.Skipped or StageResult.Abandoned or StageResult.Unknown => StatusKind.Neutral,
            },
            StageState.Unknown => StatusKind.Neutral,
        };
    }

    /// <summary>A stage's state and result in words: <c>running</c>, <c>not started</c>, <c>failed</c>, <c>skipped</c>.</summary>
    public static string StateText(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return stage.AwaitingApproval ? "waiting for approval" : stage.State switch
        {
            StageState.Pending => "not started",
            StageState.Running => "running",
            StageState.Completed => stage.Result switch
            {
                StageResult.Succeeded => "succeeded",
                StageResult.SucceededWithIssues => "succeeded with issues",
                StageResult.Failed => stage.StoppedBy switch
                {
                    null => "failed",
                    { Outcome: StageCheckOutcome.ApprovalRejected } => "rejected",
                    { Outcome: StageCheckOutcome.ApprovalTimedOut } => "approval timed out",
                    { Outcome: StageCheckOutcome.CheckFailed, CheckName: var name } => $"check failed: {name}",
                },
                StageResult.Canceled => "cancelled",
                StageResult.Skipped => "skipped",
                StageResult.Abandoned => "abandoned",
                StageResult.None => "completed",
                StageResult.Unknown => "completed with a result the app does not know",
            },
            StageState.Unknown => "a state the app does not know",
        };
    }

    /// <summary>
    /// The stages of a timeline in order, each with its failed jobs and the first error of each. A job sits under a
    /// phase under its stage (<c>parentId</c>); a job's error is its own first error issue, else the first of its tasks'.
    /// A failed stage that a check stopped (<see cref="StoppedBy"/>) carries that check and the jobs that never ran;
    /// <paramref name="approvals"/> are the approvals of its failed approval checks, by id (<see cref="ApprovalChecksToRead"/>),
    /// and <paramref name="approvalErrors"/> the safe message of each one that could not be read. A failed stage that
    /// neither a failed job nor a check explains says why (<see cref="StageSnapshot.Unexplained"/>).
    /// </summary>
    public static IReadOnlyList<StageSnapshot> Stages(
        IReadOnlyList<TimelineRecord>? records,
        IReadOnlyDictionary<Guid, Approval>? approvals = null,
        IReadOnlyDictionary<Guid, string>? approvalErrors = null)
    {
        var timeline = new TimelineIndex(records);
        approvals ??= new Dictionary<Guid, Approval>();
        approvalErrors ??= new Dictionary<Guid, string>();
        return [.. timeline.Stages
            .OrderBy(r => r.Order ?? int.MaxValue)
            .ThenBy(r => r.StartTime ?? DateTimeOffset.MaxValue)
            .Select(stage =>
            {
                var name = stage.Name ?? stage.Identifier ?? "Stage";
                var jobRecords = timeline.JobsOf(stage);
                var jobs = jobRecords
                    .Where(r => TimelineIndex.IsJob(r) && r.Result == TaskResult.Failed)
                    .OrderBy(r => r.Order ?? int.MaxValue)
                    .Select(job => new FailedJobSnapshot(job.Name ?? "Job", FirstError(job, timeline)))
                    .ToList();
                var result = stage.State == TimelineRecordState.Completed ? Map(stage.Result) : StageResult.None;
                var allChecks = timeline.ChecksOf(stage);
                var checks = result == StageResult.Failed ? FailedChecks(allChecks) : [];
                var stoppedBy = checks
                    .Select(c => StoppedBy(c, approvals.GetValueOrDefault(c.Id)))
                    .OfType<StageCheckSnapshot>()
                    .OrderBy(c => c.Outcome)
                    .FirstOrDefault();
                var unread = checks.Any(c => TimelineIndex.IsApprovalCheck(c) && !approvals.ContainsKey(c.Id));
                IReadOnlyList<string>? notRun = stoppedBy is null ? null : NotRun(jobRecords);
                var waiting = stage.State != TimelineRecordState.Completed
                    ? allChecks.FirstOrDefault(r => TimelineIndex.IsApprovalCheck(r) && r.State == TimelineRecordState.InProgress)
                    : null;
                var unexplained = result == StageResult.Failed && jobs.Count == 0 && stoppedBy is null
                    ? Unexplained(allChecks, checks, approvals, approvalErrors)
                    : null;
                return new StageSnapshot(
                    name,
                    stage.Identifier ?? name,
                    stage.Order ?? 0,
                    Map(stage.State),
                    result,
                    jobs,
                    stoppedBy,
                    notRun,
                    unread && stoppedBy is null,
                    waiting is not null,
                    unexplained,
                    stoppedBy is not null && jobRecords.Count == 0,
                    Jobs(jobRecords, timeline),
                    waiting?.Id,
                    unread)
                {
                    Attempt = stage.Attempt,
                    ApprovalAskedAt = allChecks.Where(TimelineIndex.IsApprovalCheck).Min(r => r.StartTime),
                    ApprovalAnsweredAt = waiting is null ? allChecks.Where(TimelineIndex.IsApprovalCheck).Max(r => r.FinishTime) : null,
                };
            })];
    }

    /// <summary>
    /// The jobs of a stopped stage that never ran, from its job and phase records (<see cref="TimelineIndex.JobsOf"/>):
    /// its <c>Job</c> records that did not complete as succeeded or failed (pending, skipped, cancelled, abandoned, no
    /// result); when it has no <c>Job</c> record at all, each <c>Phase</c> that did not run counts as one job, named by
    /// the phase. In timeline order.
    /// </summary>
    public static IReadOnlyList<string> NotRun(IReadOnlyList<TimelineRecord> jobRecords)
    {
        ArgumentNullException.ThrowIfNull(jobRecords);
        var jobs = jobRecords.Where(TimelineIndex.IsJob).ToList();
        var units = jobs.Count > 0 ? jobs : [.. jobRecords.Where(TimelineIndex.IsPhase)];
        return [.. units
            .Where(r => !Ran(r))
            .OrderBy(r => r.Order ?? int.MaxValue)
            .Select(r => r.Name ?? r.Identifier ?? "Job")];
    }

    /// <summary>The muted line under a stopped stage whose run's timeline holds no job or phase record for it.</summary>
    public const string NoJobsRecordedLine =
        "No job of this stage was recorded in the run's timeline; open the run in the browser to see its jobs.";

    /// <summary>
    /// <see cref="NoJobsRecordedLine"/> for a run whose only stage is the implicit one (a pipeline without stages), which
    /// the app never names.
    /// </summary>
    public const string NoJobsRecordedImplicitLine =
        "No job of this run was recorded in its timeline; open the run in the browser to see its jobs.";

    /// <summary>
    /// Why a failed stage with no failed job and no check that explains it failed, as far as the timeline and the
    /// approvals tell (the most telling first): its approval could not be read, its approval has a status that is neither
    /// rejected nor timed out, a check ended with a result other than failed, its checks all passed, or no check was found.
    /// </summary>
    public static StageUnexplained Unexplained(
        IReadOnlyList<TimelineRecord> checks,
        IReadOnlyList<TimelineRecord> failedChecks,
        IReadOnlyDictionary<Guid, Approval> approvals,
        IReadOnlyDictionary<Guid, string> approvalErrors)
    {
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(failedChecks);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(approvalErrors);
        var approvalChecks = failedChecks.Where(TimelineIndex.IsApprovalCheck).ToList();
        if (approvalChecks.FirstOrDefault(c => !approvals.ContainsKey(c.Id)) is { } unread)
        {
            return new StageUnexplained(
                StageUnexplainedReason.ApprovalUnread,
                approvalErrors.GetValueOrDefault(unread.Id) ?? "it was not read");
        }

        if (approvalChecks.Select(c => approvals[c.Id]).FirstOrDefault() is { } approval)
        {
            return new StageUnexplained(StageUnexplainedReason.ApprovalStatus, StatusAsWritten(approval.Status));
        }

        if (failedChecks.Count > 0)
        {
            var check = failedChecks[0];
            return new StageUnexplained(
                StageUnexplainedReason.CheckResult,
                check.Result == TaskResult.Unknown ? "no result" : AsWritten(check.Result.ToString()),
                CheckName(check));
        }

        return checks.Any(TimelineIndex.IsCheck)
            ? new StageUnexplained(StageUnexplainedReason.ChecksPassed, null)
            : new StageUnexplained(StageUnexplainedReason.NoCheckFound, null);
    }

    /// <summary>
    /// The muted line under a failed stage nothing explains: <c>No job failed and no check was found in the run's
    /// timeline.</c>, <c>Its approval could not be read: …</c>, <c>Its approval's status is 'approved'.</c>
    /// </summary>
    public static string UnexplainedLine(StageUnexplained unexplained)
    {
        ArgumentNullException.ThrowIfNull(unexplained);
        return unexplained.Reason switch
        {
            StageUnexplainedReason.ApprovalUnread => $"No job failed. Its approval could not be read: {unexplained.Detail}",
            StageUnexplainedReason.ApprovalStatus => $"No job failed. Its approval's status is '{unexplained.Detail}', which the app does not read as rejected or timed out.",
            StageUnexplainedReason.CheckResult => $"No job failed. Its check '{unexplained.CheckName}' ended as '{unexplained.Detail}'.",
            StageUnexplainedReason.ChecksPassed => "No job failed, and none of its checks in the run's timeline failed.",
            StageUnexplainedReason.NoCheckFound => "No job failed and no check was found in the run's timeline.",
        };
    }

    // An approval's status as Azure DevOps names it: approved, pending, canceled; "a status the app does not know" for
    // one the client could not read.
    private static string StatusAsWritten(ApprovalStatus status) =>
        status == ApprovalStatus.Unknown ? "a status the app does not know" : AsWritten(status.ToString());

    // An enum name as Azure DevOps writes it in JSON: camel case (timedOut, succeededWithIssues).
    private static string AsWritten(string name) =>
        name.Length > 0 && char.IsUpper(name[0]) ? char.ToLowerInvariant(name[0]) + name[1..] : name;

    /// <summary>
    /// The ids of the approvals to read for a timeline: the approval checks of failed stages that did not pass. Reading
    /// them tells a rejected or timed-out approval from a failure (<see cref="StoppedBy"/>). With
    /// <paramref name="only"/>, just those of the stages it takes.
    /// </summary>
    public static IReadOnlyList<Guid> ApprovalChecksToRead(IReadOnlyList<TimelineRecord>? records, Func<TimelineRecord, bool>? only = null)
    {
        var timeline = new TimelineIndex(records);
        return [.. timeline.Stages
            .Where(r => r.State == TimelineRecordState.Completed && r.Result == TaskResult.Failed)
            .Where(r => only is null || only(r))
            .SelectMany(stage => FailedChecks(timeline.ChecksOf(stage)))
            .Where(TimelineIndex.IsApprovalCheck)
            .Select(r => r.Id)
            .Distinct()];
    }

    /// <summary>
    /// What a check that did not pass means for its stage, the one place this is decided: an approval check whose
    /// approval was rejected is <see cref="StageCheckOutcome.ApprovalRejected"/> (who, when, their comment and every
    /// approver's answer), one that timed out <see cref="StageCheckOutcome.ApprovalTimedOut"/>; any other check that
    /// failed is <see cref="StageCheckOutcome.CheckFailed"/> under its own name. Null when the app cannot tell (an
    /// approval check without its approval, or with another status): the stage then shows as failed.
    /// </summary>
    public static StageCheckSnapshot? StoppedBy(TimelineRecord check, Approval? approval)
    {
        ArgumentNullException.ThrowIfNull(check);
        var name = CheckName(check);
        if (!TimelineIndex.IsApprovalCheck(check))
        {
            return check.Result == TaskResult.Failed
                ? new StageCheckSnapshot(StageCheckOutcome.CheckFailed, name, null, check.FinishTime, null, [])
                : null;
        }

        if (approval is null)
        {
            return null;
        }

        var approvers = Approvers(approval);
        switch (approval.Status)
        {
            case ApprovalStatus.Rejected:
                var rejecting = approvers.FirstOrDefault(a => a.Status == ApproverStatus.Rejected);
                return new StageCheckSnapshot(
                    StageCheckOutcome.ApprovalRejected,
                    name,
                    rejecting is null ? null : rejecting.AnsweredBy ?? rejecting.Name,
                    rejecting?.At ?? approval.LastModifiedOn ?? check.FinishTime,
                    rejecting?.Comment,
                    approvers);
            case ApprovalStatus.TimedOut:
                return new StageCheckSnapshot(
                    StageCheckOutcome.ApprovalTimedOut, name, null, approval.LastModifiedOn ?? check.FinishTime, null, approvers);
            default:
                return null;
        }
    }

    /// <summary>
    /// The line under a stage a check stopped, when its approvers do not say it already (see
    /// <see cref="StageRow.From"/>): <c>Rejected by Alex Example · 14 Dec 10:12: Not before the freeze ends.</c>,
    /// <c>Approval timed out · 12 Dec 09:00</c>, <c>Check failed: Business hours</c>.
    /// </summary>
    public static string StoppedLine(StageCheckSnapshot check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var at = check.DecidedAt is { } time ? $" · {At(time)}" : string.Empty;
        return check.Outcome switch
        {
            StageCheckOutcome.ApprovalRejected =>
                $"Rejected by {check.DecidedBy ?? "an approver"}{at}{(check.Comment is { } comment ? $": {comment}" : string.Empty)}",
            StageCheckOutcome.ApprovalTimedOut => $"Approval timed out{at}: nobody approved it in time.",
            StageCheckOutcome.CheckFailed => $"Check failed: {check.CheckName}{at}",
        };
    }

    /// <summary>
    /// The checks of a stage that did not pass: Checkpoint.* records of it with a result other than passed, skipped or
    /// cancelled (a check is cancelled when another one failed). Their state is not required to be completed: on a stage
    /// that failed, a check that never says it finished is still worth reading (an approval's own status decides). Part
    /// of the slice's contract: the Deployments slice reads a deploy stage's checks the same way.
    /// </summary>
    public static IReadOnlyList<TimelineRecord> FailedChecks(IReadOnlyList<TimelineRecord> checks) =>
        [.. checks
            .Where(r => TimelineIndex.IsCheck(r)
                && r.Result is not (TaskResult.Succeeded or TaskResult.SucceededWithIssues or TaskResult.Skipped or TaskResult.Canceled))
            .OrderBy(r => r.Order ?? int.MaxValue)];

    // "Checkpoint.": what a check's type starts with before its kind (Checkpoint.Approval).
    private const int CheckTypePrefixLength = 11;

    private static string CheckName(TimelineRecord check) =>
        !string.IsNullOrWhiteSpace(check.Name) ? check.Name.Trim()
        : check.Type is { Length: > CheckTypePrefixLength } type ? type[CheckTypePrefixLength..]
        : "a check";

    // A job ran when it completed as succeeded or failed; skipped, cancelled, abandoned or never started means it did not.
    private static bool Ran(TimelineRecord job) =>
        job.State == TimelineRecordState.Completed
        && job.Result is TaskResult.Succeeded or TaskResult.SucceededWithIssues or TaskResult.Failed;

    /// <summary>
    /// The stages a rerun of the failed ones may run: the first failed stage and every one after it (Azure DevOps runs what
    /// depends on a stage again, and the timeline does not say what does).
    /// </summary>
    public static IEnumerable<StageSnapshot> StagesThatRunAgain(IReadOnlyList<StageSnapshot> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return stages.OrderBy(s => s.Order).SkipWhile(s => s.Result != StageResult.Failed);
    }

    private static StageState Map(TimelineRecordState state) => state switch
    {
        TimelineRecordState.Pending => StageState.Pending,
        TimelineRecordState.InProgress => StageState.Running,
        TimelineRecordState.Completed => StageState.Completed,
        _ => StageState.Unknown,
    };

    private static StageResult Map(TaskResult result) => result switch
    {
        TaskResult.Succeeded => StageResult.Succeeded,
        TaskResult.SucceededWithIssues => StageResult.SucceededWithIssues,
        TaskResult.Failed => StageResult.Failed,
        TaskResult.Canceled => StageResult.Canceled,
        TaskResult.Skipped => StageResult.Skipped,
        TaskResult.Abandoned => StageResult.Abandoned,
        _ => StageResult.Unknown,
    };

    private static string? FirstError(TimelineRecord job, TimelineIndex timeline)
    {
        static string? ErrorOf(TimelineRecord record) =>
            (record.Issues ?? []).FirstOrDefault(i => i.Type == IssueType.Error && !string.IsNullOrWhiteSpace(i.Message))?.Message?.Trim();

        return ErrorOf(job)
            ?? timeline.Descendants(job.Id).OrderBy(r => r.Order ?? int.MaxValue).Select(ErrorOf).FirstOrDefault(e => e is not null);
    }
}
