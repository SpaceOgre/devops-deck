using System.Globalization;
using DevOpsDeck.App.Shared.Design.LogText;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Reads a step's log, and what is said when there is none or only a part of it. The log is kept by the caller, in memory
/// only: never in the app log or the snapshot cache.
/// </summary>
public static class LoadJobLog
{
    /// <summary>
    /// What one read keeps: the last 100,000 lines of a log, at most 16 MB of them, each cut at 4,000 characters; it
    /// reads at most 32 MB of a log before asking for its line count and reading only its tail.
    /// </summary>
    public static readonly TextTailLimits Limits = new(MaxLines: 100_000, MaxKeptBytes: 16L * 1024 * 1024, MaxLineChars: 4_000, MaxDownloadBytes: 32L * 1024 * 1024);

    /// <summary>Reads a log's tail and parses it on the thread pool.</summary>
    public static async Task<LogRead> ReadAsync(
        BuildClient builds, string project, int runId, int logId, string key, CancellationToken cancellationToken, TextTailLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(builds);
        var tail = await builds.GetLogTailAsync(project, runId, logId, limits ?? Limits, cancellationToken);
        var document = await Task.Run(() => LogParser.Parse(key, tail.Lines, tail.FirstLine), cancellationToken);
        return new LogRead(tail, document);
    }

    /// <summary>
    /// What a read left out, in words: <c>The first 12,345 lines are not shown: …</c>; null when it kept the whole log.
    /// </summary>
    /// <param name="tail">What was read.</param>
    /// <param name="limits">The limits it was read with; null: <see cref="Limits"/>.</param>
    public static string? NoteFor(TextTail tail, TextTailLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(tail);
        limits ??= Limits;
        var parts = new List<string>();
        if (tail.ReachedDownloadCap)
        {
            parts.Add($"The log is longer than the {limits.MaxDownloadBytes / (1024 * 1024)} MB the app reads, so {OnlyShown(tail)}.");
        }
        else if (tail.LeftOut > 0)
        {
            parts.Add($"The first {tail.LeftOut.ToString("N0", CultureInfo.InvariantCulture)} lines are not shown: the app keeps the last "
                + $"{limits.MaxLines.ToString("N0", CultureInfo.InvariantCulture)} lines ({limits.MaxKeptBytes / (1024 * 1024)} MB) of a log.");
        }

        if (tail.CutLines > 0)
        {
            parts.Add($"{tail.CutLines.ToString("N0", CultureInfo.InvariantCulture)} lines longer than "
                + $"{limits.MaxLineChars.ToString("N0", CultureInfo.InvariantCulture)} characters are cut.");
        }

        return parts.Count == 0 ? null : string.Join(" ", parts) + " Open in browser shows the whole log.";
    }

    private static string OnlyShown(TextTail tail)
    {
        var (first, last) = (tail.FirstLine.ToString("N0", CultureInfo.InvariantCulture), tail.TotalLines.ToString("N0", CultureInfo.InvariantCulture));
        return tail.Lines.Count switch
        {
            0 => "none of it is shown",
            1 => $"only the beginning of line {first} is shown",
            _ => $"only lines {first} to {last} are shown",
        };
    }

    /// <summary>
    /// The line for a running step without a log. Azure DevOps documents that the agent sends a step's output as a live
    /// feed while it runs and uploads it as the step's log when the step ends (Pipeline runs, "Result reporting and
    /// collection"): the documented log call has nothing for it until then, so the line says so rather than "nothing was
    /// written" (a step running for minutes said that).
    /// </summary>
    public static string RunningText(StepSnapshot step, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(step);
        var started = step.StartTime is { } start
            ? TimeText.Age(start, now) is "now" ? $"; {step.Name} started just now" : $"; {step.Name} started {TimeText.Age(start, now)} ago"
            : string.Empty;
        return $"Azure DevOps gives a step's log when the step has finished{started}.";
    }

    /// <summary>
    /// The line for a job without steps: one that has not started or did not run says so (a review finding: it read as
    /// if the steps were only missing from the timeline); else Open in browser shows its log.
    /// </summary>
    public static string NoStepsText(JobSnapshot job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.State == StageState.Pending ? $"{job.Name} has not started, so it has no steps or log yet."
            : job.Result is StageResult.Skipped or StageResult.Canceled && job.StartTime is null
                ? $"{job.Name} did not run ({PipelineRunRules.JobStateText(job.State, job.Result)}), so it has no steps or log."
            : "The run's timeline records no step of this job; Open in browser shows its log.";
    }
}

/// <summary>One read of a log: what the transport kept, and the parsed lines.</summary>
public sealed record LogRead(TextTail Tail, LogDocument Document);
