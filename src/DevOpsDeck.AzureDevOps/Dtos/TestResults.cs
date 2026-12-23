namespace DevOpsDeck.AzureDevOps.Dtos;

// The Test area's shapes (Test Management, scope vso.test), read on the organisation's own host. Every field is nullable:
// what a test run carries depends on the task that published it and its version, so a missing number stays unknown
// rather than zero. Outcomes and states stay strings: the documented lists are long and a value the app does not know
// is kept as written.

/// <summary>
/// One test run of a build (Runs - List 7.1, <c>GET {project}/_apis/test/runs?buildUri=…&amp;includeRunDetails=true</c>):
/// a publish of test results, usually one per test task or job.
/// </summary>
/// <param name="Id">The test run's id (Results - List takes it).</param>
/// <param name="Name">Its name, as the publishing task chose it.</param>
/// <param name="State">Its state as sent (<c>Completed</c>, <c>InProgress</c>, <c>NeedsInvestigation</c>, …).</param>
/// <param name="TotalTests">Total tests in the run.</param>
/// <param name="PassedTests">Passed tests.</param>
/// <param name="UnanalyzedTests">"Number of failed tests in the run" (the documentation's words for this field).</param>
/// <param name="IncompleteTests">Incomplete tests.</param>
/// <param name="NotApplicableTests">Not applicable tests.</param>
/// <param name="RunStatistics">The counts by outcome, when sent (assumed to come with <c>includeRunDetails</c>).</param>
/// <param name="StartedDate">When it started.</param>
/// <param name="CompletedDate">When it completed.</param>
/// <param name="WebAccessUrl">Its page in the web, as sent; opened only when it is on the organisation's host.</param>
public sealed record TestRun(
    int Id,
    string? Name,
    string? State,
    int? TotalTests,
    int? PassedTests,
    int? UnanalyzedTests,
    int? IncompleteTests,
    int? NotApplicableTests,
    IReadOnlyList<RunStatistic>? RunStatistics,
    DateTimeOffset? StartedDate,
    DateTimeOffset? CompletedDate,
    string? WebAccessUrl)
{
    /// <summary>
    /// The stage, phase and job the run was published from, each with its attempt (documented on TestRun 7.1): what tells
    /// a rerun's test run from the first attempt's. Null when not sent (a classic build, an older task).
    /// </summary>
    public TestPipelineReference? PipelineReference { get; init; }
}

/// <summary>Where in a pipeline a test run was published (TestRun's <c>pipelineReference</c>).</summary>
/// <param name="PipelineId">The pipeline instance (the build) the run belongs to.</param>
/// <param name="StageReference">The stage and its attempt.</param>
/// <param name="PhaseReference">The phase and its attempt.</param>
/// <param name="JobReference">The job (a matrix leg) and its attempt.</param>
public sealed record TestPipelineReference(int? PipelineId, TestStageReference? StageReference, TestPhaseReference? PhaseReference, TestJobReference? JobReference);

/// <summary>A stage and its attempt.</summary>
/// <param name="StageName">The stage's name.</param>
/// <param name="Attempt">Its attempt number.</param>
public sealed record TestStageReference(string? StageName, int? Attempt);

/// <summary>A phase and its attempt.</summary>
/// <param name="PhaseName">The phase's name.</param>
/// <param name="Attempt">Its attempt number.</param>
public sealed record TestPhaseReference(string? PhaseName, int? Attempt);

/// <summary>A job (a matrix leg) and its attempt.</summary>
/// <param name="JobName">The job's name.</param>
/// <param name="Attempt">Its attempt number.</param>
public sealed record TestJobReference(string? JobName, int? Attempt);

/// <summary>A test run's count for one outcome.</summary>
/// <param name="Outcome">The outcome as sent (<c>Passed</c>, <c>Failed</c>, <c>NotExecuted</c>, …).</param>
/// <param name="Count">How many results had it.</param>
public sealed record RunStatistic(string? Outcome, int? Count);

/// <summary>
/// One test result (Results - List 7.1, <c>GET {project}/_apis/test/Runs/{runId}/results?outcomes=Failed</c>).
/// </summary>
/// <param name="Id">The result's id within its test run.</param>
/// <param name="TestCaseTitle">The test's title.</param>
/// <param name="AutomatedTestName">The fully qualified name of an automated test.</param>
/// <param name="AutomatedTestStorage">The container: an assembly or a file, as the task gives it.</param>
/// <param name="Outcome">The outcome as sent.</param>
/// <param name="DurationInMs">How long it ran.</param>
/// <param name="ErrorMessage">The error message (the test framework's text, shown as plain text only).</param>
/// <param name="StackTrace">The stack trace (at most 1000 characters, the documentation says).</param>
/// <param name="Url">The result's REST address; never followed.</param>
public sealed record TestCaseResult(
    int Id,
    string? TestCaseTitle,
    string? AutomatedTestName,
    string? AutomatedTestStorage,
    string? Outcome,
    double? DurationInMs,
    string? ErrorMessage,
    string? StackTrace,
    string? Url);

/// <summary>
/// A build's coverage summary (the Test area's <c>GET {project}/_apis/test/codecoverage?buildId=…</c> without flags;
/// documented by Microsoft's client libraries, not by the REST reference, which has it only on another host).
/// </summary>
/// <param name="CoverageData">One entry per flavour and platform the build published.</param>
/// <param name="Status">The summary's status as sent (<c>completed</c>, <c>inProgress</c>, …).</param>
public sealed record CodeCoverageSummary(IReadOnlyList<CodeCoverageData>? CoverageData, string? Status);

/// <summary>Coverage for one flavour and platform.</summary>
/// <param name="BuildFlavor">The flavour (<c>Debug</c>), when given.</param>
/// <param name="BuildPlatform">The platform, when given.</param>
/// <param name="CoverageStats">One entry per kind the build published (lines, branches, blocks, …).</param>
public sealed record CodeCoverageData(string? BuildFlavor, string? BuildPlatform, IReadOnlyList<CodeCoverageStatistics>? CoverageStats);

/// <summary>One kind of coverage: its label as sent, how many covered of how many.</summary>
/// <param name="Label">The kind as sent (<c>Lines</c>, <c>Branches</c>, <c>Blocks</c>, …).</param>
/// <param name="Position">Its place among the kinds.</param>
/// <param name="Covered">Covered.</param>
/// <param name="Total">Total.</param>
public sealed record CodeCoverageStatistics(string? Label, int? Position, int? Covered, int? Total);

/// <summary>
/// A build's coverage by module (Code Coverage - Get Build Code Coverage 7.1,
/// <c>GET {project}/_apis/test/codecoverage?buildId=…&amp;flags=1</c>).
/// </summary>
/// <param name="Modules">The modules (assemblies) with their statistics.</param>
/// <param name="State">The state as sent.</param>
public sealed record BuildCoverage(IReadOnlyList<ModuleCoverage>? Modules, string? State)
{
    /// <summary>The flavour and platform the modules were built for, when sent.</summary>
    public CoverageConfiguration? Configuration { get; init; }
}

/// <summary>A build's configuration as coverage names it.</summary>
/// <param name="Flavor">The flavour (<c>Release</c>).</param>
/// <param name="Platform">The platform (<c>Any CPU</c>).</param>
public sealed record CoverageConfiguration(string? Flavor, string? Platform);

/// <summary>One module's coverage.</summary>
/// <param name="Name">The module's name.</param>
/// <param name="Statistics">Its numbers.</param>
public sealed record ModuleCoverage(string? Name, CoverageStatistics? Statistics);

/// <summary>A module's covered and not covered counts, each sent or not.</summary>
public sealed record CoverageStatistics(
    int? BlocksCovered,
    int? BlocksNotCovered,
    int? LinesCovered,
    int? LinesNotCovered,
    int? LinesPartiallyCovered);
