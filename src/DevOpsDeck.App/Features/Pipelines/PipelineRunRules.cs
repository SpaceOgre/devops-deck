using System.Globalization;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Which of my runs show and how: the running ones, and the completed ones that did not succeed within the last
/// <see cref="RecentDays"/> days unless a later run of the same pipeline on the same branch succeeded. Also what a run's
/// row and detail pane say (state, stage badge, branch, times). Its stages come from its timeline
/// (<c>PipelineRunRules.Stages.cs</c>) and its approvers from their approval (<c>PipelineRunRules.Approvers.cs</c>).
/// </summary>
public static partial class PipelineRunRules
{
    /// <summary>How many days a completed run that did not succeed stays on the list after it finished, unless the user chose otherwise.</summary>
    public const int RecentDays = 3;

    /// <summary>The most runs shown (running first). Runs the user hid do not count against it.</summary>
    public const int MaxRuns = 25;

    /// <summary>
    /// The runs to show, from my not-completed runs (<paramref name="active"/>) and my runs that completed recently
    /// (<paramref name="completed"/>, successes included, so they can replace older failures): running first (newest
    /// queued first), then the failed, cancelled and partially succeeded ones that still matter (<see cref="Failures"/>),
    /// newest finished first, at most <see cref="MaxRuns"/> not counting the hidden ones, which are all kept.
    /// </summary>
    /// <param name="active">My runs that have not completed.</param>
    /// <param name="completed">My runs that completed recently, successes included.</param>
    /// <param name="now">The clock.</param>
    /// <param name="days">How many days a failure stays.</param>
    /// <param name="isClosed">Whether a pull request is completed or abandoned; null: none is known to be.</param>
    /// <param name="isHidden">Whether the user hid a run; null: none is.</param>
    /// <param name="deployPipelines">The pipelines that deploy (<see cref="IsReplaced"/>); null: none.</param>
    /// <param name="rejected">The runs known to be rejected whose stages the snapshots here do not carry; null: none.</param>
    public static IReadOnlyList<PipelineRunSnapshot> Select(
        IEnumerable<PipelineRunSnapshot> active,
        IReadOnlyList<PipelineRunSnapshot> completed,
        DateTimeOffset now,
        int days = RecentDays,
        Func<int, bool>? isClosed = null,
        Func<PipelineRunSnapshot, bool>? isHidden = null,
        IReadOnlySet<int>? deployPipelines = null,
        IReadOnlySet<int>? rejected = null)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(completed);
        var running = active
            .Where(r => r.IsActive)
            .OrderByDescending(r => r.QueuedAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => r.Id)
            .ToList();
        var failed = Failures(running, completed, now, days, deployPipelines, rejected)
            .Where(r => r.PullRequestId is not { } pr || isClosed?.Invoke(pr) != true);
        var shown = 0;
        return [.. running.Concat(failed).DistinctBy(r => r.Id).Where(r => isHidden?.Invoke(r) == true || ++shown <= MaxRuns)];
    }

    /// <summary>
    /// The completed runs that did not succeed, finished within <paramref name="days"/> days and were not replaced by a
    /// newer run (<see cref="IsReplaced"/>), newest finished first. Whether their pull request is closed is not looked at.
    /// </summary>
    public static IEnumerable<PipelineRunSnapshot> Failures(
        IReadOnlyList<PipelineRunSnapshot> active,
        IReadOnlyList<PipelineRunSnapshot> completed,
        DateTimeOffset now,
        int days = RecentDays,
        IReadOnlySet<int>? deployPipelines = null,
        IReadOnlySet<int>? rejected = null)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(completed);
        var since = now - TimeSpan.FromDays(days);
        var newer = completed.Concat(active).ToList();
        return completed
            .Where(r => !r.IsActive && r.Result != RunResult.Succeeded && r.FinishedAt >= since)
            .Where(r => !IsReplaced(r, newer, deployPipelines, rejected))
            .OrderByDescending(r => r.FinishedAt)
            .ThenByDescending(r => r.Id);
    }

    /// <summary>
    /// Whether a later run (queued after it) of the same pipeline on the same branch makes the failure no longer the one
    /// to act on. For most pipelines: it is queued or running, succeeded or failed; a cancelled, partially succeeded or
    /// rejected one replaces nothing (a rejected one still replaces an older rejected one). For a pipeline that deploys
    /// (<paramref name="deployPipelines"/>) the same branch or tag can go to several environments, so the later run must
    /// also have been queued with the same template parameters and be going or have succeeded; where the parameters are
    /// not known, nothing replaces it.
    /// </summary>
    public static bool IsReplaced(
        PipelineRunSnapshot run,
        IEnumerable<PipelineRunSnapshot> others,
        IReadOnlySet<int>? deployPipelines = null,
        IReadOnlySet<int>? rejected = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(others);
        var deploys = deployPipelines?.Contains(run.PipelineId) == true;
        if (deploys && run.ParametersKey is null)
        {
            return false;
        }

        bool Rejected(PipelineRunSnapshot r) => r.IsRejected || rejected?.Contains(r.Id) == true;
        return others.Any(o => o.Id != run.Id
            && o.PipelineId == run.PipelineId
            && string.Equals(o.SourceBranch, run.SourceBranch, StringComparison.OrdinalIgnoreCase)
            && IsLater(o, run)
            && (deploys
                ? (o.IsActive || o.Result == RunResult.Succeeded) && string.Equals(o.ParametersKey, run.ParametersKey, StringComparison.Ordinal)
                : o.IsActive || o.Result == RunResult.Succeeded || (o.Result == RunResult.Failed && (!Rejected(o) || Rejected(run)))));
    }

    /// <summary>The run's dot: running, waiting (queued), failed, warning (partially succeeded), neutral (cancelled).</summary>
    public static StatusKind Status(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.State switch
        {
            RunState.Running or RunState.Cancelling => StatusKind.Running,
            RunState.Queued or RunState.Postponed => StatusKind.Waiting,
            RunState.Completed => run.Result switch
            {
                RunResult.Succeeded => StatusKind.Succeeded,
                RunResult.Failed => FailedStatus(run),
                RunResult.PartiallySucceeded => StatusKind.Waiting,
                _ => StatusKind.Neutral,
            },
            _ => StatusKind.Neutral,
        };
    }

    /// <summary>
    /// A failed run's dot: failed when a job failed (or the stages are not known); neutral when approvers rejected every
    /// failed stage (a decision, like a cancel); waiting (a warning) when only checks stopped it (a timed-out approval, a
    /// failed check), since no job failed.
    /// </summary>
    private static StatusKind FailedStatus(PipelineRunSnapshot run) => run.FailedStages switch
    {
        { Count: > 0 } failed when failed.All(s => s.IsRejected) => StatusKind.Neutral,
        { Count: > 0 } failed when failed.All(s => s.StoppedBy is not null) => StatusKind.Waiting,
        _ => StatusKind.Failed,
    };

    /// <summary>The run's state and result in words: <c>Running</c>, <c>Queued</c>, <c>Failed</c>, <c>Partially succeeded</c>.</summary>
    public static string StateText(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.State switch
        {
            RunState.Queued => "Queued",
            RunState.Running => "Running",
            RunState.Cancelling => "Cancelling",
            RunState.Postponed => "Postponed",
            RunState.Completed => run.Result switch
            {
                RunResult.Succeeded => "Succeeded",
                RunResult.PartiallySucceeded => "Partially succeeded",
                RunResult.Failed => "Failed",
                RunResult.Canceled => "Cancelled",
                RunResult.None => "Completed without a result",
                _ => "Completed with a result the app does not know",
            },
            _ => "A status the app does not know",
        };
    }

    /// <summary>
    /// The stage the row names: the stage in progress while the run is active, else the first failed stage; null
    /// without a timeline or without such a stage.
    /// </summary>
    public static StageSnapshot? StageOfNote(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var stages = run.Stages ?? [];
        return run.IsActive
            ? stages.FirstOrDefault(s => s.State == StageState.Running || s.AwaitingApproval)
            : stages.FirstOrDefault(s => s.Result == StageResult.Failed);
    }

    /// <summary>
    /// The row's stage badge: the stage in progress (running tone); a rejected stage as <c>Deploy to Prod rejected</c>
    /// (neutral: a decision, not a failure); a stage a check stopped as <c>Deploy to Prod: approval timed out</c> or
    /// <c>…: check failed</c> (warning); else the failed stage's name (failed tone). Empty without such a stage.
    /// A run whose only stage is the implicit one (<see cref="PipelineRunSnapshot.HasOnlyImplicitStage"/>) never names
    /// it: the running or first failed job instead, <c>Waiting for approval</c>, <c>Rejected</c>, <c>Approval timed out</c>
    /// or <c>Check failed</c>, and no badge when no job says more than the row's state.
    /// </summary>
    public static (string Text, BadgeTone Tone) StageBadge(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (StageOfNote(run) is not { } stage)
        {
            return (string.Empty, BadgeTone.Neutral);
        }

        var shown = run.HasOnlyImplicitStage ? null : stage.Name;
        if (run.IsActive)
        {
            return stage.AwaitingApproval
                ? (shown is null ? "Waiting for approval" : $"{shown}: waiting for approval", BadgeTone.Waiting)
                : (shown ?? RunningJob(stage)?.Name) is { } running ? (running, BadgeTone.Running) : (string.Empty, BadgeTone.Neutral);
        }

        return stage.StoppedBy switch
        {
            null => (shown ?? FirstFailedJob(stage)) is { } failed ? (failed, BadgeTone.Failed) : (string.Empty, BadgeTone.Neutral),
            { Outcome: StageCheckOutcome.ApprovalRejected } => (shown is null ? "Rejected" : $"{shown} rejected", BadgeTone.Neutral),
            { Outcome: StageCheckOutcome.ApprovalTimedOut } => (shown is null ? "Approval timed out" : $"{shown}: approval timed out", BadgeTone.Waiting),
            _ => (shown is null ? "Check failed" : $"{shown}: check failed", BadgeTone.Waiting),
        };
    }

    /// <summary>
    /// The badge's tooltip: <c>Stage: Deploy to Prod</c>; for a run whose only stage is the implicit one, <c>Job: Check
    /// links</c> when the badge names a job, else the badge's own words (<c>Waiting for approval</c>, <c>Rejected</c>…);
    /// empty without a badge.
    /// </summary>
    public static string StageBadgeToolTip(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var (text, _) = StageBadge(run);
        if (text.Length == 0 || StageOfNote(run) is not { } stage)
        {
            return string.Empty;
        }

        if (!run.HasOnlyImplicitStage)
        {
            return $"Stage: {text}";
        }

        var namesJob = run.IsActive ? !stage.AwaitingApproval : stage.StoppedBy is null;
        return namesJob ? $"Job: {text}" : text;
    }

    /// <summary>
    /// What a notification or a row says failed in a completed run: its first failed stage's name, or for a run whose only
    /// stage is the implicit one, its first failed job's; null when there is none.
    /// </summary>
    public static string? FailedName(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.FailedStages is not [var first, ..] ? null
            : run.HasOnlyImplicitStage ? FirstFailedJob(first)
            : first.Name;
    }

    // A stage's job in progress, first in order; null when none is.
    private static JobSnapshot? RunningJob(StageSnapshot stage) =>
        (stage.Jobs ?? []).Where(j => j.State == StageState.Running).OrderBy(j => j.Order).FirstOrDefault();

    // A stage's first failed job's name; null when none failed.
    private static string? FirstFailedJob(StageSnapshot stage) => stage.FailedJobs is [var job, ..] ? job.Name : null;

    /// <summary>
    /// The stage badge's compact form, for a narrow row: <c>Approval</c> for a stage waiting for one, <c>Rejected</c>,
    /// <c>Timed out</c> or <c>Check failed</c> for a stage a check stopped, else the stage's name (the job's for a run whose
    /// only stage is the implicit one, as <see cref="StageBadge"/>); empty without a badge.
    /// The tone is <see cref="StageBadge"/>'s.
    /// </summary>
    public static string StageBadgeCompact(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (StageOfNote(run) is not { } stage)
        {
            return string.Empty;
        }

        var shown = run.HasOnlyImplicitStage ? null : stage.Name;
        if (run.IsActive)
        {
            return stage.AwaitingApproval ? "Approval" : shown ?? RunningJob(stage)?.Name ?? string.Empty;
        }

        return stage.StoppedBy switch
        {
            null => shown ?? FirstFailedJob(stage) ?? string.Empty,
            { Outcome: StageCheckOutcome.ApprovalRejected } => "Rejected",
            { Outcome: StageCheckOutcome.ApprovalTimedOut } => "Timed out",
            _ => "Check failed",
        };
    }

    /// <summary>
    /// The branch as the row and the detail pane show it: <c>main</c> for <c>refs/heads/main</c>, <c>v1.2</c> for
    /// <c>refs/tags/v1.2</c>, <c>!4821</c> for a pull request run, anything else without <c>refs/</c>.
    /// </summary>
    public static string BranchText(string? sourceBranch, int? pullRequestId)
    {
        if (pullRequestId is { } id)
        {
            return $"!{id.ToString(CultureInfo.InvariantCulture)}";
        }

        var branch = sourceBranch ?? string.Empty;
        foreach (var prefix in (string[])[GitRefs.HeadsPrefix, GitRefs.TagsPrefix, "refs/"])
        {
            if (branch.StartsWith(prefix, StringComparison.Ordinal))
            {
                return branch[prefix.Length..];
            }
        }

        return branch;
    }

    /// <summary>The pull request of a pull request run: from <c>refs/pull/{id}/merge</c>.</summary>
    public static int? PullRequestId(string? sourceBranch) =>
        sourceBranch is not null && PullRequestRef().Match(sourceBranch) is { Success: true } match
            && int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? id
                : null;

    /// <summary>
    /// The commit as the detail panes show it: its first 8 characters and its message's first line when the run carries
    /// it (<c>3f9c2a1b · Fix the receipts</c>); empty without a commit.
    /// </summary>
    public static string CommitText(PipelineRunSnapshot? run)
    {
        if (run?.Commit is not { } commit)
        {
            return string.Empty;
        }

        var shortId = commit.Length > 8 ? commit[..8] : commit;
        return run.CommitMessage is { } message ? $"{shortId} · {message}" : shortId;
    }

    /// <summary>The time the row's age counts from: the start (else the queue time) while active, else the finish.</summary>
    public static DateTimeOffset? AgeFrom(PipelineRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.IsActive ? run.StartedAt ?? run.QueuedAt : run.FinishedAt ?? run.StartedAt ?? run.QueuedAt;
    }

    /// <summary>How long it ran (to <paramref name="now"/> while running): <c>4m 12s</c>, <c>1h 5m</c>; empty before it started.</summary>
    public static string Duration(PipelineRunSnapshot run, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Duration(run.StartedAt, run.FinishedAt, now);
    }

    /// <summary>How long something ran from <paramref name="started"/> (to <paramref name="now"/> while not finished); empty before it started.</summary>
    public static string Duration(DateTimeOffset? started, DateTimeOffset? finished, DateTimeOffset now)
    {
        if (started is not { } start)
        {
            return string.Empty;
        }

        var span = (finished ?? now) - start;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalHours >= 1
            ? $"{((int)span.TotalHours).ToString(CultureInfo.InvariantCulture)}h {span.Minutes.ToString(CultureInfo.InvariantCulture)}m"
            : span.TotalMinutes >= 1
                ? $"{span.Minutes.ToString(CultureInfo.InvariantCulture)}m {span.Seconds.ToString(CultureInfo.InvariantCulture)}s"
                : $"{span.Seconds.ToString(CultureInfo.InvariantCulture)}s";
    }

    /// <summary>The reason in words.</summary>
    public static string ReasonText(BuildReason reason) => reason switch
    {
        BuildReason.Manual or BuildReason.UserCreated => "Manual",
        BuildReason.IndividualCI or BuildReason.BatchedCI => "Push",
        BuildReason.PullRequest => "Pull request",
        BuildReason.Schedule or BuildReason.ScheduleForced => "Schedule",
        BuildReason.BuildCompletion => "Another pipeline completed",
        BuildReason.ResourceTrigger => "Resource trigger",
        BuildReason.ValidateShelveset or BuildReason.CheckInShelveset => "Shelveset",
        BuildReason.None => "None given",
        _ => "A reason the app does not know",
    };

    public static RunState Map(BuildStatus status) => status switch
    {
        BuildStatus.NotStarted => RunState.Queued,
        BuildStatus.InProgress => RunState.Running,
        BuildStatus.Cancelling => RunState.Cancelling,
        BuildStatus.Postponed => RunState.Postponed,
        BuildStatus.Completed => RunState.Completed,
        _ => RunState.Unknown,
    };

    public static RunResult Map(BuildResult result) => result switch
    {
        BuildResult.None => RunResult.None,
        BuildResult.Succeeded => RunResult.Succeeded,
        BuildResult.PartiallySucceeded => RunResult.PartiallySucceeded,
        BuildResult.Failed => RunResult.Failed,
        BuildResult.Canceled => RunResult.Canceled,
        _ => RunResult.Unknown,
    };

    /// <summary>A moment as the detail pane shows it, in local time: <c>14 Dec 10:12</c>.</summary>
    public static string At(DateTimeOffset time) => time.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="candidate"/> was queued after <paramref name="run"/>; the higher id when their times are the same or not known.</summary>
    internal static bool IsLater(PipelineRunSnapshot candidate, PipelineRunSnapshot run) =>
        candidate.QueuedAt is { } a && run.QueuedAt is { } b && a != b ? a > b : candidate.Id > run.Id;

    [GeneratedRegex(@"^refs/pull/(\d+)/", RegexOptions.CultureInvariant)]
    private static partial Regex PullRequestRef();
}
