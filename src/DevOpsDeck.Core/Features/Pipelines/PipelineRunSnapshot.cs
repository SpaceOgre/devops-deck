using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Where a run is: queued, running, cancelling, completed.</summary>
public enum RunState
{
    /// <summary>A status the app does not know; shown as such, never hidden.</summary>
    Unknown,
    Queued,
    Running,
    Cancelling,
    Postponed,
    Completed,
}

/// <summary>How a completed run ended.</summary>
public enum RunResult
{
    /// <summary>No result yet (not completed).</summary>
    None,
    Succeeded,
    PartiallySucceeded,
    Failed,
    Canceled,

    /// <summary>A result the app does not know; shown as such, never hidden.</summary>
    Unknown,
}

/// <summary>Where a stage is.</summary>
public enum StageState
{
    Unknown,
    Pending,
    Running,
    Completed,
}

/// <summary>How a stage (or job) ended.</summary>
public enum StageResult
{
    /// <summary>No result yet.</summary>
    None,
    Succeeded,
    SucceededWithIssues,
    Failed,
    Canceled,
    Skipped,
    Abandoned,

    /// <summary>A result the app does not know.</summary>
    Unknown,
}

/// <summary>A pipeline run as the slice keeps it (cached as JSON; never the DTO).</summary>
/// <param name="Id">The build id.</param>
/// <param name="PipelineId">The pipeline (definition) id.</param>
/// <param name="Pipeline">The pipeline's name.</param>
/// <param name="RunName">The run's number or name: <c>20261214.3</c>.</param>
/// <param name="State">Queued, running, cancelling, completed.</param>
/// <param name="Result">How it ended; <see cref="RunResult.None"/> while it runs.</param>
/// <param name="SourceBranch">The branch as Azure DevOps names it: <c>refs/heads/main</c>, <c>refs/pull/4821/merge</c>.</param>
/// <param name="PullRequestId">The pull request a pull request run validates, else null.</param>
/// <param name="Commit">The commit it built, else null.</param>
/// <param name="CommitMessage">The commit message's first line when the run carries it, else null.</param>
/// <param name="RequestedFor">Who it was queued for.</param>
/// <param name="Reason">Why it ran, in words: <c>Push</c>, <c>Pull request</c>, <c>Manual</c>.</param>
/// <param name="QueuedAt">When it was queued.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="FinishedAt">When it finished.</param>
/// <param name="WebUrl">Its results page as Azure DevOps links it, else null.</param>
/// <param name="Stages">Its stages from the timeline in order; null when the timeline is not loaded.</param>
/// <param name="RequestedForId">The identity id of who it was queued for, when sent.</param>
/// <param name="RequestedForDescriptor">Their subject descriptor, what their picture is read by, when sent.</param>
public sealed record PipelineRunSnapshot(
    int Id,
    int PipelineId,
    string Pipeline,
    string RunName,
    RunState State,
    RunResult Result,
    string SourceBranch,
    int? PullRequestId,
    string? Commit,
    string? CommitMessage,
    string RequestedFor,
    string Reason,
    DateTimeOffset? QueuedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    string? WebUrl,
    IReadOnlyList<StageSnapshot>? Stages,
    string? RequestedForId = null,
    string? RequestedForDescriptor = null)
{
    /// <summary>A hash of the template parameters the run was queued with, as the list gives them; null: it gives none.</summary>
    public string? ParametersKey { get; init; }
    /// <summary>The repository it built, when sent: what "Send to Claude" finds the linked folder by.</summary>
    public BuildRunRepository? Repository { get; init; }

    /// <summary>Whether it has not completed (queued, running, cancelling): the "Running" group.</summary>
    [JsonIgnore]
    public bool IsActive => State != RunState.Completed;

    /// <summary>The pipeline and run, as the app names a run: <c>orders-api CI 20261214.3</c>.</summary>
    [JsonIgnore]
    public string Name => $"{Pipeline} {RunName}";

    /// <summary>The stages whose result is failed, in order (empty when the timeline is not loaded), rejected ones included.</summary>
    [JsonIgnore]
    public IReadOnlyList<StageSnapshot> FailedStages => [.. (Stages ?? []).Where(s => s.Result == StageResult.Failed)];

    /// <summary>Whether the timeline and every failed approval check were read.</summary>
    [JsonIgnore]
    public bool HasCompleteStages => Stages is { } stages && !stages.Any(s => s.ApprovalUnread);

    /// <summary>
    /// Whether it ended only because approvers rejected it: completed, with failed stages that were all rejected. Such a
    /// run is not a failure to fix, so it shows apart from the failed ones.
    /// </summary>
    [JsonIgnore]
    public bool IsRejected => !IsActive && FailedStages is { Count: > 0 } failed && failed.All(s => s.IsRejected);

    /// <summary>
    /// Whether its only stage is the implicit one Azure DevOps makes for a pipeline whose YAML has no stages
    /// (<see cref="StageSnapshot.IsImplicit"/>): the app then never shows the stage level, only the jobs.
    /// </summary>
    [JsonIgnore]
    public bool HasOnlyImplicitStage => Stages is [{ IsImplicit: true }];
}

/// <summary>One stage of a run, from its timeline.</summary>
/// <param name="Name">The name shown.</param>
/// <param name="RefName">The reference name a rerun is sent to (the record's <c>identifier</c>), else the name.</param>
/// <param name="Order">Its place in the run.</param>
/// <param name="State">Pending, running, completed.</param>
/// <param name="Result">How it ended.</param>
/// <param name="FailedJobs">Its failed jobs, each with its first error.</param>
/// <param name="StoppedBy">
/// The check that stopped it before its jobs ran (a rejected or timed-out approval, a failed check); null when no check
/// did, or when the app cannot tell (then it shows as failed). Optional, so a snapshot cached before it still reads.
/// </param>
/// <param name="NotRunJobs">The jobs that never ran because a check stopped the stage; null or empty for none.</param>
/// <param name="CheckUnread">
/// A failed approval check whose approval could not be read: the stage shows as failed, and the timeline is read again
/// on the next refresh instead of being kept.
/// </param>
/// <param name="AwaitingApproval">Not finished, with an approval check in progress: it waits for an approver.</param>
/// <param name="WaitingApprovalId">
/// The approval it waits for: the id of its approval check in progress (the <c>Checkpoint.Approval</c> record's id, which
/// is the approval's: see "Quirks found"), or null.
/// </param>
/// <param name="Unexplained">
/// For a failed stage with no failed job that no check explains: why the app cannot tell what stopped it; else null.
/// </param>
/// <param name="NoJobsRecorded">
/// A check stopped it and the run's timeline holds no job or phase record for it, so no job can be listed as not run.
/// </param>
/// <param name="Jobs">
/// Every job of the stage (its <c>Job</c> records) with its steps and their log ids, in timeline order; null in a snapshot
/// cached before jobs were kept.
/// </param>
/// <param name="ApprovalUnread">A failed approval check whose approval could not be read, even if another check explains the stop.</param>
public sealed record StageSnapshot(
    string Name,
    string RefName,
    int Order,
    StageState State,
    StageResult Result,
    IReadOnlyList<FailedJobSnapshot> FailedJobs,
    StageCheckSnapshot? StoppedBy = null,
    IReadOnlyList<string>? NotRunJobs = null,
    bool CheckUnread = false,
    bool AwaitingApproval = false,
    StageUnexplained? Unexplained = null,
    bool NoJobsRecorded = false,
    IReadOnlyList<JobSnapshot>? Jobs = null,
    Guid? WaitingApprovalId = null,
    bool ApprovalUnread = false)
{
    /// <summary>Which run of the stage this is, from 1; 0 when it is not known (a snapshot cached by an older version).</summary>
    public int Attempt { get; init; }

    /// <summary>When the stage's approval was asked for, and when it was answered (null while it waits).</summary>
    public DateTimeOffset? ApprovalAskedAt { get; init; }

    public DateTimeOffset? ApprovalAnsweredAt { get; init; }

    /// <summary>Whether an approver rejected it: a decision, not a failure.</summary>
    [JsonIgnore]
    public bool IsRejected => StoppedBy?.Outcome == StageCheckOutcome.ApprovalRejected;

    /// <summary>
    /// Whether it is the implicit stage of a pipeline whose YAML has no stages (<see cref="PipelineRunRules.IsImplicitStage"/>).
    /// Actions still use it (its <see cref="RefName"/>); only what is shown leaves it out.
    /// </summary>
    [JsonIgnore]
    public bool IsImplicit => PipelineRunRules.IsImplicitStage(RefName);
}

/// <summary>Why the app cannot tell what stopped a failed stage with no failed job.</summary>
public enum StageUnexplainedReason
{
    /// <summary>The run's timeline holds no check for the stage.</summary>
    NoCheckFound,

    /// <summary>The stage has checks, and none of them failed.</summary>
    ChecksPassed,

    /// <summary>Its approval could not be read (the detail is the safe error message).</summary>
    ApprovalUnread,

    /// <summary>Its approval's status is neither rejected nor timed out (the detail is the status as Azure DevOps names it).</summary>
    ApprovalStatus,

    /// <summary>A check did not pass with a result other than failed (the detail is the result).</summary>
    CheckResult,
}

/// <summary>Why a failed stage is not explained, for the muted line under it (<see cref="PipelineRunRules.UnexplainedLine"/>).</summary>
/// <param name="Reason">Which of the cases it is.</param>
/// <param name="Detail">The error message, the approval's status or the check's result; null for the others.</param>
/// <param name="CheckName">The check, for <see cref="StageUnexplainedReason.CheckResult"/>.</param>
public sealed record StageUnexplained(StageUnexplainedReason Reason, string? Detail, string? CheckName = null);

/// <summary>How a check stopped a stage.</summary>
public enum StageCheckOutcome
{
    /// <summary>An approver rejected it.</summary>
    ApprovalRejected,

    /// <summary>Nobody approved it in time.</summary>
    ApprovalTimedOut,

    /// <summary>Another check failed (branch control, business hours, …): shown by its name, as written.</summary>
    CheckFailed,
}

/// <summary>The check that stopped a stage, and for an approval who answered how.</summary>
/// <param name="Outcome">Rejected, timed out, or another check failed.</param>
/// <param name="CheckName">The check's name as the timeline gives it: <c>Approval</c>, <c>Business hours</c>.</param>
/// <param name="DecidedBy">Who rejected it; null otherwise.</param>
/// <param name="DecidedAt">When it was rejected or timed out.</param>
/// <param name="Comment">The rejecting approver's comment.</param>
/// <param name="Approvers">Every approver with their own status (an approval only), in the approval's order.</param>
public sealed record StageCheckSnapshot(
    StageCheckOutcome Outcome,
    string CheckName,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? Comment,
    IReadOnlyList<ApproverSnapshot> Approvers);

/// <summary>One approver of an approval and their own answer.</summary>
/// <param name="Name">The approver (a person or a group), or who answered for a group.</param>
/// <param name="Id">The assigned approver's identity id, when given.</param>
/// <param name="IsGroup">Whether the assigned approver is a group.</param>
/// <param name="Status">Their answer.</param>
/// <param name="Comment">Their comment, as written.</param>
/// <param name="At">When they answered.</param>
/// <param name="AnsweredBy">Who answered for a group (a member), else null.</param>
/// <param name="AnsweredById">That member's identity id (or the approver's own when they answered), else null.</param>
/// <param name="Descriptor">The assigned approver's subject descriptor, what their picture is read by, when given.</param>
/// <param name="AnsweredByDescriptor">The subject descriptor of who answered, when given.</param>
public sealed record ApproverSnapshot(
    string Name,
    string? Id,
    bool IsGroup,
    ApproverStatus Status,
    string? Comment,
    DateTimeOffset? At,
    string? AnsweredBy = null,
    string? AnsweredById = null,
    string? Descriptor = null,
    string? AnsweredByDescriptor = null);

/// <summary>An approver's answer (an approval step's status).</summary>
public enum ApproverStatus
{
    /// <summary>A status the app does not know; shown as such.</summary>
    Unknown,
    Pending,

    /// <summary>Not their turn yet (approvers in sequence).</summary>
    NotYet,
    Approved,
    Rejected,
    Skipped,
    Canceled,
    TimedOut,
}

/// <summary>A failed job and the first error it logged.</summary>
/// <param name="Name">The job's name.</param>
/// <param name="Error">The first error message, as plain text; null when it logged none.</param>
public sealed record FailedJobSnapshot(string Name, string? Error);

/// <summary>One job of a stage, from the run's timeline: its state, its steps and its log.</summary>
/// <param name="Id">The job's timeline record id (the web's <c>j=</c>).</param>
/// <param name="Name">The job's name.</param>
/// <param name="Order">Its place among the stage's jobs.</param>
/// <param name="State">Pending, running, completed.</param>
/// <param name="Result">How it ended (<see cref="StageResult.None"/> before).</param>
/// <param name="StartTime">When it started.</param>
/// <param name="FinishTime">When it finished.</param>
/// <param name="LogId">Its whole log's id, once it has one.</param>
/// <param name="Error">Its first error message, as plain text; null when it logged none.</param>
/// <param name="Steps">Its steps (the timeline's <c>Task</c> records under it), in order.</param>
public sealed record JobSnapshot(
    Guid Id,
    string Name,
    int Order,
    StageState State,
    StageResult Result,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    int? LogId,
    string? Error,
    IReadOnlyList<StepSnapshot> Steps);

/// <summary>One step of a job (a task record): its state and its log.</summary>
/// <param name="Id">The step's timeline record id (the web's <c>t=</c>).</param>
/// <param name="Name">The step's name.</param>
/// <param name="Order">Its place in the job.</param>
/// <param name="State">Pending, running, completed.</param>
/// <param name="Result">How it ended (<see cref="StageResult.None"/> before).</param>
/// <param name="StartTime">When it started.</param>
/// <param name="FinishTime">When it finished.</param>
/// <param name="LogId">Its log's id; null when it has none (it never ran, or was skipped).</param>
public sealed record StepSnapshot(
    Guid Id,
    string Name,
    int Order,
    StageState State,
    StageResult Result,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    int? LogId);

/// <summary>What was last read about the pull request of a failed run.</summary>
/// <param name="Id">The pull request.</param>
/// <param name="State">
/// Completed cannot change; abandoned can be reactivated, so it is read again after a day; open is read again after
/// five minutes.
/// </param>
/// <param name="ReadAt">When that was read.</param>
public sealed record PullRequestLook(int Id, PullRequestLookState State, DateTimeOffset ReadAt);

/// <summary>A <see cref="PullRequestLook"/>'s answer. A pull request that could not be read is remembered as open.</summary>
public enum PullRequestLookState
{
    Open,
    Completed,
    Abandoned,
}
/// <summary>What one refresh reads: my runs to show, running first, newest first.</summary>
/// <param name="Runs">The runs, at most <see cref="PipelineRunRules.MaxRuns"/>.</param>
/// <param name="StageVersion">
/// What the runs' <see cref="StageSnapshot"/>s hold, as <see cref="CurrentStageVersion"/> was when they were read. A list
/// cached by an older version of the app reads as 0 (the property is absent), so its stages are neither reused by the
/// next refresh nor shown.
/// </param>
public sealed record PipelineRunList(
    IReadOnlyList<PipelineRunSnapshot> Runs, int StageVersion = 0, IReadOnlyList<PullRequestLook>? PullRequests = null)
{
    /// <summary>
    /// Whether the completed runs read were as many as were asked for, so failed runs older than the oldest of them,
    /// still inside the chosen days, may be missing.
    /// </summary>
    public bool OlderNotRead { get; init; }

    /// <summary>
    /// The meaning of a cached <see cref="StageSnapshot"/>: bump it whenever what a stage snapshot holds or how it is
    /// worked out from the timeline changes, so stages cached before are read again instead of kept. 1: checks, jobs
    /// that did not run and the reason a failed stage is not explained. 2: jobs that did not run are also found through
    /// phases without jobs and records linked by identifier, and a stopped stage says when none was recorded. 3: a
    /// stopped stage's approvers carry their subject descriptors (<see cref="ApproverSnapshot.Descriptor"/>), so their
    /// pictures show. 4: every job of a stage with its steps and their log ids (<see cref="StageSnapshot.Jobs"/>). 5: a
    /// stage waiting for an approval carries the approval's id (<see cref="StageSnapshot.WaitingApprovalId"/>), its link.
    /// 6: an unread approval is recorded even when another check explains the stop (<see cref="StageSnapshot.ApprovalUnread"/>).
    /// 7: what it changed was not written down here. 8: which attempt of the stage it is (<see cref="StageSnapshot.Attempt"/>).
    /// </summary>
    public const int CurrentStageVersion = 8;

    public static PipelineRunList Empty { get; } = new([], CurrentStageVersion);

    /// <summary>Whether its stages were worked out the way this version of the app does.</summary>
    [JsonIgnore]
    public bool HasCurrentStages => StageVersion == CurrentStageVersion;

    /// <summary>The list as it may be shown: with its stages when they are current, else without (to be read again).</summary>
    public PipelineRunList WithCurrentStagesOnly() =>
        HasCurrentStages ? this : this with { Runs = [.. Runs.Select(r => r with { Stages = null })], StageVersion = CurrentStageVersion };
}

/// <summary>Whether two reads of a stage hold the same.</summary>
public static class StageReads
{
    /// <summary>
    /// Whether <paramref name="a"/> and <paramref name="b"/> say the same, their jobs and steps too: as they would be cached,
    /// since a record compares its lists by reference, and what a stage holds later is then compared as well.
    /// </summary>
    public static bool AreSame(StageSnapshot a, StageSnapshot b) =>
        ReferenceEquals(a, b)
        || JsonSerializer.SerializeToUtf8Bytes(a, PipelinesJsonContext.Default.StageSnapshot).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b, PipelinesJsonContext.Default.StageSnapshot));
}

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(PipelineRunList))]
[JsonSerializable(typeof(ProjectPipelineRunList))]
internal sealed partial class PipelinesJsonContext : JsonSerializerContext;
