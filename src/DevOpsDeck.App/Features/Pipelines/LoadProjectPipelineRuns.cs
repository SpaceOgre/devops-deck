using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>What one refresh of the Pipelines page reads: the project's recent runs, whoever requested them.</summary>
/// <param name="Runs">The runs, newest queued first, some with their stages (<see cref="ProjectPipelineRunRules.TimelinesToRead"/>).</param>
/// <param name="Read">How many runs the list call answered (at most <see cref="ProjectPipelineRunRules.MaxRuns"/>).</param>
/// <param name="Me">The signed-in user's identity id, which the Mine scope compares with each run's requester.</param>
/// <param name="StageVersion">As <see cref="PipelineRunList.StageVersion"/>: stages cached by another version are read again.</param>
/// <param name="Query">
/// What it was read for (<see cref="PipelineRunQuery.Key"/>): the window and the hidden pipelines. The page shows a list
/// only while it was read for the query the page asks now; one cached before this was kept (null) reads as the default.
/// </param>
/// <param name="Hiding">How the hidden pipelines were left out.</param>
public sealed record ProjectPipelineRunList(
    IReadOnlyList<PipelineRunSnapshot> Runs,
    int Read,
    string? Me,
    int StageVersion = 0,
    string? Query = null,
    PipelineHiding Hiding = PipelineHiding.None)
{
    /// <summary>Whether it was read for <paramref name="query"/>.</summary>
    public bool IsFor(PipelineRunQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return string.Equals(Query ?? PipelineRunQuery.Default.Key, query.Key, StringComparison.Ordinal);
    }

    /// <summary>Whether its stages were worked out the way this version of the app does.</summary>
    [JsonIgnore]
    public bool HasCurrentStages => StageVersion == PipelineRunList.CurrentStageVersion;

    /// <summary>The list as it may be shown: with its stages when they are current, else without (to be read again).</summary>
    public ProjectPipelineRunList WithCurrentStagesOnly() =>
        HasCurrentStages ? this : this with { Runs = [.. Runs.Select(r => r with { Stages = null })], StageVersion = PipelineRunList.CurrentStageVersion };
}

/// <summary>
/// The query behind the Pipelines page: one list call (the project's runs queued in the window, newest queued first, at
/// most <see cref="ProjectPipelineRunRules.MaxRuns"/>; while pipelines are hidden, of the others only, named in
/// <c>definitions</c> from <see cref="PipelineDefinitions"/>), then the timelines of the runs
/// <see cref="ProjectPipelineRunRules.TimelinesToRead"/> names, through one <see cref="RequestGate"/> of
/// <see cref="RequestGate.PerRefresh"/>. A completed run's timeline already read with the same finish
/// time is kept, not read again. A stage an approval check stopped also reads that approval, as on home.
/// </summary>
public static class LoadProjectPipelineRuns
{
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"build/runs/project/{connection.ProjectId:N}";
    }

    /// <summary>The default query (the last 7 days, nothing hidden).</summary>
    public static Task<ProjectPipelineRunList> RunAsync(
        ActiveConnection connection,
        ProjectPipelineRunList? previous,
        TimeProvider time,
        CancellationToken cancellationToken) =>
        RunAsync(connection, previous, time, null, null, cancellationToken);

    /// <param name="connection">The active connection.</param>
    /// <param name="previous">The last list read (or cached), whose completed runs' stages are kept; null for none.</param>
    /// <param name="time">The clock (for the window).</param>
    /// <param name="query">The window and the hidden pipelines; null: <see cref="PipelineRunQuery.Default"/>.</param>
    /// <param name="definitions">The project's pipelines (read only while some are hidden); null: hidden ones dropped after reading.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    public static async Task<ProjectPipelineRunList> RunAsync(
        ActiveConnection connection,
        ProjectPipelineRunList? previous,
        TimeProvider time,
        PipelineRunQuery? query,
        PipelineDefinitions? definitions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        query ??= PipelineRunQuery.Default;
        var me = await connection.GetUserIdAsync(cancellationToken);
        var since = ProjectPipelineRunRules.Since(time.GetUtcNow(), query.WindowDays);
        var hidden = query.Hidden.ToHashSet();
        var known = hidden.Count > 0 && definitions is not null
            ? (await definitions.GetAsync([], cancellationToken)).Select(d => d.Id)
            : [];
        var kept = ProjectPipelineRunRules.DefinitionsToRead(known, hidden, out var hiding);
        if (hiding == PipelineHiding.AllHidden)
        {
            return new ProjectPipelineRunList([], 0, me.ToString("D"), PipelineRunList.CurrentStageVersion, query.Key, hiding);
        }

        var builds = await connection.Builds.ListProjectRunsAsync(connection.Project, since, ProjectPipelineRunRules.MaxRuns, kept, cancellationToken);

        // A hidden pipeline's run never shows, whether the call left it out or not (a pipeline renamed or created since).
        var runs = builds.Select(LoadPipelineRuns.Map).DistinctBy(r => r.Id).Where(r => !hidden.Contains(r.PipelineId)).ToList();
        if (hidden.Count > 0 && definitions is not null && hiding == PipelineHiding.InMemory)
        {
            // Read every pipeline: a run of one the stored list lacks reads the list again (at most hourly), for next time.
            _ = await definitions.GetAsync(runs.Select(r => r.PipelineId), cancellationToken);
        }

        var read = ProjectPipelineRunRules.TimelinesToRead(runs).Select(r => r.Id).ToHashSet();
        using var gate = new RequestGate(RequestGate.PerRefresh);
        var earlier = previous is { HasCurrentStages: true } ? previous.Runs : [];
        var withStages = await RunStages.ReadAsync(connection, runs, earlier, run => read.Contains(run.Id), gate, cancellationToken);
        return new ProjectPipelineRunList(withStages, builds.Count, me.ToString("D"), PipelineRunList.CurrentStageVersion, query.Key, hiding);
    }
}
