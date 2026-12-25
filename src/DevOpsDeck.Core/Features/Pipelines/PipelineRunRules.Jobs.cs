using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A stage's jobs and their steps, from the run's timeline: which jobs the pane shows at once (those that need a look) and
/// which stay behind one collapsed line, the step a job opens at, and where a step's log is in the browser.
/// </summary>
public static partial class PipelineRunRules
{
    /// <summary>
    /// The jobs of a stage (its <c>Job</c> records among <paramref name="jobRecords"/>), each with its steps (<c>Task</c>
    /// records under it) in order, their log ids and the job's first error.
    /// </summary>
    public static IReadOnlyList<JobSnapshot> Jobs(IReadOnlyList<TimelineRecord> jobRecords, TimelineIndex timeline)
    {
        ArgumentNullException.ThrowIfNull(jobRecords);
        ArgumentNullException.ThrowIfNull(timeline);
        return [.. jobRecords
            .Where(TimelineIndex.IsJob)
            .OrderBy(r => r.Order ?? int.MaxValue)
            .ThenBy(r => r.StartTime ?? DateTimeOffset.MaxValue)
            .Select(job => new JobSnapshot(
                job.Id,
                job.Name ?? job.Identifier ?? "Job",
                job.Order ?? 0,
                Map(job.State),
                job.State == TimelineRecordState.Completed ? Map(job.Result) : StageResult.None,
                job.StartTime,
                job.FinishTime,
                job.Log?.Id,
                FirstError(job, timeline),
                [.. timeline.StepsOf(job)
                    .OrderBy(r => r.Order ?? int.MaxValue)
                    .ThenBy(r => r.StartTime ?? DateTimeOffset.MaxValue)
                    .Select(step => new StepSnapshot(
                        step.Id,
                        step.Name ?? "Step",
                        step.Order ?? 0,
                        Map(step.State),
                        step.State == TimelineRecordState.Completed ? Map(step.Result) : StageResult.None,
                        step.StartTime,
                        step.FinishTime,
                        step.Log?.Id))]))];
    }

    /// <summary>
    /// Whether a job is shown at once under its stage: it failed, runs, succeeded with issues, was cancelled or abandoned.
    /// The others (succeeded, skipped, not started) sit behind the stage's collapsed "N jobs succeeded" line.
    /// </summary>
    public static bool NeedsALook(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.State == StageState.Running
            || job.Result is StageResult.Failed or StageResult.SucceededWithIssues or StageResult.Canceled or StageResult.Abandoned;
    }

    /// <summary>
    /// The jobs the pane lists for a stage: those that need a look (failed first, then in timeline order), and the rest.
    /// A stage a check stopped leaves out the jobs that never ran (its "did not run" list names them).
    /// </summary>
    public static (IReadOnlyList<JobSnapshot> Shown, IReadOnlyList<JobSnapshot> Others) SplitJobs(StageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        var jobs = (stage.Jobs ?? [])
            .Where(j => stage.StoppedBy is null || JobRan(j))
            .ToList();
        var shown = jobs.Where(NeedsALook).OrderBy(j => j.Result == StageResult.Failed ? 0 : 1).ThenBy(j => j.Order).ToList();
        return (shown, [.. jobs.Where(j => !NeedsALook(j))]);
    }

    /// <summary>
    /// The collapsed line of a stage's other jobs: <c>3 jobs succeeded</c> when all succeeded, else
    /// <c>3 more jobs: 2 succeeded, 1 not started</c>.
    /// </summary>
    public static string OtherJobsLine(IReadOnlyList<JobSnapshot> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        var count = others.Count;
        var noun = count == 1 ? "job" : "jobs";
        if (others.All(j => j.Result == StageResult.Succeeded))
        {
            return $"{count.ToString(CultureInfo.InvariantCulture)} {noun} succeeded";
        }

        var parts = others
            .GroupBy(j => JobStateText(j.State, j.Result))
            .Select(g => $"{g.Count().ToString(CultureInfo.InvariantCulture)} {g.Key}");
        return $"{count.ToString(CultureInfo.InvariantCulture)} more {noun}: {string.Join(", ", parts)}";
    }

    /// <summary>A job's or a step's dot.</summary>
    public static StatusKind JobStatus(StageState state, StageResult result) => state switch
    {
        StageState.Running => StatusKind.Running,
        StageState.Pending => StatusKind.Neutral,
        StageState.Completed => result switch
        {
            StageResult.Succeeded => StatusKind.Succeeded,
            StageResult.Failed => StatusKind.Failed,
            StageResult.SucceededWithIssues => StatusKind.Waiting,
            StageResult.None or StageResult.Canceled or StageResult.Skipped or StageResult.Abandoned or StageResult.Unknown => StatusKind.Neutral,
        },
        StageState.Unknown => StatusKind.Neutral,
    };

    /// <summary>A job's or a step's state and result in words: <c>failed</c>, <c>running</c>, <c>not started</c>.</summary>
    public static string JobStateText(StageState state, StageResult result) => state switch
    {
        StageState.Pending => "not started",
        StageState.Running => "running",
        StageState.Completed => result switch
        {
            StageResult.Succeeded => "succeeded",
            StageResult.SucceededWithIssues => "succeeded with issues",
            StageResult.Failed => "failed",
            StageResult.Canceled => "cancelled",
            StageResult.Skipped => "skipped",
            StageResult.Abandoned => "abandoned",
            StageResult.None or StageResult.Unknown => "completed",
        },
        StageState.Unknown => "a state the app does not know",
    };

    /// <summary>A job's or a step's state with how long it ran: <c>failed · 3m 12s</c>, <c>running · 41s</c>, <c>skipped</c>.</summary>
    public static string JobStateLine(StageState state, StageResult result, DateTimeOffset? started, DateTimeOffset? finished, DateTimeOffset? now)
    {
        var text = JobStateText(state, result);
        var took = now is { } at || finished is not null ? Duration(started, finished, now ?? finished!.Value) : string.Empty;
        return took.Length > 0 && state != StageState.Pending ? $"{text} · {took}" : text;
    }

    /// <summary>
    /// The step a job opens at: its first failed step, else the step running, else its first step with a log, else its
    /// first step; null for a job without steps.
    /// </summary>
    public static StepSnapshot? OpeningStep(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.Steps.FirstOrDefault(s => s.Result == StageResult.Failed)
            ?? job.Steps.FirstOrDefault(s => s.State == StageState.Running)
            ?? job.Steps.FirstOrDefault(s => s.LogId is not null)
            ?? (job.Steps.Count > 0 ? job.Steps[0] : null);
    }

    /// <summary>The run's first failed job, or null when none failed (a run cancelled, or failed outside any job).</summary>
    public static JobSnapshot? FirstFailedJob(IReadOnlyList<StageSnapshot>? stages) =>
        (stages ?? []).SelectMany(s => s.Jobs ?? []).FirstOrDefault(j => j.Result == StageResult.Failed);

    /// <summary>
    /// The job the pane opens when asked for none by name (the palette's "open job log", <c>--action open-job</c>): the
    /// first failed job of the run, else the first running one, else its first job.
    /// </summary>
    public static JobSnapshot? FirstJobToOpen(IReadOnlyList<StageSnapshot>? stages)
    {
        var jobs = (stages ?? []).SelectMany(s => s.Jobs ?? []).ToList();
        return jobs.FirstOrDefault(j => j.Result == StageResult.Failed)
            ?? jobs.FirstOrDefault(j => j.State == StageState.Running)
            ?? jobs.FirstOrDefault();
    }

    /// <summary>
    /// A step's log on the run's results page: <c>{organisation}/{project}/_build/results?buildId={id}&amp;view=logs&amp;j={job}&amp;t={step}</c>,
    /// built from ids (the web's own address form, not a documented API).
    /// </summary>
    public static Uri StepLogUrl(ActiveConnection connection, int buildId, Guid jobId, Guid? stepId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var url = $"{connection.ProjectUrl}_build/results"
            + $"?buildId={buildId.ToString(CultureInfo.InvariantCulture)}&view=logs&j={jobId:D}";
        return new Uri(stepId is { } step ? $"{url}&t={step:D}" : url);
    }

    private static bool JobRan(JobSnapshot job) =>
        job.State == StageState.Running || job.Result is StageResult.Succeeded or StageResult.Failed or StageResult.SucceededWithIssues;
}
