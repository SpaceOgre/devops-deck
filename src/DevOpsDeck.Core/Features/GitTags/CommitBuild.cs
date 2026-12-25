using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>What is known of the builds of one commit on its branch.</summary>
public enum CommitBuildState
{
    /// <summary>The runs were not read, or not back to this commit: nothing is said of its build.</summary>
    NotRead,

    /// <summary>The runs were read back to before the commit, and none built it.</summary>
    None,

    /// <summary>A run of it has not finished, and none of its pipelines failed.</summary>
    Running,

    /// <summary>Its last run in every pipeline that built it passed.</summary>
    Passed,

    /// <summary>One of them passed only in part, and none failed.</summary>
    PartlyPassed,

    /// <summary>The last run of one of its pipelines failed.</summary>
    Failed,

    /// <summary>One was cancelled, and none failed or passed only in part.</summary>
    Cancelled,
}

/// <summary>The runs of a branch, as read for the commits' builds.</summary>
/// <param name="Runs">Newest queued first.</param>
/// <param name="IsAll">Whether the branch has no more runs than these.</param>
/// <param name="DeployPipelines">The pipelines the profile deploys with, by id.</param>
public sealed record BranchRuns(IReadOnlyList<Build> Runs, bool IsAll, IReadOnlySet<int>? DeployPipelines = null)
{
    /// <summary>How many runs are asked for: one request.</summary>
    public const int Top = 200;

    /// <summary>What a list of at most <see cref="Top"/> runs says.</summary>
    public static BranchRuns Of(IReadOnlyList<Build> runs, IReadOnlySet<int>? deployPipelines = null) =>
        new(runs ?? throw new ArgumentNullException(nameof(runs)), runs.Count < Top, deployPipelines);

    // Since when every run is among them: one queued later than the oldest cannot be missing.
    internal DateTimeOffset? Since => Runs.Count == 0 ? null : Runs.Min(r => r.QueueTime);

    /// <summary>
    /// The runs that build a commit. A deploy pipeline's do not, unless a push starts it: then it builds what it deploys.
    /// </summary>
    internal IEnumerable<Build> Builds => Runs.Where(r => r.Definition?.Id is not { } id || DeployPipelines?.Contains(id) != true
        || Runs.Any(o => o.Definition?.Id == id && o.Reason is BuildReason.IndividualCI or BuildReason.BatchedCI));

    /// <summary>Whether every run there is of a commit made at <paramref name="committed"/> is among them.</summary>
    internal bool ReachesBackTo(DateTimeOffset? committed) => IsAll || (committed is { } at && Since is { } since && since < at);
}

/// <summary>
/// One commit's build: the worst of the last finished runs of the pipelines that built it, so one that passed never hides
/// one that failed. It is called passed only when every run since the commit was read: an older one may have failed.
/// </summary>
/// <param name="State">What became of it.</param>
/// <param name="Pipeline">The pipeline that says so.</param>
/// <param name="At">When that run finished, or was queued while it runs.</param>
public sealed record CommitBuild(CommitBuildState State, string? Pipeline = null, DateTimeOffset? At = null)
{
    public static CommitBuild NotRead { get; } = new(CommitBuildState.NotRead);

    /// <summary>Whether the dialog warns about it before the tag is made: it failed, runs, was cancelled or passed in part.</summary>
    public bool IsDoubtful => State is CommitBuildState.Failed or CommitBuildState.Running or CommitBuildState.Cancelled or CommitBuildState.PartlyPassed;

    /// <summary>In a list's row: <c>build passed</c>.</summary>
    public string ShortText => State switch
    {
        CommitBuildState.Passed => "build passed",
        CommitBuildState.PartlyPassed => "build partly passed",
        CommitBuildState.Failed => "build failed",
        CommitBuildState.Cancelled => "build cancelled",
        CommitBuildState.Running => "build running",
        CommitBuildState.None => "no build of this branch",
        CommitBuildState.NotRead => "build not read",
    };

    /// <summary>In a sentence of its own: <c>Build failed 10:12 (orders-api CI)</c>.</summary>
    public string Text(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var when = At is { } at ? $" {(State == CommitBuildState.Running ? "since " : string.Empty)}{Clock(at, time)}" : string.Empty;
        return WordText.Capital(ShortText) + when + (IsDoubtful && Pipeline is { Length: > 0 } ? $" ({Pipeline})" : string.Empty);
    }

    /// <summary>The build of <paramref name="commitId"/> among <paramref name="runs"/> (null: they were not read).</summary>
    /// <param name="commitId">The commit.</param>
    /// <param name="committed">When it was made: with it, "no build" can be told from "not read".</param>
    /// <param name="runs">The branch's runs.</param>
    public static CommitBuild Of(string commitId, DateTimeOffset? committed, BranchRuns? runs)
    {
        ArgumentNullException.ThrowIfNull(commitId);
        if (runs is null)
        {
            return NotRead;
        }

        var own = runs.Builds.Where(r => string.Equals(r.SourceVersion, commitId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (own.Count == 0)
        {
            return runs.ReachesBackTo(committed) ? new(CommitBuildState.None) : NotRead;
        }

        var last = own
            .Where(r => PipelineRunRules.Map(r.Status) == RunState.Completed)
            .GroupBy(r => r.Definition?.Id)
            .Select(g => g.MaxBy(r => (r.FinishTime ?? r.QueueTime, r.Id))!)
            .Select(r => (Run: r, State: StateOf(PipelineRunRules.Map(r.Result))))
            .OrderByDescending(r => r.State == CommitBuildState.Failed)
            .ToList();
        if (last.Count > 0 && last[0].State == CommitBuildState.Failed)
        {
            return From(last[0].Run, CommitBuildState.Failed);
        }

        if (own.FirstOrDefault(r => PipelineRunRules.Map(r.Status) != RunState.Completed) is { } running)
        {
            return new(CommitBuildState.Running, running.Definition?.Name, running.StartTime ?? running.QueueTime);
        }

        foreach (var state in new[] { CommitBuildState.PartlyPassed, CommitBuildState.Cancelled, CommitBuildState.NotRead })
        {
            if (last.FirstOrDefault(r => r.State == state).Run is { } run)
            {
                return state == CommitBuildState.NotRead ? NotRead : From(run, state);
            }
        }

        return !runs.ReachesBackTo(committed) ? NotRead : From(last.MaxBy(r => r.Run.FinishTime).Run, CommitBuildState.Passed);
    }

    private static CommitBuild From(Build run, CommitBuildState state) => new(state, run.Definition?.Name, run.FinishTime);

    private static CommitBuildState StateOf(RunResult result) => result switch
    {
        RunResult.Succeeded => CommitBuildState.Passed,
        RunResult.PartiallySucceeded => CommitBuildState.PartlyPassed,
        RunResult.Failed => CommitBuildState.Failed,
        RunResult.Canceled => CommitBuildState.Cancelled,
        RunResult.None or RunResult.Unknown => CommitBuildState.NotRead,
    };

    // Today by its time alone, another day with its date.
    private static string Clock(DateTimeOffset at, TimeProvider time)
    {
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);
        return local.ToString(local.Date == time.GetLocalNow().Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
    }
}
