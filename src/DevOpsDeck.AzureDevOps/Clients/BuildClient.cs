using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Pipeline runs, their timelines, cancelling a run and rerunning a stage (the <c>build</c> area).</summary>
public sealed class BuildClient(AdoHttp http, Guid ownProjectId = default)
{
    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// Lists the runs of <paramref name="project"/> queued for <paramref name="requestedFor"/>
    /// (<c>GET {project}/_apis/build/builds</c>), at most <paramref name="top"/>, in <paramref name="order"/>.
    /// <paramref name="status"/> is one status (the documented filter takes one value); <paramref name="minTime"/> is
    /// compared with the time <paramref name="order"/> sorts by (finish time for <c>finishTimeDescending</c>). Reads only
    /// the first <paramref name="top"/> runs: it never follows the continuation token past them.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListRunsAsync(
        string project,
        Guid requestedFor,
        BuildQueryOrder order,
        int top,
        BuildStatus? status = null,
        DateTimeOffset? minTime = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return await ReadAsync(project, ListQuery(requestedFor, order, top, status, minTime), top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the runs of <paramref name="project"/> queued since <paramref name="minTime"/>, whoever requested them
    /// (<c>GET {project}/_apis/build/builds?queryOrder=queueTimeDescending&amp;minTime=…&amp;$top={top}</c>), newest queued
    /// first, at most <paramref name="top"/>: it never follows the continuation token past them. With
    /// <paramref name="definitions"/>, only those pipelines' runs (<c>definitions=</c>, comma-separated ids, documented);
    /// null or empty: every pipeline's.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListProjectRunsAsync(
        string project,
        DateTimeOffset minTime,
        int top,
        IReadOnlyCollection<int>? definitions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return await ReadAsync(project, ProjectQuery(minTime, top, definitions), top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The query <see cref="ListProjectRunsAsync"/> sends, for tests and the docs: the ids in ascending order.</summary>
    public static AdoQuery ProjectQuery(DateTimeOffset minTime, int top, IReadOnlyCollection<int>? definitions = null) => new()
    {
        { "definitions", DefinitionsText(definitions) },
        { "minTime", AdoQuery.Utc(minTime) },
        { "queryOrder", EnumText(BuildQueryOrder.QueueTimeDescending) },
        { "$top", top.ToString(CultureInfo.InvariantCulture) },
    };

    /// <summary>
    /// The <c>definitions</c> parameter's value: the ids, distinct, in ascending order, comma-separated; null for none.
    /// </summary>
    public static string? DefinitionsText(IReadOnlyCollection<int>? definitions) =>
        definitions is { Count: > 0 }
            ? string.Join(',', definitions.Distinct().Order().Select(id => id.ToString(CultureInfo.InvariantCulture)))
            : null;

    /// <summary>
    /// Lists the project's pipelines (<c>GET {project}/_apis/build/definitions?queryOrder=definitionNameAscending</c>,
    /// Definitions - List 7.1, shallow references: id, name and folder), following the continuation token, at most
    /// <paramref name="max"/>.
    /// </summary>
    public async Task<IReadOnlyList<DefinitionReference>> ListDefinitionsAsync(string project, int max = 5000, CancellationToken cancellationToken = default)
    {
        return await _http.GetPagedListAsync(DefinitionsPath(project), AdoJsonContext.Default.AdoListDefinitionReference, DefinitionsQuery, max, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the project's pipelines with each one's latest run and latest completed run and its queue status, in one
    /// call per page (<c>GET {project}/_apis/build/definitions?queryOrder=definitionNameAscending&amp;includeLatestBuilds=true</c>,
    /// Definitions - List 7.1), following the continuation token, at most <paramref name="max"/>. Never a call per pipeline.
    /// </summary>
    public async Task<IReadOnlyList<BuildDefinitionSummary>> ListDefinitionsWithLatestRunsAsync(string project, int max = 5000, CancellationToken cancellationToken = default)
    {
        return await _http.GetPagedListAsync(DefinitionsPath(project), AdoJsonContext.Default.AdoListBuildDefinitionSummary, DefinitionsWithLatestRunsQuery, max, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The query <see cref="ListDefinitionsWithLatestRunsAsync"/> sends.</summary>
    public static AdoQuery DefinitionsWithLatestRunsQuery => new()
    {
        { "queryOrder", "definitionNameAscending" },
        { "includeLatestBuilds", "true" },
    };

    /// <summary>The query <see cref="ListDefinitionsAsync"/> sends.</summary>
    public static AdoQuery DefinitionsQuery => new()
    {
        { "queryOrder", "definitionNameAscending" },
    };

    /// <summary>
    /// One pipeline (Definitions - Get 7.1, <c>GET {project}/_apis/build/definitions/{id}</c>): whether it can be queued,
    /// its repository's default branch and its variables (Run new reads it when its dialog opens).
    /// </summary>
    public Task<BuildDefinition> GetDefinitionAsync(string project, int definitionId, CancellationToken cancellationToken = default) =>
        _http.GetAsync(DefinitionPath(project, definitionId), AdoJsonContext.Default.BuildDefinition, cancellationToken: cancellationToken);

    /// <summary>The path of one pipeline.</summary>
    public static string DefinitionPath(string project, int definitionId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(definitionId, 1);
        return $"{DefinitionsPath(project)}/{definitionId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The path of the project's pipelines.</summary>
    public static string DefinitionsPath(string project) => $"{AdoPath.Segment(project)}/_apis/build/definitions";

    private Task<IReadOnlyList<Build>> ReadAsync(string project, AdoQuery query, int top, CancellationToken cancellationToken) =>
        _http.GetPagedListAsync(BuildsPath(project), AdoJsonContext.Default.AdoListBuild, query, top, cancellationToken);

    /// <summary>The query <see cref="ListRunsAsync"/> sends, for tests and the docs.</summary>
    public static AdoQuery ListQuery(Guid requestedFor, BuildQueryOrder order, int top, BuildStatus? status, DateTimeOffset? minTime) => new()
    {
        { "requestedFor", requestedFor.ToString("D") },
        { "statusFilter", status is { } s ? EnumText(s) : null },
        { "minTime", minTime is { } from ? AdoQuery.Utc(from) : null },
        { "queryOrder", EnumText(order) },
        { "$top", top.ToString(CultureInfo.InvariantCulture) },
    };

    /// <summary>
    /// The runs with the given ids (<c>GET {project}/_apis/build/builds?buildIds=1,2</c>), whoever queued them; an empty
    /// list sends nothing. A run of another project is left out, as one that does not exist is.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListRunsByIdAsync(string project, IReadOnlyCollection<int> buildIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(buildIds);
        if (buildIds.Count == 0)
        {
            return [];
        }

        var runs = await _http.GetListAsync(BuildsPath(project), AdoJsonContext.Default.AdoListBuild, ByIdQuery(buildIds), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return [.. runs.Where(r => AnsweredProject.IsAsked(project, ownProjectId, r.Project))];
    }

    /// <summary>The query <see cref="ListRunsByIdAsync"/> sends.</summary>
    public static AdoQuery ByIdQuery(IEnumerable<int> buildIds) => new()
    {
        { "buildIds", string.Join(",", buildIds.Distinct().Order().Select(id => id.ToString(CultureInfo.InvariantCulture))) },
    };

    /// <summary>
    /// The newest runs of one pipeline queued since <paramref name="minTime"/>, whoever queued them
    /// (<c>GET {project}/_apis/build/builds?definitions={id}&amp;minTime=…&amp;queryOrder=queueTimeDescending&amp;$top={top}</c>),
    /// at most <paramref name="top"/> (one page).
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListPipelineRunsAsync(
        string project,
        int definitionId,
        DateTimeOffset minTime,
        int top,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        var runs = await _http.GetListAsync(
            BuildsPath(project),
            AdoJsonContext.Default.AdoListBuild,
            PipelineQuery(definitionId, minTime, top),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. runs.Take(top)];
    }

    /// <summary>The query <see cref="ListPipelineRunsAsync"/> sends.</summary>
    public static AdoQuery PipelineQuery(int definitionId, DateTimeOffset minTime, int top) => new()
    {
        { "definitions", definitionId.ToString(CultureInfo.InvariantCulture) },
        { "minTime", AdoQuery.Utc(minTime) },
        { "queryOrder", EnumText(BuildQueryOrder.QueueTimeDescending) },
        { "$top", top.ToString(CultureInfo.InvariantCulture) },
    };

    /// <summary>
    /// The newest runs of the pipelines <paramref name="definitionIds"/>, optionally only those tagged <paramref name="tag"/>
    /// (Builds - List, <c>GET {project}/_apis/build/builds?definitions={ids}&amp;tagFilters={tag}&amp;statusFilter=…&amp;resultFilter=…&amp;queryOrder=queueTimeDescending&amp;$top={top}</c>),
    /// newest queued first, at most <paramref name="top"/>: it never follows the continuation token past them. Each run
    /// carries its <see cref="Build.Tags"/>, <see cref="Build.LastChangedDate"/> and <see cref="Build.TemplateParameters"/>.
    /// For the Deployments page's targets: a tagged target by its run tag, an untagged one without.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListDefinitionRunsAsync(
        string project,
        IReadOnlyCollection<int> definitionIds,
        string? tag,
        int top,
        BuildStatus? status = null,
        BuildResult? result = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return await ReadAsync(project, DefinitionQuery(definitionIds, tag, top, status, result), top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The newest <paramref name="top"/> runs of a branch, newest queued first (Builds - List with <c>branchName</c>), such
    /// as a pull request's merge ref <c>refs/pull/{id}/merge</c>. One request.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListBranchRunsAsync(string project, string branch, int top, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        var query = new AdoQuery
        {
            { "branchName", branch },
            { "queryOrder", "queueTimeDescending" },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
        return await ReadAsync(project, query, top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The newest <paramref name="top"/> runs of one repository's branch or tag, newest queued first (Builds - List with
    /// <c>repositoryId</c>, <c>repositoryType=TfsGit</c> and <c>branchName</c>): <paramref name="refName"/> is the full name
    /// (<c>refs/heads/main</c>, <c>refs/tags/v2.8.0</c>). One request; fewer than <paramref name="top"/> back are all there are.
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListRepositoryRunsAsync(
        string project, Guid repositoryId, string refName, int top, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refName);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        var query = new AdoQuery
        {
            { "repositoryId", repositoryId.ToString("D") },
            { "repositoryType", "TfsGit" },
            { "branchName", refName },
            { "queryOrder", "queueTimeDescending" },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
        return await ReadAsync(project, query, top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The query <see cref="ListDefinitionRunsAsync"/> sends. <c>definitions</c> and <c>tagFilters</c> are comma-delimited
    /// lists, so a tag holding a comma is refused rather than split into two.
    /// </summary>
    public static AdoQuery DefinitionQuery(IReadOnlyCollection<int> definitionIds, string? tag, int top, BuildStatus? status, BuildResult? result)
    {
        ArgumentNullException.ThrowIfNull(definitionIds);
        if (definitionIds.Count == 0 || definitionIds.Any(id => id < 1))
        {
            throw new ArgumentException("Name at least one pipeline, by its positive id.", nameof(definitionIds));
        }

        if (tag is not null && (string.IsNullOrWhiteSpace(tag) || tag.Contains(',', StringComparison.Ordinal)))
        {
            throw new ArgumentException("A run tag is one non-empty tag without a comma.", nameof(tag));
        }

        return new()
        {
            { "definitions", string.Join(",", definitionIds.Distinct().Order().Select(id => id.ToString(CultureInfo.InvariantCulture))) },
            { "tagFilters", tag },
            { "statusFilter", status is { } s ? EnumText(s) : null },
            { "resultFilter", result is { } r ? EnumText(r) : null },
            { "queryOrder", EnumText(BuildQueryOrder.QueueTimeDescending) },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>
    /// The unfinished runs of the pipelines <paramref name="definitionIds"/>, tagged or not
    /// (<c>GET {project}/_apis/build/builds?definitions={ids}&amp;statusFilter=notStarted,inProgress&amp;queryOrder=queueTimeDescending&amp;$top={top}</c>),
    /// newest queued first, at most <paramref name="top"/>. The 7.1 page documents one <c>statusFilter</c> value; the comma
    /// list is how the SDK sends its flags enum (see "Quirks").
    /// </summary>
    public async Task<IReadOnlyList<Build>> ListUnfinishedRunsAsync(
        string project,
        IReadOnlyCollection<int> definitionIds,
        int top,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return await ReadAsync(project, UnfinishedQuery(definitionIds, top), top, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The query <see cref="ListUnfinishedRunsAsync"/> sends.</summary>
    public static AdoQuery UnfinishedQuery(IReadOnlyCollection<int> definitionIds, int top)
    {
        ArgumentNullException.ThrowIfNull(definitionIds);
        return new()
        {
            { "definitions", DefinitionsText(definitionIds) },
            { "statusFilter", $"{EnumText(BuildStatus.NotStarted)},{EnumText(BuildStatus.InProgress)}" },
            { "queryOrder", EnumText(BuildQueryOrder.QueueTimeDescending) },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>
    /// One run (Builds - Get, <c>GET {project}/_apis/build/builds/{id}</c>); 404 when there is none. An answer of another
    /// project's run is refused (<see cref="AdoErrorKind.OtherProject"/>).
    /// </summary>
    public async Task<Build> GetRunAsync(string project, int buildId, CancellationToken cancellationToken = default)
    {
        var run = await _http.GetAsync(BuildPath(project, buildId), AdoJsonContext.Default.Build, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        AnsweredProject.Check(project, ownProjectId, run.Project, $"Run {buildId.ToString(CultureInfo.InvariantCulture)}");
        return run;
    }

    /// <summary>A run's timeline (<c>GET {project}/_apis/build/builds/{id}/timeline</c>): its stages, jobs and their issues.</summary>
    public Task<Timeline> GetTimelineAsync(string project, int buildId, CancellationToken cancellationToken = default) =>
        _http.GetAsync($"{BuildPath(project, buildId)}/timeline", AdoJsonContext.Default.Timeline, cancellationToken: cancellationToken);

    /// <summary>
    /// One timeline of a run by its id (<c>GET {project}/_apis/build/builds/{id}/timeline/{timelineId}</c>): the one that holds
    /// an earlier attempt of a stage (<see cref="TimelineAttempt"/>).
    /// </summary>
    public Task<Timeline> GetEarlierTimelineAsync(string project, int buildId, Guid timelineId, CancellationToken cancellationToken = default) =>
        _http.GetAsync($"{BuildPath(project, buildId)}/timeline/{timelineId:D}", AdoJsonContext.Default.Timeline, cancellationToken: cancellationToken);

    /// <summary>The most times the end of a log over the download cap is asked for, each time with fewer lines.</summary>
    public const int MostTailReads = 4;

    private const int FewerLines = 16;

    /// <summary>
    /// The tail of one log of a run (Builds - Get Build Log, <c>GET {project}/_apis/build/builds/{id}/logs/{logId}</c>, as
    /// text), within <paramref name="limits"/>. The address is built from the ids, never from a record's <c>url</c>. One
    /// request; when the log is longer than <see cref="TextTailLimits.MaxDownloadBytes"/>, two more: Builds - Get Build Logs
    /// (<c>…/logs</c>) for its line count, then only its last lines (<c>startLine</c>, <c>endLine</c>), as many as should fit
    /// by the length of its first ones. When they do not, because the last lines are the long ones, fewer are asked for, at
    /// most <see cref="MostTailReads"/> times and in the end only the last line. So what is returned is the log's end, unless its line
    /// count is not known or its last line alone is longer than that
    /// (<see cref="TextTail.ReachedDownloadCap"/>: then it is the beginning of the log, or of that line).
    /// </summary>
    public async Task<TextTail> GetLogTailAsync(string project, int buildId, int logId, TextTailLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(logId, 0);
        var path = LogPath(project, buildId, logId);
        var tail = await _http.GetTextTailAsync(path, limits, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!tail.ReachedDownloadCap)
        {
            return tail;
        }

        // Too long to read whole: ask how many lines it has, then read only the last ones.
        var logs = await _http.GetListAsync(LogsPath(project, buildId), AdoJsonContext.Default.AdoListBuildLog, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (logs.FirstOrDefault(l => l.Id == logId)?.LineCount is not { } count || count < 1)
        {
            return tail;
        }

        // An eighth less than fitted before. Not far less, though: one long line at the beginning says little about the end.
        // The whole log did not fit, so at least its first line is left out.
        var lines = Math.Min(limits.MaxLines, Math.Max(tail.TotalLines - (tail.TotalLines / 8), limits.MaxLines / FewerLines));
        lines = Math.Max(1, Math.Min(lines, count - 1));
        for (var left = MostTailReads - 1; ; left--)
        {
            var start = count - lines + 1;
            var ranged = await _http.GetTextTailAsync(path, limits, LineQuery(start, count), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!ranged.ReachedDownloadCap || lines == 1)
            {
                return ranged with { FirstLine = start - 1 + ranged.FirstLine, TotalLines = start - 1 + ranged.TotalLines };
            }

            lines = left <= 1 ? 1 : Math.Max(1, lines / FewerLines);
        }
    }

    /// <summary>The log of a run that holds its full YAML, after templates: seen, not documented (quirks.md).</summary>
    public const int RunYamlLogId = 1;

    /// <summary>The most of that log that is read. A longer one is cut, and a cut one is no answer.</summary>
    public const long MostRunYamlBytes = 2 * 1024 * 1024;

    // Lines are never cut: a long script line must not be.
    private static readonly TextTailLimits _runYamlLimits = new(
        MaxLines: 200_000, MaxKeptBytes: MostRunYamlBytes, MaxLineChars: (int)MostRunYamlBytes, MaxDownloadBytes: MostRunYamlBytes);

    /// <summary>
    /// A run's YAML as lines (Builds - Get Build Log, <c>GET {project}/_apis/build/builds/{id}/logs/1</c>, as text): one
    /// request, and null when it could not be read whole. The caller keeps only what it takes from it: never the text.
    /// </summary>
    public async Task<IReadOnlyList<string>?> GetRunYamlAsync(string project, int buildId, CancellationToken cancellationToken = default)
    {
        var tail = await _http.GetTextTailAsync(LogPath(project, buildId, RunYamlLogId), _runYamlLimits, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return tail.ReachedDownloadCap || tail.LeftOut > 0 || tail.CutLines > 0 ? null : tail.Lines;
    }

    /// <summary>The path of one log of a run.</summary>
    public static string LogPath(string project, int buildId, int logId) =>
        $"{LogsPath(project, buildId)}/{logId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The path of a run's list of logs.</summary>
    public static string LogsPath(string project, int buildId) => $"{BuildPath(project, buildId)}/logs";

    /// <summary>The query that reads lines <paramref name="startLine"/> to <paramref name="endLine"/> of a log.</summary>
    public static AdoQuery LineQuery(long startLine, long endLine) => new()
    {
        { "startLine", startLine.ToString(CultureInfo.InvariantCulture) },
        { "endLine", endLine.ToString(CultureInfo.InvariantCulture) },
    };

    /// <summary>Cancels a run (<c>PATCH {project}/_apis/build/builds/{id}</c> with <c>{ "status": "cancelling" }</c>).</summary>
    public Task<Build> CancelAsync(string project, int buildId, CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            BuildPath(project, buildId),
            CancelBody,
            AdoJsonContext.Default.BuildStatusUpdate,
            AdoJsonContext.Default.Build,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Reruns the failed jobs of one stage (<c>PATCH {project}/_apis/build/builds/{id}/stages/{stageRefName}</c> with
    /// <c>{ "state": "retry", "forceRetryAllJobs": false }</c>). The answer has no body.
    /// </summary>
    public Task RetryStageAsync(string project, int buildId, string stageRefName, CancellationToken cancellationToken = default) =>
        RetryStageAsync(project, buildId, stageRefName, allJobs: false, cancellationToken);

    /// <summary>
    /// Reruns one stage (Stages - Update) with the body <see cref="RetryStage"/> builds: its failed jobs, or with
    /// <paramref name="allJobs"/> every job and not the stages before it (a roll back). The answer has no body.
    /// Never sent twice: a 503 with <c>Retry-After</c> may have started the stage (<see cref="AdoHttp.PostOnceAsync"/>).
    /// </summary>
    public Task RetryStageAsync(string project, int buildId, string stageRefName, bool allJobs, CancellationToken cancellationToken = default) =>
        _http.PatchOnceAsync(
            StagePath(project, buildId, stageRefName),
            RetryStage(allJobs),
            AdoJsonContext.Default.UpdateStageParameters,
            cancellationToken: cancellationToken);

    /// <summary>The path of the runs list.</summary>
    public static string BuildsPath(string project) => $"{AdoPath.Segment(project)}/_apis/build/builds";

    /// <summary>The path of one run, which a cancel is sent to.</summary>
    public static string BuildPath(string project, int buildId) =>
        $"{BuildsPath(project)}/{buildId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The path of one stage of a run, which a rerun is sent to.</summary>
    public static string StagePath(string project, int buildId, string stageRefName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stageRefName);
        return $"{BuildPath(project, buildId)}/stages/{AdoPath.Segment(stageRefName)}";
    }

    /// <summary>The body that cancels a run.</summary>
    public static BuildStatusUpdate CancelBody { get; } = new(BuildStatus.Cancelling);

    /// <summary>The body that reruns a stage's failed jobs: <c>{ "state": "retry", "forceRetryAllJobs": false }</c>.</summary>
    public static UpdateStageParameters RetryStageBody { get; } = RetryStage(allJobs: false);

    /// <summary>
    /// The body that reruns a stage: its failed jobs (<see cref="RetryStageBody"/>), or with <paramref name="allJobs"/>
    /// <c>{ "state": "retry", "forceRetryAllJobs": true, "retryDependencies": false }</c>, every job of the stage and not
    /// the stages it depends on. <c>retryDependencies</c> is the SDK's, not on the 7.1 page (see "Quirks found").
    /// </summary>
    public static UpdateStageParameters RetryStage(bool allJobs) => allJobs
        ? new(StageUpdateType.Retry, ForceRetryAllJobs: true) { RetryDependencies = false }
        : new(StageUpdateType.Retry, ForceRetryAllJobs: false);

    private static string EnumText<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        var name = Enum.GetName(value) ?? throw new ArgumentOutOfRangeException(nameof(value));
        return string.Concat(char.ToLowerInvariant(name[0]).ToString(), name[1..]);
    }
}

/// <summary>The order of a runs list, and which time <c>minTime</c> filters on.</summary>
public enum BuildQueryOrder
{
    /// <summary>Newest finished first.</summary>
    FinishTimeDescending,

    /// <summary>Newest queued first.</summary>
    QueueTimeDescending,
}
