using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A run of a build check's pipeline on the pull request that is newer than the one the policy points at.</summary>
public sealed record NewerRun(int Id, int PipelineId, BuildStatus Status, BuildResult Result, DateTimeOffset? QueuedAt, DateTimeOffset? FinishedAt, bool IsQueueRun);

/// <summary>
/// Azure DevOps keeps a build policy on the run that satisfied it while others run again on the same pull request (a merge
/// queue queues its own on the merge ref). These rules find the newer run and say it; the policy's own state stays the
/// check's.
/// </summary>
public static class NewerRuns
{
    /// <summary>How many of the merge ref's newest runs are read.</summary>
    public const int Top = 10;

    /// <summary>The newer runs for <paramref name="checks"/>, by pipeline, from the pull request's merge ref. One request.</summary>
    public static async Task<IReadOnlyDictionary<int, NewerRun>> ReadAsync(
        ActiveConnection connection, int pullRequestId, IReadOnlyList<CheckRow> checks, CancellationToken cancellationToken)
    {
        var builds = await connection.Builds.ListBranchRunsAsync(
            connection.Project, $"refs/pull/{pullRequestId.ToString(CultureInfo.InvariantCulture)}/merge", Top, cancellationToken);
        var tag = connection.Profile.MergeQueue?.RunTag?.Trim();
        var found = new Dictionary<int, NewerRun>();
        foreach (var check in checks)
        {
            if (check is not { RunId: { } run, PipelineId: { } pipeline })
            {
                continue;
            }

            var newest = builds.Where(b => b.Definition?.Id == pipeline && b.Id > run).OrderByDescending(b => b.Id).FirstOrDefault();
            if (newest is not null)
            {
                found[pipeline] = new NewerRun(
                    newest.Id, pipeline, newest.Status, newest.Result, newest.QueueTime, newest.FinishTime,
                    !string.IsNullOrEmpty(tag) && newest.Tags?.Contains(tag, StringComparer.OrdinalIgnoreCase) == true);
            }
        }

        return found;
    }

    /// <summary>The line under the check: <c>The merge queue is running it again now, 9 min</c>.</summary>
    public static string Text(NewerRun run, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(zone);
        if (run.Status != BuildStatus.Completed)
        {
            var minutes = run.QueuedAt is { } queued ? Math.Max(0, (int)(now - queued).TotalMinutes) : 0;
            var who = run.IsQueueRun ? "The merge queue is running it again now" : "A newer run is running";
            return $"{who}, {minutes.ToString(CultureInfo.InvariantCulture)} min";
        }

        var outcome = run.Result switch
        {
            BuildResult.Succeeded => "passed",
            BuildResult.PartiallySucceeded => "partly passed",
            BuildResult.Failed => "failed",
            BuildResult.Canceled => "cancelled",
            _ => "finished",
        };
        var at = run.FinishedAt is { } finished
            ? " " + TimeZoneInfo.ConvertTime(finished, zone).ToString(
                now - finished < TimeSpan.FromDays(1) ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;
        return $"Ran again{at}: {outcome}";
    }
}
