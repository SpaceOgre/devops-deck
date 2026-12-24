using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// A pipeline run's Tests and Coverage sections: the rules that turn the Test area's answers into numbers and rows
/// (<see cref="RunTestRules"/>), and the run pane that reads them on demand (<see cref="RunTestsViewModel"/>).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RunTestsTests
{
    private static TestRun Run(int id, string? name, int? passed, int? failed, int? notExecuted, string state = "Completed") =>
        new(id, name, state, null, null, null, null, null,
            [new RunStatistic("Passed", passed), new RunStatistic("Failed", failed), new RunStatistic("NotExecuted", notExecuted)],
            new DateTimeOffset(2026, 12, 14, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 14, 7, 2, 30, TimeSpan.Zero), null);

    private static readonly string[] _threeNames = ["A", "B", "C"];

    private static TestRun Sparse(int id) => new(id, null, null, null, null, null, null, null, null, null, null, null);

    // --- Rules -----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Totals_add_up_across_several_test_runs_and_a_duration_shows_for_one_run_only()
    {
        var tests = new RunTests([RunTestRules.Numbers(Run(1, "Unit tests", 812, 0, 6), null), RunTestRules.Numbers(Run(2, "API tests", 141, 4, 0), null)], [], false);

        await Assert.That(tests.Passed).IsEqualTo(953);
        await Assert.That(tests.FailedCount).IsEqualTo(4);
        await Assert.That(tests.NotExecuted).IsEqualTo(6);
        await Assert.That(tests.Total).IsEqualTo(963);
        await Assert.That(tests.Duration).IsNull();
        await Assert.That(tests.TotalsLine).IsEqualTo("953 passed · 4 failed · 6 skipped · 963 tests");
        await Assert.That(tests.HasFailures).IsTrue();

        var one = new RunTests([RunTestRules.Numbers(Run(1, "Unit tests", 1204, 0, 0), null)], [], false);
        await Assert.That(one.TotalsLine).IsEqualTo("1,204 passed · 1,204 tests · 2m 30s");
    }

    [Test]
    public async Task A_total_a_test_run_does_not_give_is_not_guessed()
    {
        // A sparse run gives no numbers: the sums say nothing rather than count it as zero.
        var tests = new RunTests([RunTestRules.Numbers(Run(1, "Unit tests", 10, 0, 0), null), RunTestRules.Numbers(Sparse(2), null)], [], false);

        await Assert.That(tests.Passed).IsNull();
        await Assert.That(tests.Total).IsNull();
        await Assert.That(tests.Runs[1].Name).IsEqualTo("Test run 2");
        await Assert.That(tests.Runs[1].IsInProgress).IsTrue();
    }

    [Test]
    public async Task Without_statistics_the_runs_own_totals_count_and_nothing_is_said_of_skipped_tests()
    {
        var run = new TestRun(3, "Unit tests", "Completed", 20, 17, 3, null, null, null, null, null, null);

        var numbers = RunTestRules.Numbers(run, null);

        await Assert.That((numbers.Total, numbers.Passed, numbers.Failed, numbers.NotExecuted)).IsEqualTo((20, 17, 3, (int?)null));
        await Assert.That(numbers.IsInProgress).IsFalse();
    }

    [Test]
    public async Task A_failed_tests_class_comes_from_its_automated_name_and_its_texts_are_capped()
    {
        var message = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"line {i}"));
        var result = new TestCaseResult(1, "Adds_an_item", "Sample.Cart.Tests.CartTests.Adds_an_item", "Sample.Cart.Tests.dll", "Failed", 1500, message,
            new string('x', RunTestRules.MaxStackChars + 100), null);

        var test = RunTestRules.Failed(result, RunTestRules.Numbers(Run(1, "Unit tests", 1, 1, 0), null));

        await Assert.That(test.Name).IsEqualTo("Adds_an_item");
        await Assert.That(test.Container).IsEqualTo("Sample.Cart.Tests.CartTests · Sample.Cart.Tests.dll");
        await Assert.That(test.DurationText).IsEqualTo("1.5 s");
        await Assert.That(test.Message!.Split('\n').Length).IsEqualTo(RunTestRules.MaxMessageLines);
        await Assert.That(test.Message).EndsWith("…");
        await Assert.That(test.Stack!.Length).IsLessThanOrEqualTo(RunTestRules.MaxStackChars + 2);
    }

    /// <summary>The page of one test keeps more than a list does; the list's texts are as they were.</summary>
    [Test]
    public async Task A_page_keeps_more_of_a_failed_tests_texts_and_says_when_they_are_cut()
    {
        var run = RunTestRules.Numbers(Run(1, "Unit tests", 1, 1, 0), null);
        var message = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"line {i}"));
        var result = new TestCaseResult(1, "Adds", "Sample.CartTests.Adds", "Sample.Cart.Tests.dll", "Failed", 1, message, "at Cart", null);

        var (inList, onPage) = (RunTestRules.Failed(result, run), RunTestRules.Failed(result, run, TestTextLimits.Page));

        await Assert.That((inList.IsMessageCut, inList.IsStackCut)).IsEqualTo((true, false));
        await Assert.That((onPage.Message, onPage.IsMessageCut)).IsEqualTo((message, false));
        await Assert.That((onPage.ClassName, onPage.Assembly)).IsEqualTo(("Sample.CartTests", "Sample.Cart.Tests"));

        // One line over the limit is cut inside the line, which counts too.
        var stack = new string('x', TestTextLimits.Page.StackChars + 1);
        await Assert.That(RunTestRules.Failed(result with { StackTrace = stack }, run, TestTextLimits.Page).IsStackCut).IsTrue();
        await Assert.That(RunTestRules.Failed(result with { StackTrace = stack[1..] }, run, TestTextLimits.Page).IsStackCut).IsFalse();
        await Assert.That(TestTextLimits.List).IsEqualTo(new TestTextLimits(4, 600, 4000));
    }

    [Test]
    public async Task Coverage_shows_only_the_kinds_the_answer_gives_and_never_a_percent_without_a_total()
    {
        var summary = new CodeCoverageSummary(
            [new CodeCoverageData("Release", "Any CPU", [
                new CodeCoverageStatistics("Blocks", 2, 27311, 36004),
                new CodeCoverageStatistics("Lines", 4, 9243, 11217),
                new CodeCoverageStatistics("Branches", 5, 10, 0),
                new CodeCoverageStatistics("Functions", 6, 5, null),
            ])],
            "finalized");

        var coverage = RunTestRules.Coverage(summary, null);

        await Assert.That(coverage.Totals.Select(t => t.Label)).IsEquivalentTo(["Blocks", "Lines"], CollectionOrdering.Matching);
        await Assert.That(coverage.Headline!.Label).IsEqualTo("Lines");
        await Assert.That(coverage.Headline.PercentText).IsEqualTo("82.4 %");
        await Assert.That(coverage.Headline.CountText).IsEqualTo("9,243 / 11,217");
        await Assert.That(RunTestRules.Coverage(new CodeCoverageSummary(null, "noCoverageData"), []).IsEmpty).IsTrue();
    }

    [Test]
    public async Task Every_module_with_numbers_is_kept_with_its_measure()
    {
        var modules = Enumerable.Range(1, 25)
            .Select(i => new ModuleCoverage($"Module{i:00}.dll", new CoverageStatistics(null, null, i, 100 - i, 0)))
            .Append(new ModuleCoverage("NoNumbers.dll", new CoverageStatistics(null, null, null, null, null)))
            .Append(new ModuleCoverage("Blocks.dll", new CoverageStatistics(1, 99, null, null, null)))
            .ToList();

        var coverage = RunTestRules.Coverage(null, [new BuildCoverage(modules, "finalized")]);

        // No cap of 20: every module with numbers, in the answer's order; the one without numbers is left out.
        await Assert.That(coverage.Modules.Count).IsEqualTo(26);
        await Assert.That(coverage.Modules[0].Label).IsEqualTo("Module01.dll");
        await Assert.That(coverage.Modules[0].Measure).IsEqualTo("lines");
        await Assert.That(coverage.Modules[^1].Label).IsEqualTo("Blocks.dll");
        await Assert.That(coverage.Modules[^1].Measure).IsEqualTo("blocks");
        await Assert.That(coverage.Totals).IsEmpty();
    }

    [Test]
    public async Task A_percent_is_rounded_down_so_it_never_claims_more_than_was_covered()
    {
        await Assert.That(new CoverageNumber("Lines", 82499, 100000).PercentText).IsEqualTo("82.4 %");
        await Assert.That(new CoverageNumber("Lines", 9999, 10000).PercentText).IsEqualTo("99.9 %");
        await Assert.That(new CoverageNumber("Lines", 7, 7).PercentText).IsEqualTo("100.0 %");
        await Assert.That(new CoverageNumber("Lines", 0, 7).PercentText).IsEqualTo("0.0 %");
    }

    [Test]
    public async Task Numbers_are_whole_numbers_that_do_not_overflow()
    {
        // The tenth in integers: 1/3 is 33.3 %, never 33.4 % from a double that rounds up.
        await Assert.That(new CoverageNumber("Lines", 1, 3).Tenths).IsEqualTo(333L);
        await Assert.That(new CoverageNumber("Lines", int.MaxValue - 1, int.MaxValue).PercentText).IsEqualTo("99.9 %");

        // A module's covered and not covered counts add up past int.MaxValue.
        var big = RunTestRules.Coverage(null, [new BuildCoverage([new ModuleCoverage("Big.dll", new CoverageStatistics(null, null, int.MaxValue, int.MaxValue, 0))], null)]);
        await Assert.That(big.Modules.Single().Total).IsEqualTo(2L * int.MaxValue);
        await Assert.That(big.Modules.Single().PercentText).IsEqualTo("50.0 %");

        // Totals across test runs as long.
        var runs = new RunTests([RunTestRules.Numbers(Run(1, "A", int.MaxValue, 0, 0), null), RunTestRules.Numbers(Run(2, "B", int.MaxValue, 0, 0), null)], [], false);
        await Assert.That(runs.Passed).IsEqualTo(2L * int.MaxValue);
    }

    [Test]
    public async Task A_test_run_without_an_id_is_counted_but_its_results_are_not_asked_for()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("buildUri=vstfs%3A%2F%2F%2FBuild%2FBuild%2F9117", StringComparison.Ordinal)
            ? body.Replace("\"id\": 30452", "\"id\": 0", StringComparison.Ordinal)
            : body;

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9117, RunTestRules.MaxFailedShown, CancellationToken.None);

        // 30452 lost its id: its four failures count, only 30453's results are read.
        await Assert.That(tests.FailedCount).IsEqualTo(6L);
        await Assert.That(tests.Failed.Count).IsEqualTo(2);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/results?", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task Only_the_latest_attempt_of_a_job_is_counted_and_read()
    {
        static TestRun Attempt(int id, string job, int attempt, int passed, int failed) =>
            Run(id, $"{job} tests", passed, failed, 0) with
            {
                PipelineReference = new TestPipelineReference(1, new TestStageReference("Build", 1), new TestPhaseReference(job, attempt), new TestJobReference("__default", attempt)),
            };

        var runs = RunTestRules.LatestAttempts([.. new[] { Attempt(1, "Api", 1, 90, 10), Attempt(2, "Api", 2, 99, 1), Attempt(3, "Unit", 1, 50, 0) }.Select(r => RunTestRules.Numbers(r, null))]);
        var tests = new RunTests(runs, [], false);

        // The first attempt's ten failures are not counted: the rerun's one is.
        await Assert.That(runs.Select(r => r.IsEarlierAttempt)).IsEquivalentTo([true, false, false], CollectionOrdering.Matching);
        await Assert.That(tests.Passed).IsEqualTo(149L);
        await Assert.That(tests.FailedCount).IsEqualTo(1L);
        await Assert.That(tests.EarlierAttempts).IsEqualTo(1);
        await Assert.That(runs[0].Line).EndsWith("earlier attempt, not counted");
        await Assert.That(tests.MayHaveReruns).IsFalse();
    }

    [Test]
    public async Task Test_runs_that_cannot_be_told_from_a_rerun_show_how_many_there_are_instead_of_a_sum()
    {
        // No pipeline reference, and the same name twice: a rerun or two tasks, the answer cannot tell.
        var runs = new RunTests([RunTestRules.Numbers(Run(1, "Unit tests", 90, 10, 0), null), RunTestRules.Numbers(Run(2, "Unit tests", 99, 1, 0), null)],
            [new FailedTest("A", null, null, null, null, null), new FailedTest("B", null, null, null, null, null), new FailedTest("C", null, null, null, null, null), new FailedTest("D", null, null, null, null, null)],
            false);

        await Assert.That(runs.MayHaveReruns).IsTrue();
        await Assert.That(runs.Passed).IsNull();
        await Assert.That(runs.TotalsLine).IsEqualTo("2 test runs, some may be reruns");
        await Assert.That(RunTestRules.CheckSummary(runs, null)).IsEqualTo("2 test runs, some may be reruns");
        await Assert.That(RunTestRules.CheckFailedNames(runs)).IsEqualTo("A, B, C and more");

        // Two names: two tasks, summed.
        var two = new RunTests([RunTestRules.Numbers(Run(1, "Unit tests", 90, 0, 0), null), RunTestRules.Numbers(Run(2, "API tests", 9, 0, 0), null)], [], false);
        await Assert.That(two.MayHaveReruns).IsFalse();
        await Assert.That(two.Passed).IsEqualTo(99L);
    }

    [Test]
    public async Task A_checks_line_covers_every_test_run_and_its_names_come_from_the_first_with_failures()
    {
        using var fixtures = new DefaultFixtures();

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9117, RunTestRules.MaxCheckNames, CancellationToken.None, maxRunsRead: 1);

        // Runs - List gives every test run's totals in one request: the line counts all four (the earlier attempt not).
        await Assert.That(RunTestRules.CheckSummary(tests, null)).IsEqualTo("1,087 passed · 6 failed");
        await Assert.That(RunTestRules.CheckFailedNames(tests)).IsEqualTo("Finds_couch_for_sofa, Ranks_exact_match_above_synonym, Second_page_continues_after_the_first and 3 more");
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/results?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Several_coverage_flavours_show_each_in_the_pane_and_the_lowest_in_a_checks_line()
    {
        var summary = new CodeCoverageSummary(
            [
                new CodeCoverageData("Release", "x64", [new CodeCoverageStatistics("Lines", 4, 900, 1000)]),
                new CodeCoverageData("Debug", "x64", [new CodeCoverageStatistics("Lines", 4, 700, 1000)]),
            ],
            "finalized");
        var modules = new[]
        {
            new BuildCoverage([new ModuleCoverage("Core.dll", new CoverageStatistics(null, null, 9, 1, 0)), new ModuleCoverage("Core.dll", new CoverageStatistics(null, null, 9, 1, 0))], null)
            {
                Configuration = new CoverageConfiguration("Release", "x64"),
            },
            new BuildCoverage([new ModuleCoverage("Core.dll", new CoverageStatistics(null, null, 5, 5, 0))], null) { Configuration = new CoverageConfiguration("Debug", "x64") },
        };

        var coverage = RunTestRules.Coverage(summary, modules);

        await Assert.That(coverage.Totals.Select(t => t.Label)).IsEquivalentTo(["Lines (Release, x64)", "Lines (Debug, x64)"], CollectionOrdering.Matching);
        await Assert.That(coverage.Headline!.Flavour).IsEqualTo("Debug, x64");
        await Assert.That(RunTestRules.CheckSummary(null, coverage)).IsEqualTo("70.0 % lines (lowest of 2)");

        // A module per configuration, labelled; every entry is kept (the one listed twice for one configuration too).
        await Assert.That(coverage.Modules.Select(m => m.Label)).IsEquivalentTo(["Core.dll (Release, x64)", "Core.dll (Release, x64)", "Core.dll (Debug, x64)"], CollectionOrdering.Matching);

        // In the Coverage tab each flavour is a top row over its own modules, the one with more not covered first; the
        // module listed twice is one row with both entries summed.
        var tree = CoverageTreeRules.Build(coverage.Modules);
        await Assert.That(tree.Roots.Select(r => (r.Name, r.IsFolder))).IsEquivalentTo([("Debug, x64", true), ("Release, x64", true)], CollectionOrdering.Matching);
        await Assert.That(tree.Roots.Select(r => r.Children.Single().Name)).IsEquivalentTo(["Core.dll", "Core.dll"], CollectionOrdering.Matching);
        await Assert.That(tree.Roots[1].Children.Single().CountText).IsEqualTo("18 / 20");
        await Assert.That(tree.Entries).IsEqualTo(2);

        // One flavour: no label, no "lowest of".
        var one = RunTestRules.Coverage(new CodeCoverageSummary([summary.CoverageData![0]], null), [modules[0]]);
        await Assert.That(RunTestRules.CheckSummary(null, one)).IsEqualTo("90.0 % lines");
        await Assert.That(one.Modules.Select(m => m.Label).Distinct().Single()).IsEqualTo("Core.dll");
    }

    [Test]
    public async Task The_coverage_summary_and_modules_are_read_and_kept_each_on_its_own()
    {
        using var fixtures = new DefaultFixtures();
        static bool Summary(string uri) => uri.Contains("/codecoverage?", StringComparison.Ordinal) && !uri.Contains("flags=", StringComparison.Ordinal);
        static bool Modules(string uri) => uri.Contains("flags=1", StringComparison.Ordinal);

        fixtures.Capture.Status = (_, uri) => Summary(uri) ? HttpStatusCode.InternalServerError : null;
        var noSummary = await RunTestRules.ReadCoverageAsync(fixtures.Connection, 9117, modules: true, CancellationToken.None);
        await Assert.That(noSummary.SummaryFailed).IsTrue();
        await Assert.That(noSummary.Modules.Count).IsEqualTo(8);

        fixtures.Capture.Status = (_, uri) => Modules(uri) ? HttpStatusCode.InternalServerError : null;
        var noModules = await RunTestRules.ReadCoverageAsync(fixtures.Connection, 9117, modules: true, CancellationToken.None);
        await Assert.That(noModules.ModulesFailed).IsTrue();
        await Assert.That(noModules.Totals.Count).IsEqualTo(2);

        fixtures.Capture.Status = (_, uri) => Summary(uri) || Modules(uri) ? HttpStatusCode.InternalServerError : null;
        await Assert.That(async () => await RunTestRules.ReadCoverageAsync(fixtures.Connection, 9117, modules: true, CancellationToken.None))
            .Throws<AzureDevOps.AdoApiException>();
    }

    [Test]
    public async Task Two_cases_of_one_parameterised_test_are_two_rows_each_folded_on_its_own()
    {
        var run = RunTestRules.Numbers(Run(7, "Unit tests", 1, 2, 0), null);
        var a = new FailedTestRow(RunTestRules.Failed(new TestCaseResult(1, "Adds(1)", "Sample.CartTests.Adds(1)", "Sample.dll", "Failed", 1, null, "stack", null), run) with { Name = "Adds" });
        var b = new FailedTestRow(RunTestRules.Failed(new TestCaseResult(2, "Adds(1)", "Sample.CartTests.Adds(1)", "Sample.dll", "Failed", 1, null, "stack", null), run) with { Name = "Adds" });

        await Assert.That(a.Name).IsEqualTo(b.Name);
        await Assert.That(a.Container).IsEqualTo(b.Container);
        await Assert.That(a.Key).IsNotEqualTo(b.Key);
    }

    [Test]
    public async Task A_check_shows_its_totals_coverage_and_first_failed_names_in_short()
    {
        var run = RunTestRules.Numbers(Run(1, "Unit tests", 1204, 5, 0), null);
        var failed = _threeNames.Select(n => new FailedTest(n, null, null, null, null, null)).ToList();
        var tests = new RunTests([run], failed, false);
        var coverage = new RunCoverage([new CoverageNumber("Lines", 9243, 11217)], []);

        await Assert.That(RunTestRules.CheckSummary(tests, coverage)).IsEqualTo("1,204 passed · 5 failed · 82.4 % lines");
        await Assert.That(RunTestRules.CheckFailedNames(tests)).IsEqualTo("A, B, C and 2 more");
        await Assert.That(RunTestRules.CheckSummary(new RunTests([], [], false), new RunCoverage([], []))).IsNull();
        await Assert.That(RunTestRules.CheckFailedNames(new RunTests([run], [], false))).IsNull();
    }

    [Test]
    public async Task A_test_runs_page_is_kept_only_on_the_organisations_own_host()
    {
        using var fixtures = new DefaultFixtures();

        await Assert.That(RunTestRules.OwnedWebUrl("https://dev.azure.com/fabrikam-sample/Sample%20Project/_TestManagement/Runs?runId=1", fixtures.Connection)).IsNotNull();
        await Assert.That(RunTestRules.OwnedWebUrl("https://vstmr.dev.azure.com/fabrikam-sample/Sample%20Project/_TestManagement/Runs?runId=1", fixtures.Connection)).IsNull();
        await Assert.That(RunTestRules.OwnedWebUrl("https://dev.azure.com/other-org/_TestManagement/Runs?runId=1", fixtures.Connection)).IsNull();
        await Assert.That(RunTestRules.OwnedWebUrl("not an address", fixtures.Connection)).IsNull();
        await Assert.That(RunTestRules.OwnedWebUrl(null, fixtures.Connection)).IsNull();
    }

    [Test]
    public async Task Failed_results_are_read_up_to_the_cap_and_the_rest_counted()
    {
        using var fixtures = new DefaultFixtures();

        var tests = await RunTestRules.ReadTestsAsync(fixtures.Connection, 9117, 2, CancellationToken.None);

        // One test run's page (the first with failures), cut at two; the totals still count all six.
        await Assert.That(tests.Failed.Select(f => f.Name)).IsEquivalentTo(["Finds_couch_for_sofa", "Ranks_exact_match_above_synonym"], CollectionOrdering.Matching);
        await Assert.That(tests.FailedTotal).IsEqualTo(6L);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/results?", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Single(r => r.Contains("/results?", StringComparison.Ordinal))).Contains("$top=2");
    }

    // --- The run pane -----------------------------------------------------------------------------------------------------

    private static async Task<PipelineRunItemTab> OpenAsync(DefaultFixtures fixtures, TestServices test, int id, PaneFocus? panes = null)
    {
        var tab = new PipelineRunItemTab(id, fixtures.Connection, test.Services, panes: panes);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;
        return tab;
    }

    // The Pipelines page with a run of the project selected (one not in my runs, so not read by id beside).
    private static async Task<PipelinesViewModel> PageAsync(TestServices test, int runId)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction($"select-run:{runId}")).IsTrue();
        await page.WhenLoadedAsync();
        return page;
    }

    [Test]
    public async Task A_failed_run_shows_its_totals_test_runs_failed_tests_and_coverage()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var tests = tab.Detail.Tests;

        await Assert.That(tests.Tests!.Total).IsEqualTo(1102);
        await Assert.That(tests.TotalsLine).IsEqualTo("1,087 passed · 6 failed · 9 skipped · 1,102 tests");
        await Assert.That(tests.TestRuns.Select(r => r.Name)).IsEquivalentTo(["Search API tests", "Unit tests", "Search API tests", "Indexer tests", "Contract tests"], CollectionOrdering.Matching);

        // Each counted test run led by its assembly: the failed ones by their failed results, the others by one result each;
        // the earlier attempt is not read and keeps its name.
        await Assert.That(tests.TestRuns.Select(r => r.Title)).IsEquivalentTo(
            ["Search API tests", "Sample.Search.Unit.Tests", "Sample.Search.Api.Tests", "Sample.Indexer.Tests", "Sample.Search.Contract.Tests"], CollectionOrdering.Matching);
        await Assert.That(tests.TestRuns[1].Subtitle).IsEqualTo("Unit tests");
        await Assert.That(tests.TestRuns[0].HasSubtitle).IsFalse();
        await Assert.That(tests.TestRuns[0].IsEarlierAttempt).IsTrue();
        await Assert.That(tests.EarlierAttemptsText).IsEqualTo("1 test run of an earlier attempt is not counted.");
        await Assert.That(tests.FailedTests.Select(f => f.Name)).IsEquivalentTo(
            ["Finds_couch_for_sofa", "Ranks_exact_match_above_synonym", "Second_page_continues_after_the_first", "Highlights_every_matched_word",
             "Rejects_a_map_with_a_cycle", "Flushes_after_five_hundred_documents"],
            CollectionOrdering.Matching);
        await Assert.That(tests.FailedCutText).IsNull();
        await Assert.That(tests.PartialText).IsNull();
        await Assert.That(tests.NoTestsText).IsNull();
        await Assert.That(tests.CoverageTotals.Select(c => (c.Label, c.PercentText))).IsEquivalentTo([("Blocks", "75.8 %"), ("Lines", "77.3 %")], CollectionOrdering.Matching);
        // DLLs: the same rows, flat, most lines not covered first.
        await Assert.That(tests.CoverageTree.Tree.IsPaths).IsFalse();
        await Assert.That(tests.CoverageTree.Rows.Count).IsEqualTo(8);
        await Assert.That(tests.CoverageTree.Rows.Select(r => r.Node.NotCovered)).IsOrderedByDescending(n => n);
        await Assert.That(tests.CoverageTree.Header).IsEqualTo("Modules by lines not covered, most first · 8 modules");
        await Assert.That(tests.NoCoverageText).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_run_that_published_nothing_says_so_in_one_quiet_line_each()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9116);
        var tests = page.Panel.Detail.Tests;

        await Assert.That(tests.NoTestsText).IsEqualTo("No test results were published for this run.");
        await Assert.That(tests.NoCoverageText).IsEqualTo("No code coverage was published for this run.");
        await Assert.That(tests.HasFailedTests).IsFalse();
        await Assert.That(tests.HasCoverageTotals).IsFalse();
        await Assert.That(tests.TestsTab).IsEqualTo(TabLabel.None);
    }

    [Test]
    public async Task A_green_run_shows_its_totals_and_no_failed_tests()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9145);
        var tests = page.Panel.Detail.Tests;

        await Assert.That(tests.TotalsLine).IsEqualTo("1,204 passed · 1,204 tests · 2m 31s");
        await Assert.That(tests.HasTestRuns).IsFalse();
        await Assert.That(tests.HasFailedTests).IsFalse();
        await Assert.That(tests.CoverageTotals.Single().PercentText).IsEqualTo("88.0 %");
    }

    [Test]
    public async Task A_running_run_says_its_results_may_be_partial()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9120);

        await Assert.That(tab.Detail.Tests.PartialText).IsNotNull();
        await Assert.That(tab.Detail.Tests.TotalsLine).StartsWith("640 passed");
    }

    [Test]
    public async Task A_refusal_names_the_scope_and_the_rest_of_the_run_still_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => DefaultFixtures.IsTestsRead(uri) ? HttpStatusCode.Forbidden : null;
        using var tab = await OpenAsync(fixtures, test, 9117);

        await Assert.That(tab.Detail.Tests.TestsLoad.Error).Contains("Test Management (Read)");
        await Assert.That(tab.Detail.Tests.CoverageLoad.Error).Contains("Test Management (Read)");
        await Assert.That(tab.Detail.Tests.NoTestsText).IsNull();
        await Assert.That(tab.Detail.Selected!.Stages.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task F5_reads_both_sections_once_and_keeps_them_shown_meanwhile()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var before = fixtures.Requests.Count;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => DefaultFixtures.IsTestsRead(uri) ? release.Task : Task.CompletedTask;

        // F5 (the pane's part of it, twice with one mark: a held key) while the answers are held: what was shown stays.
        var since = SelectionLoad.Mark();
        await Assert.That(tab.Detail.RefreshInPane(since)).IsTrue();
        await Assert.That(tab.Detail.RefreshInPane(since)).IsTrue();
        await Assert.That(tab.Detail.Tests.FailedTests.Count).IsEqualTo(6);
        await Assert.That(tab.Detail.Tests.HasCoverageTotals).IsTrue();
        release.SetResult();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;

        // The test runs, the two pages of failed results, one result of each other counted test run (their assemblies), the
        // coverage summary and modules: once each.
        var f5 = fixtures.Requests.Skip(before).ToList();
        await Assert.That(f5.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(13);
        await Assert.That(f5.Distinct().Count()).IsEqualTo(13);
        await Assert.That(tab.Detail.Tests.FailedTests.Count).IsEqualTo(6);
    }

    [Test]
    public async Task Ctrl_C_on_a_failed_test_copies_its_name_only_while_the_side_pane_has_the_keyboard()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var panes = new PaneFocus();
        using var tab = await OpenAsync(fixtures, test, 9117, panes);
        var detail = tab.Detail;
        detail.ShowTab(RunPaneTab.Tests);
        detail.Jobs.MoveTo(v => v is FailedTestRow);

        // The keyboard is in the page (the cursor beside is not the user's): the run's id.
        panes.Focus(Pane.Detail);
        await Assert.That(tab.StartAction("copy-id")).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied.Last()).IsEqualTo("9117");

        panes.Focus(Pane.Side);
        await Assert.That(tab.StartAction("copy-id")).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied.Last()).IsEqualTo("Finds_couch_for_sofa");

        var asked = 0;
        detail.TestsRequested += (_, _) => asked++;
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.ShowTestsAction)).IsTrue();
        await detail.Tests.Loaded;
        await Assert.That(asked).IsEqualTo(1);
    }

    [Test]
    public async Task Enter_on_a_failed_test_folds_its_stack_open_and_shut()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var detail = tab.Detail;
        detail.ShowTab(RunPaneTab.Tests);
        detail.Jobs.MoveTo(v => v is FailedTestRow);

        var row = (FailedTestRow)detail.Jobs.Current!.Value;
        await Assert.That(row.IsStackOpen).IsFalse();
        await Assert.That(detail.Jobs.OpenCurrent()).IsTrue();
        await Assert.That(row.IsStackOpen).IsTrue();
        await Assert.That(detail.Jobs.OpenCurrent()).IsTrue();
        await Assert.That(row.IsStackOpen).IsFalse();
    }
}
