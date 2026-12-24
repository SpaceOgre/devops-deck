using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One test run's numbers as the answer gives them: a count the answer lacks stays null and is never shown, never
/// guessed. A small contract other slices compose (a pull request's build check).
/// </summary>
/// <param name="Name">The test run's name (as the publishing task chose it), or <c>Test run {id}</c>.</param>
/// <param name="Total">All its tests, or null.</param>
/// <param name="Passed">Passed, or null.</param>
/// <param name="Failed">Failed (Failed, Error, Timeout, Aborted), or null.</param>
/// <param name="NotExecuted">Skipped or not executed, or null.</param>
/// <param name="Duration">From its start to its completion, when both are given.</param>
/// <param name="IsInProgress">The test run has not completed: its numbers may grow.</param>
public sealed record TestRunNumbers(string Name, int? Total, int? Passed, int? Failed, int? NotExecuted, TimeSpan? Duration, bool IsInProgress)
{
    /// <summary>The test run's id (what its failed results are read by).</summary>
    public int Id { get; init; }

    /// <summary>The test run's page in the web (only an address on the organisation's own host), or null.</summary>
    public Uri? WebUrl { get; init; }

    /// <summary>
    /// Where it was published from: the stage, phase and job names of its <c>pipelineReference</c>, or null when the
    /// answer has none. Two test runs with the same place are attempts of the same job.
    /// </summary>
    public string? Place { get; init; }

    /// <summary>Its attempt at that place (stage, phase, job attempts), compared in that order; null without a place.</summary>
    public (int Stage, int Phase, int Job)? Attempt { get; init; }

    /// <summary>A later attempt of the same stage and job published its own test run: this one is not counted.</summary>
    public bool IsEarlierAttempt { get; init; }

    /// <summary>It ended as it should (<c>Completed</c>): not aborted, not waiting for somebody to look, not going on.</summary>
    public bool HasCompleted { get; init; }

    /// <summary>It completed, none of its tests failed, and each of them is known to have passed or been skipped.</summary>
    public bool NothingFailed => HasCompleted && Failed == 0 && Total is { } total && Passed is { } passed && total == (long)passed + (NotExecuted ?? 0);

    /// <summary>
    /// The test assembly its results name (<c>Sample.Indexer.Tests</c>, without folder or extension), or null: read only
    /// by the run pane and the phone (<see cref="RunTestRules.NameRunsAsync"/>), never for a pull request's check. With
    /// <see cref="HasOtherAssemblies"/>, the first of several.
    /// </summary>
    public string? Assembly { get; init; }

    /// <summary>Its results were seen to name more than one assembly: the row says "… and others".</summary>
    public bool HasOtherAssemblies { get; init; }

    /// <summary>What the row leads with: the assembly when known (<c>A and others</c> for several), else the run's name.</summary>
    public string Title => Assembly is null ? Name : HasOtherAssemblies ? $"{Assembly} and others" : Assembly;

    /// <summary>The run's name after the assembly (muted), or null when the row leads with the name.</summary>
    public string? Subtitle => Assembly is null ? null : Name;

    /// <summary>The row has a muted run name after the assembly.</summary>
    public bool HasSubtitle => Assembly is not null;

    /// <summary>One line: <c>1,204 passed · 3 failed · 12 skipped · 1,219 tests · 2m 5s</c>; an earlier attempt says so.</summary>
    public string Line => IsEarlierAttempt
        ? RunTestRules.NumbersLine(Passed, Failed, NotExecuted, Total, Duration) + " · earlier attempt, not counted"
        : RunTestRules.NumbersLine(Passed, Failed, NotExecuted, Total, Duration);
}

/// <summary>A build's test results: each test run, the totals across them, and the first failed tests.</summary>
/// <param name="Runs">The test runs, in the order Azure DevOps lists them (earlier attempts marked).</param>
/// <param name="Failed">The failed tests read, at most <see cref="RunTestRules.MaxFailedShown"/>.</param>
/// <param name="RunsCut">More test runs exist than were read (<see cref="TestClient.MaxTestRuns"/>).</param>
public sealed record RunTests(IReadOnlyList<TestRunNumbers> Runs, IReadOnlyList<FailedTest> Failed, bool RunsCut)
{
    /// <summary>More tests failed than <see cref="Failed"/> has, once they were read (<see cref="RunTestRules.ReadFailedAsync"/>).</summary>
    public bool FailedCut { get; init; }

    /// <summary>No test run: the build published no test results.</summary>
    public bool IsEmpty => Runs.Count == 0;

    /// <summary>The test runs counted: every one but an earlier attempt of a job that published again.</summary>
    public IReadOnlyList<TestRunNumbers> Counted => [.. Runs.Where(r => !r.IsEarlierAttempt)];

    /// <summary>How many test runs are earlier attempts, not counted.</summary>
    public int EarlierAttempts => Runs.Count(r => r.IsEarlierAttempt);

    /// <summary>
    /// The test runs cannot all be told apart from a rerun: two of them without a place have the same name. Then no
    /// totals are shown (a sum could count a test twice), only how many test runs there are.
    /// </summary>
    public bool MayHaveReruns => Runs.Where(r => r.Place is null).GroupBy(r => r.Name, StringComparer.Ordinal).Any(g => g.Count() > 1);

    /// <summary>Passed across the counted test runs, or null unless every one gives it.</summary>
    public long? Passed => MayHaveReruns ? null : RunTestRules.Sum(Counted, r => r.Passed);

    /// <summary>Failed across the counted test runs, or null unless every one gives it.</summary>
    public long? FailedCount => MayHaveReruns ? null : RunTestRules.Sum(Counted, r => r.Failed);

    /// <summary>Skipped or not executed across the counted test runs, or null unless every one gives it.</summary>
    public long? NotExecuted => MayHaveReruns ? null : RunTestRules.Sum(Counted, r => r.NotExecuted);

    /// <summary>All tests across the counted test runs, or null unless every one gives it.</summary>
    public long? Total => MayHaveReruns ? null : RunTestRules.Sum(Counted, r => r.Total);

    /// <summary>The duration, only for a build with one counted test run (several may run side by side, so a sum would mislead).</summary>
    public TimeSpan? Duration => Counted is [var only] ? only.Duration : null;

    /// <summary>Some counted test run has not completed.</summary>
    public bool AnyInProgress => Counted.Any(r => r.IsInProgress);

    /// <summary>Whether any test failed, by the counted test runs or by the failed tests read.</summary>
    public bool HasFailures => Counted.Any(r => r.Failed > 0) || Failed.Count > 0;

    /// <summary>
    /// The totals' line; with <see cref="MayHaveReruns"/>, <c>4 test runs, some may be reruns</c> instead of a sum.
    /// </summary>
    public string TotalsLine => MayHaveReruns
        ? $"{RunTestRules.Count(Runs.Count)} test runs, some may be reruns"
        : RunTestRules.NumbersLine(Passed, FailedCount, NotExecuted, Total, Duration);

    /// <summary>
    /// Every test that was not skipped passed: said only when every test run was read, completed and told apart from a rerun, and
    /// accounts for each of its tests.
    /// </summary>
    public bool AllPassed => !RunsCut && Passed > 0 && Counted.All(r => r.NothingFailed);

    /// <summary>"2 test runs of earlier attempts are not counted." when a rerun published its test runs again; else null.</summary>
    public string? EarlierAttemptsText => EarlierAttempts switch
    {
        0 => null,
        1 => "1 test run of an earlier attempt is not counted.",
        var n => $"{RunTestRules.Count(n)} test runs of earlier attempts are not counted.",
    };

    /// <summary>That there are more test runs than were read; else null.</summary>
    public string? RunsCutText => RunsCut ? $"Showing the first {TestClient.MaxTestRuns} test runs of this run." : null;

    /// <summary>"Showing the first 50 of 63 failed tests." when more failed than were read; else null.</summary>
    public string? FailedCutText => Failed.Count > 0 && FailedTotal is { } total && total > Failed.Count
        ? $"Showing the first {RunTestRules.Count(Failed.Count)} of {RunTestRules.Count(total)} failed tests."
        : null;

    /// <summary>How many failed in all, when known: the counted test runs' failed, at least the failed tests read.</summary>
    public long? FailedTotal => FailedCount is { } n ? Math.Max(n, Failed.Count) : null;
}

/// <summary>
/// The rules of a build's test results and coverage, and their reads (the Test area on the organisation's own host;
/// see docs/agents/run-logs-and-tests.md).
/// </summary>
public static class RunTestRules
{
    /// <summary>The most failed tests listed in the run pane.</summary>
    public const int MaxFailedShown = 50;

    /// <summary>The most test runs whose failed tests are read (one request each).</summary>
    public const int MaxRunsReadForFailures = 5;

    /// <summary>
    /// The most counted test runs the run pane names by their assembly (one result read each, unless their failed results
    /// were read already); the ones after them show their run name.
    /// </summary>
    public const int MaxRunsNamed = 12;

    /// <summary>
    /// The longest coverage entry name kept whole: 4,096 characters, a Linux agent's longest path (PATH_MAX), far over
    /// what a repository's file paths reach. A longer name is cut at its start ("…" and its last 4,095 characters), so the
    /// file name stays; it is still one line with no control characters.
    /// </summary>
    public const int MaxModuleName = 4096;

    /// <summary>The most lines of an error message shown.</summary>
    public const int MaxMessageLines = 4;

    /// <summary>The most characters of an error message shown.</summary>
    public const int MaxMessageChars = 600;

    /// <summary>The most characters of a stack trace shown.</summary>
    public const int MaxStackChars = 4000;

    /// <summary>
    /// How long after a build finished an empty answer may still fill: the Test area publishes results and coverage shortly
    /// after the build is marked finished.
    /// </summary>
    public static readonly TimeSpan PublishWindow = TimeSpan.FromMinutes(10);

    /// <summary>The most failed test names under a pull request's check.</summary>
    public const int MaxCheckNames = 3;

    /// <summary>What the pane and a check say for a 403: the scope in the app's words.</summary>
    public static readonly string ForbiddenText =
        $"Azure DevOps refused to show the test results (HTTP 403): the token needs the {TokenScopes.TestManagement.Label} scope, or your account the permission to view test results.";

    /// <summary>The outcomes counted as failed.</summary>
    private static readonly string[] _failedOutcomes = ["Failed", "Error", "Timeout", "Aborted"];

    /// <summary>The outcomes counted as skipped or not executed.</summary>
    private static readonly string[] _notExecutedOutcomes = ["NotExecuted", "NotImpacted", "Inconclusive", "Blocked", "Paused"];

    /// <summary>
    /// A test run's numbers: by outcome from <c>runStatistics</c> when the answer has it (every outcome counted, so the
    /// total is their sum), else the run's own totals (<c>totalTests</c>, <c>passedTests</c>, <c>unanalyzedTests</c> as failed;
    /// no skipped count then).
    /// </summary>
    public static TestRunNumbers Numbers(TestRun run, ActiveConnection? connection)
    {
        ArgumentNullException.ThrowIfNull(run);
        int? total, passed, failed, notExecuted;
        if (run.RunStatistics is { Count: > 0 } stats)
        {
            int Of(IEnumerable<string> outcomes) => stats.Where(s => outcomes.Contains(s.Outcome ?? string.Empty, StringComparer.OrdinalIgnoreCase)).Sum(s => s.Count ?? 0);
            passed = Of(["Passed"]);
            failed = Of(_failedOutcomes);
            notExecuted = Of(_notExecutedOutcomes);
            total = stats.Sum(s => s.Count ?? 0);
        }
        else
        {
            total = run.TotalTests;
            passed = run.PassedTests;
            failed = run.UnanalyzedTests;
            notExecuted = null;
        }

        var name = Clean(run.Name, 120) ?? $"Test run {run.Id.ToString(CultureInfo.InvariantCulture)}";
        var duration = run is { StartedDate: { } s, CompletedDate: { } c } && c >= s ? c - s : (TimeSpan?)null;
        var inProgress = !string.Equals(run.State, "Completed", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(run.State, "NeedsInvestigation", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(run.State, "Aborted", StringComparison.OrdinalIgnoreCase);
        var reference = run.PipelineReference;
        string?[] names = [reference?.StageReference?.StageName, reference?.PhaseReference?.PhaseName, reference?.JobReference?.JobName];
        var hasPlace = reference is not null && names.Any(n => !string.IsNullOrEmpty(n));
        return new TestRunNumbers(name, total, passed, failed, notExecuted, duration, inProgress)
        {
            HasCompleted = string.Equals(run.State, "Completed", StringComparison.OrdinalIgnoreCase),
            Id = run.Id,
            WebUrl = OwnedWebUrl(run.WebAccessUrl, connection),
            Place = hasPlace ? string.Join(" / ", names.Select(n => n ?? string.Empty)) : null,
            Attempt = hasPlace
                ? (reference!.StageReference?.Attempt ?? 1, reference.PhaseReference?.Attempt ?? 1, reference.JobReference?.Attempt ?? 1)
                : null,
        };
    }

    /// <summary>
    /// Marks the earlier attempts: of the test runs published from the same stage, phase and job, only the latest attempt
    /// is counted (a rerun of failed jobs publishes the same tests again). Test runs without a place are all counted.
    /// </summary>
    public static IReadOnlyList<TestRunNumbers> LatestAttempts(IReadOnlyList<TestRunNumbers> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var latest = runs.Where(r => r.Place is not null)
            .GroupBy(r => r.Place!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Max(r => r.Attempt!.Value), StringComparer.Ordinal);
        return [.. runs.Select(r => r.Place is { } place && r.Attempt!.Value.CompareTo(latest[place]) < 0 ? r with { IsEarlierAttempt = true } : r)];
    }

    /// <summary>A failed test from its result: names and texts cleaned, and cut at <paramref name="limits"/> (those of a list when left out).</summary>
    public static FailedTest Failed(TestCaseResult result, TestRunNumbers run, TestTextLimits? limits = null)
    {
        limits ??= TestTextLimits.List;
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(run);
        var title = Clean(result.TestCaseTitle, 300);
        var automated = Clean(result.AutomatedTestName, 400);
        var name = title ?? automated ?? $"Result {result.Id.ToString(CultureInfo.InvariantCulture)}";

        // The class: the automated name without its last part, when that part is the title (Orders.Tests.CartTests.Adds).
        string? className = null;
        if (automated is not null && title is not null && automated.Length > title.Length + 1
            && automated.EndsWith("." + title, StringComparison.Ordinal))
        {
            className = automated[..^(title.Length + 1)];
        }
        else if (automated is not null && title is null && automated.LastIndexOf('.') is var dot and > 0)
        {
            className = automated[..dot];
        }

        var storage = Clean(result.AutomatedTestStorage, 200);
        var container = string.Join(" · ", new[] { className, storage }.OfType<string>().Distinct(StringComparer.Ordinal));
        var (message, isMessageCut) = Cut(result.ErrorMessage, limits.MessageLines, limits.MessageChars);
        var (trace, isStackCut) = Cut(result.StackTrace, int.MaxValue, limits.StackChars);
        return new FailedTest(
            name,
            container.Length > 0 ? container : null,
            result.DurationInMs is { } ms and >= 0 ? TimeSpan.FromMilliseconds(ms) : null,
            message,
            trace,
            run.WebUrl)
        {
            ClassName = className,
            Assembly = AssemblyName(result.AutomatedTestStorage),
            IsMessageCut = isMessageCut,
            IsStackCut = isStackCut,
            RunId = run.Id,
            ResultId = result.Id,
        };
    }

    /// <summary>
    /// A build's coverage: the summary's kinds (each with a total above 0; a flavour named when the build has several), and
    /// every module whose lines (else blocks) have both a covered and a not covered count.
    /// </summary>
    public static RunCoverage Coverage(CodeCoverageSummary? summary, IReadOnlyList<BuildCoverage>? builds)
    {
        var totals = new List<CoverageNumber>();
        var data = (summary?.CoverageData ?? []).Where(d => d.CoverageStats is { Count: > 0 }).ToList();
        foreach (var flavour in data)
        {
            var suffix = data.Count > 1 ? Flavour(flavour) : null;
            foreach (var stat in flavour.CoverageStats!.OrderBy(s => s.Position ?? int.MaxValue))
            {
                if (stat is { Covered: { } covered, Total: { } total } && total > 0 && covered >= 0 && covered <= total
                    && Clean(stat.Label, 60) is { } label)
                {
                    totals.Add(new CoverageNumber(suffix is null ? label : $"{label} ({suffix})", covered, total) { Kind = label, Flavour = suffix });
                }
            }
        }

        // Modules per configuration: with several, each module is labelled with its own. Every entry is kept, its name
        // whole (a report's entry is a file's path): one listed twice is summed by the tree, never dropped.
        var configured = (builds ?? []).Select(b => (Flavour: Configuration(b.Configuration), b.Modules)).ToList();
        var several = configured.Select(c => c.Flavour).Distinct(StringComparer.Ordinal).Count() > 1;
        var modules = new List<CoverageNumber>();
        foreach (var (flavour, list) in configured)
        {
            foreach (var module in list ?? [])
            {
                if (module.Statistics is not { } s || RunFailure.CleanName(module.Name, MaxModuleName) is not { } name)
                {
                    continue;
                }

                var label = several && flavour is not null ? $"{name} ({flavour})" : name;

                if (s is { LinesCovered: { } lc, LinesNotCovered: { } ln } && lc >= 0 && ln >= 0
                    && (long)lc + ln + Math.Max(0, s.LinesPartiallyCovered ?? 0) > 0)
                {
                    modules.Add(new CoverageNumber(label, lc, (long)lc + ln + Math.Max(0, s.LinesPartiallyCovered ?? 0)) { Kind = name, Flavour = several ? flavour : null });
                }
                else if (s is { BlocksCovered: { } bc, BlocksNotCovered: { } bn } && bc >= 0 && bn >= 0 && (long)bc + bn > 0)
                {
                    modules.Add(new CoverageNumber(label, bc, (long)bc + bn) { Kind = name, Flavour = several ? flavour : null, Measure = "blocks" });
                }
            }
        }

        return new RunCoverage(totals, modules);
    }

    private static string? Configuration(CoverageConfiguration? configuration) =>
        configuration is null ? null
        : string.Join(", ", new[] { Clean(configuration.Flavor, 40), Clean(configuration.Platform, 40) }.OfType<string>()) is { Length: > 0 } text ? text : null;

    private static string? Flavour(CodeCoverageData data) =>
        string.Join(", ", new[] { Clean(data.BuildFlavor, 40), Clean(data.BuildPlatform, 40) }.OfType<string>()) is { Length: > 0 } text ? text : null;

    /// <summary>
    /// Reads a build's test results: its test runs (1 request), then the failed results of the test runs with failures,
    /// in order, one page each, until <paramref name="maxFailed"/> are read or <paramref name="maxRunsRead"/> test runs
    /// were read (<see cref="MaxRunsReadForFailures"/> when left out). A 403 says which scope is missing.
    /// </summary>
    public static async Task<RunTests> ReadTestsAsync(
        ActiveConnection connection, int buildId, int maxFailed, CancellationToken cancellationToken, int maxRunsRead = MaxRunsReadForFailures, bool nameRuns = false)
    {
        var tests = await ReadFailedAsync(connection, await ReadTestRunsAsync(connection, buildId, cancellationToken), maxFailed, cancellationToken, maxRunsRead);

        // Names show only in the list of test runs, which a build with one test run does not have.
        return nameRuns && tests.Runs.Count > 1 ? await NameRunsAsync(connection, tests, cancellationToken) : tests;
    }

    /// <summary>Reads a build's test runs with their numbers, and none of their tests (1 request).</summary>
    public static async Task<RunTests> ReadTestRunsAsync(ActiveConnection connection, int buildId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            var runs = await connection.Tests.ListRunsForBuildAsync(connection.Project, buildId, cancellationToken: cancellationToken);
            return new RunTests(LatestAttempts([.. runs.Select(r => Numbers(r, connection))]), [], runs.Count >= TestClient.MaxTestRuns);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
        {
            throw Forbidden(ex);
        }
    }

    /// <summary>
    /// Reads the failed results of the test runs in <paramref name="tests"/> that have any: one page each, within the limits of
    /// <see cref="ReadTestsAsync"/>, their texts cut at <paramref name="limits"/>.
    /// </summary>
    public static async Task<RunTests> ReadFailedAsync(
        ActiveConnection connection, RunTests tests, int maxFailed, CancellationToken cancellationToken, int maxRunsRead = MaxRunsReadForFailures, TestTextLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tests);
        var failed = new List<FailedTest>();
        var read = 0;
        var cut = false;
        try
        {
            foreach (var run in tests.Counted.Where(r => r.Id > 0 && (r.Failed is > 0 || (r.Failed is null && r.IsInProgress is false && r.Passed != r.Total))))
            {
                if (failed.Count >= maxFailed || read >= maxRunsRead)
                {
                    cut = true;
                    break;
                }

                read++;
                var top = Math.Min(maxFailed - failed.Count, TestClient.MaxResultsPerCall);
                var results = await connection.Tests.ListFailedResultsAsync(connection.Project, run.Id, top, cancellationToken);
                failed.AddRange(results.Take(top).Select(r => Failed(r, run, limits)));

                // A full page of a test run that does not say how many failed may not be its last.
                cut |= run.Failed is null && results.Count >= top;
            }
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
        {
            throw Forbidden(ex);
        }

        return tests with { Failed = failed, FailedCut = cut || tests.Counted.Sum(r => (long)(r.Failed ?? 0)) > failed.Count };
    }

    /// <summary>
    /// Names the counted test runs by their test assembly (the run pane, and the phone's page of tests). One result cannot tell whether a test run
    /// holds one assembly or several (VSTest runs every DLL a step finds into one test run), so each of the first
    /// <see cref="MaxRunsNamed"/> counted test runs is read at both ends: its first result and its last (two requests; one
    /// for a run of one result; none when its failed results already named two assemblies or its count is unknown), side
    /// by side within one <see cref="Shared.Sync.RequestGate"/>. A run is named when every result seen (both ends and its
    /// failed results read before) names the same assembly; "A and others" when they name more than one; otherwise (an end
    /// unread, failed or naming none) it keeps its own name. A read that fails, whatever the error, never fails the tab.
    /// </summary>
    public static async Task<RunTests> NameRunsAsync(ActiveConnection connection, RunTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tests);
        var seen = tests.Failed.Where(f => f.Assembly is not null).ToLookup(f => f.RunId, f => f.Assembly!);
        var toName = tests.Counted.Where(r => r.Id > 0).Take(MaxRunsNamed).ToList();
        using var gate = new Shared.Sync.RequestGate(Shared.Sync.RequestGate.PerRefresh);

        // The assembly at one end of a run's results: null when the read failed or the result names none.
        async Task<string?> EndAsync(int runId, int skip)
        {
            try
            {
                var results = await gate.RunAsync(ct => connection.Tests.ListResultsAsync(connection.Project, runId, 1, skip, ct), cancellationToken);
                return results.Select(r => AssemblyName(r.AutomatedTestStorage)).FirstOrDefault(a => a is not null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Any error (the client turns transport, timeout and JSON errors into AdoApiException; anything else too):
                // the run keeps its name.
                return null;
            }
        }

        async Task<(int Id, string? Assembly, bool Others)> NameAsync(TestRunNumbers run)
        {
            var known = seen[run.Id].Distinct(StringComparer.Ordinal).ToList();
            if (known.Count > 1)
            {
                return (run.Id, known[0], true);
            }

            if (run.Total is not { } total || total < 1)
            {
                return (run.Id, null, false);
            }

            var ends = total == 1 ? [EndAsync(run.Id, 0)] : new[] { EndAsync(run.Id, 0), EndAsync(run.Id, total - 1) };
            var names = await Task.WhenAll(ends);
            if (names.Any(n => n is null))
            {
                // An end unread or naming nothing: one assembly cannot be told, unless what was seen already names two.
                var some = known.Concat(names.OfType<string>()).Distinct(StringComparer.Ordinal).ToList();
                return some.Count > 1 ? (run.Id, some[0], true) : (run.Id, null, false);
            }

            var all = names.OfType<string>().Concat(known).Distinct(StringComparer.Ordinal).ToList();
            return (run.Id, all[0], all.Count > 1);
        }

        var named = (await Task.WhenAll(toName.Select(NameAsync))).ToDictionary(n => n.Id);
        return tests with
        {
            Runs = [.. tests.Runs.Select(r => named.TryGetValue(r.Id, out var n) && n.Assembly is not null ? r with { Assembly = n.Assembly, HasOtherAssemblies = n.Others } : r)],
        };
    }

    /// <summary>
    /// The test assembly a result's <c>automatedTestStorage</c> names: its file name without the folder and without
    /// <c>.dll</c> or <c>.exe</c> (<c>/agent/…/Sample.Indexer.Tests.dll</c> gives <c>Sample.Indexer.Tests</c>). Anything
    /// else (a JUnit class name, a script's path) names no assembly: null, and the run keeps its name. See
    /// docs/agents/quirks.md for what is documented and what is assumed.
    /// </summary>
    public static string? AssemblyName(string? storage)
    {
        if (Clean(storage, 400) is not { } text)
        {
            return null;
        }

        var file = text[(text.LastIndexOfAny(['/', '\\']) + 1)..];
        foreach (var extension in (string[])[".dll", ".exe"])
        {
            if (file.Length > extension.Length && file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return Clean(file[..^extension.Length], 120);
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a build's coverage: the summary (1 request; a 404 is no summary) and, with <paramref name="modules"/>, the
    /// modules (1 request). The two reads stand alone: one failing (the summary is an assumed route) leaves the other's
    /// numbers, marked with what failed. Only when both fail, or a 403 says which scope is missing, does it throw.
    /// </summary>
    public static async Task<RunCoverage> ReadCoverageAsync(ActiveConnection connection, int buildId, bool modules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        CodeCoverageSummary? summary = null;
        AdoApiException? summaryError = null;
        try
        {
            summary = await connection.Tests.GetCoverageSummaryAsync(connection.Project, buildId, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound)
        {
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
        {
            throw Forbidden(ex);
        }
        catch (AdoApiException ex)
        {
            summaryError = ex;
        }

        IReadOnlyList<BuildCoverage>? builds = null;
        AdoApiException? modulesError = null;
        if (modules)
        {
            try
            {
                builds = await connection.Tests.GetCoverageModulesAsync(connection.Project, buildId, cancellationToken);
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound)
            {
            }
            catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.Forbidden)
            {
                throw Forbidden(ex);
            }
            catch (AdoApiException ex)
            {
                modulesError = ex;
            }
        }

        if (summaryError is not null && (!modules || modulesError is not null))
        {
            throw summaryError;
        }

        return Coverage(summary, builds) with { SummaryFailed = summaryError is not null, ModulesFailed = modulesError is not null };
    }

    private static AdoApiException Forbidden(AdoApiException ex) =>
        new(AdoErrorKind.Forbidden, ForbiddenText, ex.StatusCode, ex.RequestPath, innerException: ex);

    /// <summary>The web page of a test run, only when the answer's address is https on the organisation's own host.</summary>
    public static Uri? OwnedWebUrl(string? address, ActiveConnection? connection) =>
        connection is not null && Uri.TryCreate(address, UriKind.Absolute, out var uri) && connection.Organization.Owns(uri) ? uri : null;

    /// <summary>The sum of a number across test runs, or null unless every run gives it (a partial sum would mislead).</summary>
    public static long? Sum(IReadOnlyList<TestRunNumbers> runs, Func<TestRunNumbers, int?> of)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(of);
        if (runs.Count == 0)
        {
            return null;
        }

        var sum = 0L;
        foreach (var run in runs)
        {
            if (of(run) is not { } n)
            {
                return null;
            }

            sum += n;
        }

        return sum;
    }

    /// <summary>
    /// <c>1,204 passed · 3 failed · 12 skipped · 1,219 tests · 2m 5s</c>: each part only when known; "0 failed" is left
    /// out, as are 0 skipped.
    /// </summary>
    public static string NumbersLine(long? passed, long? failed, long? notExecuted, long? total, TimeSpan? duration)
    {
        var parts = new List<string>();
        if (passed is { } p)
        {
            parts.Add($"{Count(p)} passed");
        }

        if (failed is > 0)
        {
            parts.Add($"{Count(failed.Value)} failed");
        }

        if (notExecuted is > 0)
        {
            parts.Add($"{Count(notExecuted.Value)} skipped");
        }

        if (total is { } t)
        {
            parts.Add(t == 1 ? "1 test" : $"{Count(t)} tests");
        }

        if (duration is { } d)
        {
            parts.Add(DurationText(d));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>A pull request check's short line: <c>1,204 passed · 3 failed · 82.4 % lines</c>; null when nothing is known.</summary>
    public static string? CheckSummary(RunTests? tests, RunCoverage? coverage)
    {
        var parts = new List<string>();
        if (tests is { IsEmpty: false, MayHaveReruns: true })
        {
            parts.Add($"{Count(tests.Runs.Count)} test runs, some may be reruns");
        }
        else if (tests is { IsEmpty: false })
        {
            if (tests.Passed is { } p)
            {
                parts.Add($"{Count(p)} passed");
            }

            if (tests.FailedCount is > 0)
            {
                parts.Add($"{Count(tests.FailedCount.Value)} failed");
            }
        }

        if (coverage?.Headline is { } headline)
        {
            var flavours = coverage.Flavours;
            parts.Add(flavours > 1
                ? $"{headline.PercentText} {headline.Kind.ToLowerInvariant()} (lowest of {Count(flavours)})"
                : $"{headline.PercentText} {headline.Kind.ToLowerInvariant()}");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    /// <summary>The first failed tests' names under a check: up to <see cref="MaxCheckNames"/>, then "and N more".</summary>
    public static string? CheckFailedNames(RunTests? tests)
    {
        if (tests is null || tests.Failed.Count == 0)
        {
            return null;
        }

        var names = tests.Failed.Take(MaxCheckNames).Select(f => f.Name).ToList();
        var text = string.Join(", ", names);
        if (tests.FailedTotal is not { } total)
        {
            // The total is not known (a count missing, or some test runs may be reruns): only whether there are more.
            return tests.Failed.Count > names.Count ? $"{text} and more" : text;
        }

        var more = total - names.Count;
        return more > 0 ? $"{text} and {Count(more)} more" : text;
    }

    /// <summary>
    /// A finished run's failed tests in one sentence: <c>3 of 1,204 tests failed</c>. Two test runs that may be one run twice
    /// are not added up: what failed in one may have passed in the other.
    /// </summary>
    public static string FailedText(RunTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);
        return tests switch
        {
            { MayHaveReruns: true } => "Tests failed; some of the test runs may be reruns",
            { FailedTotal: { } failed, Total: { } total } => $"{Count(failed)} of {(total == 1 ? "1 test" : $"{Count(total)} tests")} failed",
            { FailedTotal: { } failed } => $"{(failed == 1 ? "1 test" : $"{Count(failed)} tests")} failed",
            _ => "Tests failed",
        };
    }

    /// <summary>A count with thousands separators: <c>1,204</c>.</summary>
    public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A percent from tenths of a percent, with one decimal: <c>82.4 %</c> for 824.</summary>
    public static string PercentText(long tenths) =>
        string.Create(CultureInfo.InvariantCulture, $"{tenths / 10}.{tenths % 10} %");

    /// <summary>A test's duration: <c>340 ms</c>, <c>4.2 s</c>, <c>2m 5s</c>.</summary>
    public static string DurationText(TimeSpan d) => d.TotalSeconds switch
    {
        < 1 => $"{((int)d.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms",
        < 60 => $"{(Math.Floor(d.TotalSeconds * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture)} s",
        _ => PipelineRunRules.Duration(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch + d, DateTimeOffset.UnixEpoch + d),
    };

    /// <summary>One line of a name, cleaned (<see cref="RunFailure.Clean"/>), or null.</summary>
    public static string? Clean(string? text, int max) => RunFailure.Clean(text, max);

    /// <summary>
    /// Text written by a test framework, made safe to show as plain text: each line cleaned of escape sequences, control
    /// characters and bidirectional marks (<see cref="RunFailure.Clean"/>), empty lines dropped, at most
    /// <paramref name="maxLines"/> lines and <paramref name="maxChars"/> characters (with an ellipsis past them). Null when
    /// nothing is left.
    /// </summary>
    public static string? Lines(string? text, int maxLines, int maxChars) => Cut(text, maxLines, maxChars).Text;

    /// <summary><see cref="Lines"/>, and whether anything of the text was left out.</summary>
    private static (string? Text, bool IsCut) Cut(string? text, int maxLines, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (null, false);
        }

        var kept = new StringBuilder();
        var count = 0;
        var cut = false;
        var isLineCut = false;
        foreach (var raw in text.Split(['\r', '\n']))
        {
            if (RunFailure.Clean(raw, Math.Max(2, maxChars)) is not { } line)
            {
                continue;
            }

            if (count == maxLines)
            {
                cut = true;
                break;
            }

            // One line over the cap comes back cut already, with an ellipsis of its own.
            isLineCut |= raw.Length > maxChars && RunFailure.Clean(raw, int.MaxValue)!.Length > Math.Max(2, maxChars);

            // A line that does not fit is kept as far as it fits (so one long line is never lost whole).
            var room = maxChars - kept.Length - (kept.Length > 0 ? 1 : 0);
            if (line.Length > room)
            {
                if (room > 0)
                {
                    kept.Append(kept.Length > 0 ? "\n" : string.Empty).Append(line, 0, room);
                }

                cut = true;
                break;
            }

            if (kept.Length > 0)
            {
                kept.Append('\n');
            }

            kept.Append(line);
            count++;
        }

        return kept.Length == 0 ? (null, false) : (cut ? kept.Append(" …").ToString() : kept.ToString(), cut || isLineCut);
    }
}
