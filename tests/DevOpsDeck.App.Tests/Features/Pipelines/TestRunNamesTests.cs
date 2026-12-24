using System.Net;
using System.Text;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// A test run named by its test project in the run pane: the assembly one of its results names
/// (<see cref="RunTestRules.AssemblyName"/>), read for each counted test run (capped, side by side, a failure leaving the
/// run's name), never for a pull request's check.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class TestRunNamesTests
{
    // A name read: a test run's first result ($top=1) or its last ($skip=…&$top=1).
    private static bool NameRead(string request) =>
        request.Contains("/results?$top=1&", StringComparison.Ordinal) || request.Contains("/results?$skip=", StringComparison.Ordinal);

    [Test]
    public async Task Only_a_dll_or_exe_names_an_assembly_without_its_folder_or_extension()
    {
        await Assert.That(RunTestRules.AssemblyName("/agent/_work/1/s/tests/Sample.Indexer.Tests/bin/Release/net11.0/Sample.Indexer.Tests.dll")).IsEqualTo("Sample.Indexer.Tests");
        await Assert.That(RunTestRules.AssemblyName(@"D:\a\_work\1\s\bin\Sample.Api.Tests.DLL")).IsEqualTo("Sample.Api.Tests");
        await Assert.That(RunTestRules.AssemblyName("Sample.Tool.exe")).IsEqualTo("Sample.Tool");
        await Assert.That(RunTestRules.AssemblyName("Sample.Indexer.Tests.dll")).IsEqualTo("Sample.Indexer.Tests");

        // A JUnit class name, a script, a bare extension, nothing: no assembly.
        await Assert.That(RunTestRules.AssemblyName("Sample.Indexer.Ranking.RankingTests")).IsNull();
        await Assert.That(RunTestRules.AssemblyName("tests/test_search.py")).IsNull();
        await Assert.That(RunTestRules.AssemblyName("Sample.dll.config")).IsNull();
        await Assert.That(RunTestRules.AssemblyName(".dll")).IsNull();
        await Assert.That(RunTestRules.AssemblyName("  ")).IsNull();
        await Assert.That(RunTestRules.AssemblyName(null)).IsNull();
    }

    [Test]
    public async Task Runs_published_under_one_title_are_led_by_their_assemblies()
    {
        using var fixtures = new DefaultFixtures();

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9111, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);

        // Both ends name the same assembly: named. The ends name two: "… and others". A class name: the run's own name.
        await Assert.That(tests.Runs.Select(r => (r.Title, r.Subtitle))).IsEquivalentTo(
            [("Sample.Indexer.Tests", "Unit tests_1"), ("Sample.Indexer.Synonyms.Tests and others", "Unit tests_2"), ("Unit tests_3", (string?)null)],
            CollectionOrdering.Matching);
        await Assert.That(tests.TotalsLine).IsEqualTo("816 passed · 4 skipped · 820 tests");
        await Assert.That(fixtures.Requests.Count(NameRead)).IsEqualTo(6);
        await Assert.That(fixtures.Requests).Contains(r => r.Contains("Runs/30496/results?$skip=305&$top=1&", StringComparison.Ordinal));
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    // 3. One result cannot tell one assembly from several: a run whose last result is unknown keeps its name, and one whose
    // failed results already name two is "… and others" without reading its ends.
    [Test]
    public async Task A_run_is_named_only_when_both_ends_agree_and_and_others_when_two_are_seen()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains("Runs/30495/results?$skip=", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("Runs/30452/results?outcomes=", StringComparison.Ordinal)
            ? """{ "count": 2, "value": [ { "id": 1, "outcome": "Failed", "automatedTestStorage": "Sample.Search.Api.Tests.dll" }, { "id": 2, "outcome": "Failed", "automatedTestStorage": "Sample.Search.Paging.Tests.dll" } ] }"""
            : body;

        var nine = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9111, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);
        await Assert.That(nine.Runs[0].Title).IsEqualTo("Unit tests_1");

        var before = fixtures.Requests.Count;
        var seventeen = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9117, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);
        await Assert.That(seventeen.Runs.Single(r => r.Id == 30452).Title).IsEqualTo("Sample.Search.Api.Tests and others");
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("Runs/30452/results?$", StringComparison.Ordinal))).IsEqualTo(0);
    }

    // 6. Whatever a name read throws (an error the client does not turn into its own exception too), the run keeps its
    // name and the tab shows.
    [Test]
    public async Task A_name_read_that_throws_anything_leaves_that_runs_name()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Hold = uri => uri.Contains("Runs/30495/results?$top=1", StringComparison.Ordinal)
            ? Task.FromException(new InvalidOperationException("not a network error"))
            : Task.CompletedTask;
        fixtures.Capture.NoAnswer = (_, uri) => uri.Contains("Runs/30496/results?$skip=", StringComparison.Ordinal);
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("Runs/30497/results?$top=1", StringComparison.Ordinal) ? "{ not json" : body;

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9111, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);

        await Assert.That(tests.Runs.Select(r => r.Title)).IsEquivalentTo(["Unit tests_1", "Unit tests_2", "Unit tests_3"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_name_read_that_fails_or_is_refused_leaves_that_runs_name_and_never_the_section()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) =>
            uri.Contains("Runs/30495/results", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError
            : uri.Contains("Runs/30496/results", StringComparison.Ordinal) ? HttpStatusCode.Forbidden
            : null;

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9111, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);

        await Assert.That(tests.Runs.Select(r => r.Title)).IsEquivalentTo(["Unit tests_1", "Unit tests_2", "Unit tests_3"], CollectionOrdering.Matching);
        await Assert.That(tests.Total).IsEqualTo(820L);
    }

    // A read that failed is told from a result that names no assembly, and being asked to wait stops the rest.
    [Test]
    public async Task What_was_not_read_is_told_and_asked_to_wait_stops_the_rest()
    {
        using var fixtures = new DefaultFixtures();
        var tests = await RunTestRules.ReadTestRunsAsync(fixtures.Connection, 9111, CancellationToken.None);
        var good = await TestRunNames.ReadAsync(fixtures.Connection, tests, CancellationToken.None);
        await Assert.That(good.Tests.Runs[2].Assembly).IsNull();
        await Assert.That(good.Failure).IsNull();

        fixtures.Capture.MapBody = (uri, body) => uri.Contains("Build%2F9111", StringComparison.Ordinal) ? ManyRuns(15) : body;
        tests = await RunTestRules.ReadTestRunsAsync(fixtures.Connection, 9111, CancellationToken.None);
        fixtures.Capture.Status = (_, uri) => NameRead(uri) ? HttpStatusCode.TooManyRequests : null;
        var before = fixtures.Requests.Count;
        var stopped = await TestRunNames.ReadAsync(fixtures.Connection, tests, CancellationToken.None);
        await Assert.That((stopped.Failure as AdoApiException)?.Kind).IsEqualTo(AdoErrorKind.RateLimited);
        await Assert.That(fixtures.Requests.Skip(before).Where(NameRead).Distinct().Count()).IsLessThan(RunTestRules.MaxRunsNamed * 2);
    }

    [Test]
    public async Task At_most_twelve_counted_runs_are_named_and_one_test_run_is_not_named_at_all()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("Build%2F9111", StringComparison.Ordinal) ? ManyRuns(15) : body;

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9111, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);

        // Fifteen counted runs: the first twelve read at both ends (those the fixture does not answer fail, and leave the
        // run's name).
        await Assert.That(tests.Runs.Count).IsEqualTo(15);
        await Assert.That(fixtures.Requests.Count(NameRead)).IsEqualTo(RunTestRules.MaxRunsNamed * 2);
        await Assert.That(tests.Runs[0].Title).IsEqualTo("Sample.Indexer.Tests");
        await Assert.That(tests.Runs.Skip(RunTestRules.MaxRunsNamed).All(r => r.Assembly is null)).IsTrue();

        // 9145 published one test run: no list of runs is shown, so nothing is read to name it.
        var before = fixtures.Requests.Count;
        var one = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9145, RunTestRules.MaxFailedShown, CancellationToken.None, nameRuns: true);
        await Assert.That(one.Runs.Single().Assembly).IsNull();
        await Assert.That(fixtures.Requests.Skip(before).Count(NameRead)).IsEqualTo(0);
    }

    [Test]
    public async Task A_pull_requests_check_never_reads_names()
    {
        using var fixtures = new DefaultFixtures();

        var check = await CheckTests.ReadAsync(fixtures.Connection, 9117, failed: true, fixtures.Time.GetUtcNow(), CancellationToken.None);

        await Assert.That(check.Tests!.Runs.All(r => r.Assembly is null)).IsTrue();
        await Assert.That(fixtures.Requests.Count(NameRead)).IsEqualTo(0);
    }

    // A Runs - List answer with as many test runs, ids 30495 on, all green.
    private static string ManyRuns(int count)
    {
        var text = new StringBuilder("{ \"count\": ").Append(count).Append(", \"value\": [");
        for (var i = 0; i < count; i++)
        {
            text.Append(i == 0 ? string.Empty : ",")
                .Append("{ \"id\": ").Append(30495 + i).Append(", \"name\": \"Unit tests_").Append(i + 1)
                .Append("\", \"state\": \"Completed\", \"totalTests\": 10, \"passedTests\": 10, \"unanalyzedTests\": 0 }");
        }

        return text.Append("] }").ToString();
    }
}
