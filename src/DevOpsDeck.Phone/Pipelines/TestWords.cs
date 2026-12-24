using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Pipelines;

/// <summary>The line for a run's tests on the run's page.</summary>
/// <param name="Failed">How many failed, to stand out (<c>6 failed</c>), or null.</param>
/// <param name="Text">The rest: <c>1,084 passed, 12 skipped</c>, or why there are no numbers.</param>
public sealed record TestsLine(string? Failed, string Text)
{
    /// <summary>That the numbers are from before (<c>From 09:41: could not be read again</c>); null when they are not.</summary>
    public string? Before { get; init; }

    /// <summary>The numbers in one line.</summary>
    public string Whole => string.Join(", ", new[] { Failed, Text }.Where(t => !string.IsNullOrEmpty(t)));

    /// <summary>All of it as one sentence, for a screen reader.</summary>
    public string Spoken => Before is null ? Whole : $"{Whole}. {Before}";
}

/// <summary>A number over the page of tests: <c>6</c>, <c>Failed</c>.</summary>
public sealed record TestNumber(string Name, long Count, StatusKind Status);

/// <summary>A test run in the list under the failed tests.</summary>
/// <param name="Id">The test run's id.</param>
/// <param name="Name">Its test project when that was read, else the name it was published under.</param>
/// <param name="Text">Its numbers in words.</param>
/// <param name="Status">Its icon.</param>
/// <param name="Address">Its page in the browser, for one with failed tests; else null.</param>
public sealed record TestRunLine(int Id, string Name, string Text, StatusKind Status, Uri? Address);

/// <summary>The code coverage in two lines: <c>77.3 % of the lines</c>, <c>18,342 of 23,710</c>.</summary>
public sealed record CoverageLine(string Percent, string Counts);

/// <summary>
/// A run's tests in a phone's words. What counts is the desktop's (<see cref="RunTestRules"/>): only the latest attempt, no sums when
/// test runs may be reruns, and a number the answer lacks is left out.
/// </summary>
public static class TestWords
{
    /// <summary>The most of a message's first line that a row holds.</summary>
    public const int MaxFirstLine = 200;

    /// <summary>Under a message or a stack that was cut.</summary>
    public const string CutText = "It is longer than what is shown here. The browser has all that Azure DevOps kept.";

    /// <summary>Instead of a message. A test that ran as several (cases, reruns) may have one for each, which the app does not read.</summary>
    public const string NoMessage = "There is no message here. The browser may have more.";

    private const string SomeFailed = "Some failed";

    public static TestsLine Line(RunTests tests, bool isGoing)
    {
        ArgumentNullException.ThrowIfNull(tests);
        if (tests.MayHaveReruns)
        {
            return new(tests.HasFailures ? SomeFailed : null, tests.TotalsLine);
        }

        var failed = tests.FailedTotal is > 0 and var n ? $"{RunTestRules.Count(n)} failed" : tests.HasFailures ? SomeFailed : null;
        var rest = Numbers(tests.Passed, tests.NotExecuted);
        if (failed is null && rest.Length == 0)
        {
            rest = tests.Counted.Count == 1 ? "1 test run" : $"{RunTestRules.Count(tests.Counted.Count)} test runs";
        }

        // Only what was read: neither is what the run has in the end.
        var limit = tests.RunsCut ? $" in the first {TestClient.MaxTestRuns} test runs" : isGoing || tests.AnyInProgress ? " so far" : string.Empty;
        return rest.Length == 0 ? new(failed + limit, string.Empty) : new(failed, rest + limit);
    }

    /// <summary><c>1,102 tests</c>, or null when that is not known.</summary>
    public static string? Total(RunTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);
        return tests.Total is not { } total ? null : total == 1 ? "1 test" : $"{RunTestRules.Count(total)} tests";
    }

    /// <summary>The numbers that are known, failed first.</summary>
    public static IReadOnlyList<TestNumber> Numbers(RunTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);
        var numbers = new List<TestNumber>();
        Add("Failed", tests.FailedTotal, StatusKind.Failed);
        Add("Passed", tests.Passed, StatusKind.Succeeded);
        Add("Skipped", tests.NotExecuted, StatusKind.Neutral);
        return numbers;

        void Add(string name, long? count, StatusKind status)
        {
            if (count is { } known)
            {
                numbers.Add(new(name, known, known == 0 ? StatusKind.Neutral : status));
            }
        }
    }

    /// <summary>What to know of the numbers: what they leave out, and that they may grow.</summary>
    public static IReadOnlyList<string> Notes(RunTests tests, bool isGoing)
    {
        ArgumentNullException.ThrowIfNull(tests);
        return
        [
            .. new[]
            {
                tests is { HasFailures: true, FailedTotal: null } ? "Some tests failed. How many in all is not known." : null,
                tests.MayHaveReruns ? $"{tests.TotalsLine}: they are not added up." : null,
                isGoing ? "The run is still running: these results may be partial."
                    : tests.AnyInProgress ? "A test run has not finished: these results may be partial." : null,
                tests.EarlierAttemptsText,
                tests.RunsCutText is { } cut ? $"{cut} The browser has all of them." : null,
            }.OfType<string>(),
        ];
    }

    /// <summary>
    /// The counted test runs, with the names in <paramref name="named"/>. They are called test projects only when each was
    /// read to be one, and another than the others.
    /// </summary>
    public static (string Heading, IReadOnlyList<TestRunLine> Lines) Runs(RunTests tests, RunTests? named)
    {
        ArgumentNullException.ThrowIfNull(tests);
        var names = (named?.Runs ?? []).Where(r => r.Id > 0 && r.Assembly is not null).DistinctBy(r => r.Id).ToDictionary(r => r.Id);
        var runs = tests.Counted.Select(r => names.TryGetValue(r.Id, out var n) ? r with { Assembly = n.Assembly, HasOtherAssemblies = n.HasOtherAssemblies } : r).ToList();
        var titles = runs.CountBy(r => r.Title, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var areProjects = runs.TrueForAll(r => r is { Assembly: not null, HasOtherAssemblies: false }) && titles.Count == runs.Count;
        return (areProjects ? "Test projects" : "Test runs", [.. runs.Select(r =>
        {
            // Two of one name stay two rows, told apart by what they were published as and where.
            var other = titles[r.Title] > 1 ? string.Join(", ", new[] { r.Subtitle, r.Place }.OfType<string>()) : string.Empty;
            var name = other.Length > 0 ? $"{r.Title} ({other})" : r.Title;
            return new TestRunLine(r.Id, name, Text(r), Status(r), r.Failed > 0 ? r.WebUrl : null);
        })]);
    }

    /// <summary>A failed test's second line in a list: its class without the namespace, and how long it took.</summary>
    public static string? Place(FailedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return Join(ShortClass(test), test.DurationText);
    }

    /// <summary>The same on its own page, with its test project before it.</summary>
    public static string? WholePlace(FailedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return Join(test.Assembly, ShortClass(test), test.DurationText);
    }

    /// <summary>The first line of its message, for a row.</summary>
    public static string? FirstLine(FailedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return RunTestRules.Clean(test.Message, MaxFirstLine);
    }

    /// <summary>What Copy takes: the test's name and class, and the texts as they are shown.</summary>
    public static string Copied(FailedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // A test without a title is called by its whole name, which has the class.
        var name = test.ClassName is { } type && !test.Name.StartsWith($"{type}.", StringComparison.Ordinal) ? $"{type}.{test.Name}" : test.Name;
        return string.Join("\n\n", new[] { name, test.Message, test.Stack }.OfType<string>());
    }

    /// <summary>The coverage's one kind that a short summary shows; null when none was published.</summary>
    public static CoverageLine? Coverage(RunCoverage? coverage)
    {
        if (coverage?.Headline is not { } number)
        {
            return null;
        }

        var counts = $"{RunTestRules.Count(number.Covered)} of {RunTestRules.Count(number.Total)}";
        return new($"{number.PercentText} of the {number.Kind.ToLowerInvariant()}",
            coverage.Flavours > 1 ? $"{counts}, the lowest of {RunTestRules.Count(coverage.Flavours)} configurations" : counts);
    }

    private static string Text(TestRunNumbers run)
    {
        var soFar = run.IsInProgress ? " so far" : string.Empty;
        if (run.Failed is > 0 and var failed)
        {
            return (run.Total is { } total ? $"{RunTestRules.Count(failed)} of {RunTestRules.Count(total)} failed" : $"{RunTestRules.Count(failed)} failed") + soFar;
        }

        return Join(Numbers(run.Passed, run.NotExecuted) is { Length: > 0 } numbers ? numbers + soFar : null, run.Duration is { } d ? RunTestRules.DurationText(d) : null)
            ?? "Azure DevOps gives no numbers of it";
    }

    private static StatusKind Status(TestRunNumbers run) =>
        run.Failed is > 0 ? StatusKind.Failed : run.IsInProgress ? StatusKind.Running : run.NothingFailed && run.Passed > 0 ? StatusKind.Succeeded : StatusKind.Neutral;

    private static string Numbers(long? passed, long? skipped) => Join(
        passed is { } p ? $"{RunTestRules.Count(p)} passed" : null, skipped is > 0 and var s ? $"{RunTestRules.Count(s)} skipped" : null) ?? string.Empty;

    private static string? ShortClass(FailedTest test) => test.ClassName is { } name ? name[(name.LastIndexOf('.') + 1)..] : null;

    private static string? Join(params string?[] parts) => string.Join(", ", parts.OfType<string>()) is { Length: > 0 } text ? text : null;
}
