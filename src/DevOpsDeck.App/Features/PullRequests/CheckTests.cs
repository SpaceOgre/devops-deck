using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A finished build check's test results and coverage, as its Overview row shows them: a short line
/// (<c>1,204 passed · 3 failed · 82.4 % lines</c>) and, for a failed check, its first failed tests' names. Read on demand
/// for the selected pull request through the pipeline run's contract (<see cref="RunTestRules"/>). The two parts stand
/// alone: one that could not be read leaves the other shown.
/// </summary>
/// <param name="Tests">The build's test results (no failed results read for a check that passed), or null when not read.</param>
/// <param name="Coverage">The build's coverage totals (no modules), or null when not read.</param>
public sealed record CheckTests(RunTests? Tests, RunCoverage? Coverage)
{
    /// <summary>
    /// How long after a build finished an empty answer may still fill: the Test area publishes results and coverage shortly
    /// after the build is marked finished, so "nothing published" read in this window is asked again at the next selection.
    /// </summary>
    public static readonly TimeSpan PublishWindow = TimeSpan.FromMinutes(10);

    /// <summary>Azure DevOps refused the read (HTTP 403: a missing scope or permission).</summary>
    public bool IsRefused { get; init; }

    /// <summary>Why the test results could not be read (not a refusal), or null.</summary>
    public string? TestsError { get; init; }

    /// <summary>Why the coverage could not be read (not a refusal), or null.</summary>
    public string? CoverageError { get; init; }

    /// <summary>
    /// When the build finished: the check's evaluation's completion when sent, else when the app first read this check.
    /// </summary>
    public DateTimeOffset FinishedAt { get; init; }

    /// <summary>A refusal: nothing to show, the scope named on the row.</summary>
    public static CheckTests Refused(DateTimeOffset finishedAt) => new(null, null) { IsRefused = true, FinishedAt = finishedAt };

    /// <summary>Either part is empty: no test runs, or no coverage published.</summary>
    public bool HasEmpty => Tests is null or { IsEmpty: true } || Coverage is null or { IsEmpty: true };

    /// <summary>
    /// Kept for the session, not asked again on a later selection: read without an error, and not an empty part read
    /// within <see cref="PublishWindow"/> of the build finishing. A refusal is kept too, so it is not asked again on every
    /// selection; F5 asks again for everything that is not <see cref="IsComplete"/>.
    /// </summary>
    public bool IsSettled(DateTimeOffset now) =>
        IsRefused || (TestsError is null && CoverageError is null && (!HasEmpty || now - FinishedAt >= PublishWindow));

    /// <summary>Both parts read, without an error, and neither empty: what F5 does not ask again.</summary>
    public bool IsComplete => !IsRefused && TestsError is null && CoverageError is null && !HasEmpty;

    /// <summary>The row's short line, or null when the build published neither tests nor coverage.</summary>
    public string? Summary => IsRefused
        ? $"Test results not shown: the token needs the {TokenScopes.TestManagement.Label} scope"
        : RunTestRules.CheckSummary(Tests, Coverage);

    /// <summary>The first failed tests' names (<see cref="RunTestRules.MaxCheckNames"/>, then "and N more"), or null.</summary>
    public string? FailedNames => RunTestRules.CheckFailedNames(Tests);

    /// <summary>Whether a test failed: the check then opens its run on the Tests tab.</summary>
    public bool HasFailures => Tests?.HasFailures == true;

    /// <summary>
    /// Reads one check's: its test runs (1 request; their totals come with them, so the line covers every test run of the
    /// build), the failed results of its first test run with failures, at most <see cref="RunTestRules.MaxCheckNames"/>
    /// (1 request, only when <paramref name="failed"/> and a test failed), and the coverage summary (1 request). So at most
    /// one request per check per kind. Each part's failure is kept on its own; a 403 on either makes a refusal.
    /// </summary>
    public static async Task<CheckTests> ReadAsync(ActiveConnection connection, int buildId, bool failed, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        RunTests? tests = null;
        string? testsError = null;
        try
        {
            tests = await RunTestRules.ReadTestsAsync(connection, buildId, failed ? RunTestRules.MaxCheckNames : 0, cancellationToken, maxRunsRead: 1);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
        {
            return Refused(finishedAt);
        }
        catch (AdoApiException ex)
        {
            testsError = ex.Message;
        }

        RunCoverage? coverage = null;
        string? coverageError = null;
        try
        {
            coverage = await RunTestRules.ReadCoverageAsync(connection, buildId, modules: false, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
        {
            return Refused(finishedAt) with { Tests = tests };
        }
        catch (AdoApiException ex)
        {
            coverageError = ex.Message;
        }

        return new CheckTests(tests, coverage) { TestsError = testsError, CoverageError = coverageError, FinishedAt = finishedAt };
    }
}
