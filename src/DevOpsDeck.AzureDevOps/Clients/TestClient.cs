using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// A build's test results and code coverage (the Test area, scope Test Management (Read), <c>vso.test</c>). Every read is
/// on the organisation's own host and base path, like every other call: the address is built by <see cref="AdoHttp"/>
/// from the organisation and a relative path, so nothing here can reach the Test Results area's own host
/// (<c>vstmr.dev.azure.com</c>, see docs/agents/quirks.md), and no address from an answer is ever followed. Each answer is
/// read within a size limit (<see cref="AdoHttp.GetBoundedAsync{T}"/>), since its size depends on what a build published.
/// </summary>
public sealed class TestClient(AdoHttp http)
{
    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>The most test runs of one build read (<c>$top</c>); more are not followed.</summary>
    public const int MaxTestRuns = 100;

    /// <summary>The most results of one test run Results - List gives per call without details (its documented maximum).</summary>
    public const int MaxResultsPerCall = 1000;

    /// <summary>The largest answer read, in bytes, for the test runs and results reads.</summary>
    public const long MaxResultBytes = 4L * 1024 * 1024;

    /// <summary>The largest coverage answer read, in bytes (a build with many modules).</summary>
    public const long MaxCoverageBytes = 4L * 1024 * 1024;

    /// <summary>
    /// The api-version of the coverage summary: the Test area's code coverage resource is a preview API in Microsoft's
    /// client libraries, which is the only place its summary form on the organisation's host is documented.
    /// </summary>
    public const string CoverageSummaryApiVersion = "7.1-preview.1";

    /// <summary>The outcomes read as failed: Failed, and the outcomes that also mean the test did not pass by error.</summary>
    public const string FailedOutcomes = "Failed,Error,Timeout,Aborted";

    /// <summary>
    /// The test runs of a build (Runs - List 7.1, <c>GET {project}/_apis/test/runs?buildUri=vstfs:///Build/Build/{id}&amp;includeRunDetails=true&amp;$top=100</c>):
    /// their totals and counts by outcome. One request, for at most <paramref name="top"/> of them.
    /// </summary>
    public Task<IReadOnlyList<TestRun>> ListRunsForBuildAsync(string project, int buildId, int top = MaxTestRuns, CancellationToken cancellationToken = default) =>
        ListAsync(RunsPath(project), RunsQuery(buildId, top), AdoJsonContext.Default.AdoListTestRun, MaxResultBytes, null, cancellationToken);

    /// <summary>The query <see cref="ListRunsForBuildAsync"/> sends.</summary>
    public static AdoQuery RunsQuery(int buildId, int top = MaxTestRuns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(buildId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return new()
        {
            { "buildUri", BuildUri(buildId) },
            { "includeRunDetails", "true" },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>A build's artifact URI as the Test area names builds: <c>vstfs:///Build/Build/{id}</c>.</summary>
    public static string BuildUri(int buildId) => "vstfs:///Build/Build/" + buildId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The path of a project's test runs.</summary>
    public static string RunsPath(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return $"{AdoPath.Segment(project)}/_apis/test/runs";
    }

    /// <summary>
    /// The first <paramref name="top"/> failed results of one test run (Results - List 7.1,
    /// <c>GET {project}/_apis/test/Runs/{runId}/results?outcomes=Failed,Error,Timeout,Aborted&amp;$top={top}</c>): one page,
    /// one request; the rest are not followed (the totals say how many there are).
    /// </summary>
    public Task<IReadOnlyList<TestCaseResult>> ListFailedResultsAsync(string project, int testRunId, int top, CancellationToken cancellationToken = default) =>
        ListAsync(ResultsPath(project, testRunId), FailedResultsQuery(top), AdoJsonContext.Default.AdoListTestCaseResult, MaxResultBytes, null, cancellationToken);

    /// <summary>The query <see cref="ListFailedResultsAsync"/> sends.</summary>
    public static AdoQuery FailedResultsQuery(int top)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(top, MaxResultsPerCall);
        return new()
        {
            { "outcomes", FailedOutcomes },
            { "$top", top.ToString(CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>
    /// <paramref name="top"/> results of one test run after the first <paramref name="skip"/>, whatever their outcome
    /// (Results - List 7.1, <c>GET {project}/_apis/test/Runs/{runId}/results?$skip={skip}&amp;$top={top}</c>, no
    /// <c>$skip</c> when 0): one request. The run pane reads a run's first and last result to learn which test assembly it
    /// is (their <c>automatedTestStorage</c>).
    /// </summary>
    public Task<IReadOnlyList<TestCaseResult>> ListResultsAsync(string project, int testRunId, int top, int skip, CancellationToken cancellationToken = default) =>
        ListAsync(ResultsPath(project, testRunId), ResultsQuery(top, skip), AdoJsonContext.Default.AdoListTestCaseResult, MaxResultBytes, null, cancellationToken);

    /// <summary>The query <see cref="ListResultsAsync"/> sends.</summary>
    public static AdoQuery ResultsQuery(int top, int skip = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(top, MaxResultsPerCall);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        var query = new AdoQuery();
        if (skip > 0)
        {
            query.Add("$skip", skip.ToString(CultureInfo.InvariantCulture));
        }

        query.Add("$top", top.ToString(CultureInfo.InvariantCulture));
        return query;
    }

    /// <summary>The path of one test run's results.</summary>
    public static string ResultsPath(string project, int testRunId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentOutOfRangeException.ThrowIfLessThan(testRunId, 1);
        return $"{AdoPath.Segment(project)}/_apis/test/Runs/{testRunId.ToString(CultureInfo.InvariantCulture)}/results";
    }

    /// <summary>
    /// A build's coverage summary: the totals it published, by kind (<c>GET {project}/_apis/test/codecoverage?buildId={id}</c>,
    /// api-version <see cref="CoverageSummaryApiVersion"/>, without <c>flags</c>). Assumed route: see docs/agents/quirks.md.
    /// One request.
    /// </summary>
    public Task<CodeCoverageSummary> GetCoverageSummaryAsync(string project, int buildId, CancellationToken cancellationToken = default) =>
        _http.GetBoundedAsync(CoveragePath(project), AdoJsonContext.Default.CodeCoverageSummary, MaxCoverageBytes, CoverageSummaryQuery(buildId), CoverageSummaryApiVersion, cancellationToken);

    /// <summary>The query <see cref="GetCoverageSummaryAsync"/> sends.</summary>
    public static AdoQuery CoverageSummaryQuery(int buildId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(buildId, 1);
        return new() { { "buildId", buildId.ToString(CultureInfo.InvariantCulture) } };
    }

    /// <summary>
    /// A build's coverage by module (Code Coverage - Get Build Code Coverage 7.1,
    /// <c>GET {project}/_apis/test/codecoverage?buildId={id}&amp;flags=1</c>: modules only, no functions or block data). One
    /// request.
    /// </summary>
    public Task<IReadOnlyList<BuildCoverage>> GetCoverageModulesAsync(string project, int buildId, CancellationToken cancellationToken = default) =>
        ListAsync(CoveragePath(project), CoverageModulesQuery(buildId), AdoJsonContext.Default.AdoListBuildCoverage, MaxCoverageBytes, null, cancellationToken);

    /// <summary>The query <see cref="GetCoverageModulesAsync"/> sends.</summary>
    public static AdoQuery CoverageModulesQuery(int buildId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(buildId, 1);
        return new()
        {
            { "buildId", buildId.ToString(CultureInfo.InvariantCulture) },
            { "flags", "1" },
        };
    }

    /// <summary>The path of a project's code coverage.</summary>
    public static string CoveragePath(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return $"{AdoPath.Segment(project)}/_apis/test/codecoverage";
    }

    private async Task<IReadOnlyList<T>> ListAsync<T>(
        string path,
        AdoQuery query,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<AdoList<T>> listType,
        long maxBytes,
        string? apiVersion,
        CancellationToken cancellationToken)
    {
        var list = await _http.GetBoundedAsync(path, listType, maxBytes, query, apiVersion, cancellationToken).ConfigureAwait(false);
        return list.Value ?? [];
    }
}
