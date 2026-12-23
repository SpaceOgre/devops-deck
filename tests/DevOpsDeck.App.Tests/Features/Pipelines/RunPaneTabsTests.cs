using System.Net;
using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The run pane's tabs (Stages, Tests, Coverage): their labels, the tab kept per run, the keys and <c>tab:</c> actions, what
/// the link cursor walks on each, the job log over them, and that switching reads nothing.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RunPaneTabsTests
{
    private static TestRunNumbers Numbers(string name, int? total, int? passed, int? failed, string? place = null, bool inProgress = false) =>
        new(name, total, passed, failed, 0, null, inProgress) { Place = place };

    // --- Labels -----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task The_tests_label_says_how_many_failed_in_the_failed_tone_else_how_many_tests()
    {
        var failed = new RunTests([Numbers("Unit tests", 900, 894, 6)], [], false);
        var green = new RunTests([Numbers("Unit tests", 1102, 1102, 0)], [], false);

        await Assert.That(RunPaneTabs.TestsLabel(failed, runIsActive: false)).IsEqualTo(new TabLabel("6 failed", true, "6 tests failed"));
        await Assert.That(RunPaneTabs.TestsLabel(green, runIsActive: false)).IsEqualTo(new TabLabel("1,102", false, "1,102 tests, none failed"));
    }

    [Test]
    public async Task The_tests_label_is_plain_while_unread_running_or_with_nothing_published()
    {
        var failed = new RunTests([Numbers("Unit tests", 900, 894, 6)], [], false);

        await Assert.That(RunPaneTabs.TestsLabel(null, runIsActive: false)).IsEqualTo(TabLabel.None);
        await Assert.That(RunPaneTabs.TestsLabel(failed, runIsActive: true)).IsEqualTo(TabLabel.None);
        await Assert.That(RunPaneTabs.TestsLabel(new RunTests([], [], false), runIsActive: false)).IsEqualTo(TabLabel.None);
    }

    [Test]
    public async Task Test_runs_that_may_be_reruns_say_failed_without_a_number()
    {
        // Two test runs of one name and no place: a sum could count a test twice, so no count is given.
        var tests = new RunTests([Numbers("Unit tests", 10, 9, 1), Numbers("Unit tests", 10, 10, 0)], [], false);

        await Assert.That(tests.MayHaveReruns).IsTrue();
        await Assert.That(RunPaneTabs.TestsLabel(tests, runIsActive: false)).IsEqualTo(new TabLabel("failed", true, "Some tests failed"));
    }

    [Test]
    public async Task The_coverage_label_is_the_lowest_flavours_lines_and_plain_without_totals()
    {
        var two = new RunCoverage(
            [new CoverageNumber("Lines", 773, 1000) { Kind = "Lines", Flavour = "Debug" }, new CoverageNumber("Lines", 701, 1000) { Kind = "Lines", Flavour = "Release" },
             new CoverageNumber("Blocks", 500, 1000) { Kind = "Blocks", Flavour = "Debug" }],
            []);
        var one = new RunCoverage([new CoverageNumber("Blocks", 758, 1000) { Kind = "Blocks" }, new CoverageNumber("Lines", 773, 1000) { Kind = "Lines" }], []);

        await Assert.That(RunPaneTabs.CoverageLabel(two, runIsActive: false)).IsEqualTo(new TabLabel("70.1 %", false, "70.1 % lines (lowest of 2)"));
        await Assert.That(RunPaneTabs.CoverageLabel(one, runIsActive: false)).IsEqualTo(new TabLabel("77.3 %", false, "77.3 % lines"));
        await Assert.That(RunPaneTabs.CoverageLabel(one, runIsActive: true)).IsEqualTo(TabLabel.None);
        await Assert.That(RunPaneTabs.CoverageLabel(null, runIsActive: false)).IsEqualTo(TabLabel.None);
        await Assert.That(RunPaneTabs.CoverageLabel(new RunCoverage([], []), runIsActive: false)).IsEqualTo(TabLabel.None);
    }

    [Test]
    public async Task The_fixture_runs_labels_follow_what_each_published()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9145);
        var detail = page.Panel.Detail;
        await Assert.That((detail.Tests.TestsTab.Count, detail.Tests.TestsTab.IsFailed, detail.Tests.CoverageTab.Count)).IsEqualTo(("1,204", false, "88.0 %"));

        // Nothing published: plain.
        await SelectAsync(page, 9116);
        await Assert.That((detail.Tests.TestsTab, detail.Tests.CoverageTab)).IsEqualTo((TabLabel.None, TabLabel.None));

        using var failed = await OpenAsync(fixtures, test, 9117);
        await Assert.That((failed.Detail.Tests.TestsTab.Count, failed.Detail.Tests.TestsTab.IsFailed, failed.Detail.Tests.CoverageTab.Count))
            .IsEqualTo(("6 failed", true, "77.3 %"));

        // Running: plain, though some results are in.
        using var running = await OpenAsync(fixtures, test, 9120);
        await Assert.That(running.Detail.Tests.TotalsLine).IsNotNull();
        await Assert.That((running.Detail.Tests.TestsTab, running.Detail.Tests.CoverageTab)).IsEqualTo((TabLabel.None, TabLabel.None));
    }

    [Test]
    public async Task A_refused_read_leaves_both_labels_plain()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => DefaultFixtures.IsTestsRead(uri) ? HttpStatusCode.Forbidden : null;
        using var tab = await OpenAsync(fixtures, test, 9117);

        await Assert.That(tab.Detail.Tests.TestsLoad.Error).IsNotNull();
        await Assert.That((tab.Detail.Tests.TestsTab, tab.Detail.Tests.CoverageTab)).IsEqualTo((TabLabel.None, TabLabel.None));
    }

    // --- The tab per run --------------------------------------------------------------------------------------------------

    [Test]
    public async Task A_run_not_opened_yet_starts_on_stages_and_coming_back_restores_its_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9145);
        var detail = page.Panel.Detail;
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Stages);

        detail.ShowTab(RunPaneTab.Coverage);
        await SelectAsync(page, 9116);
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Stages);
        detail.ShowTab(RunPaneTab.Tests);

        await SelectAsync(page, 9145);
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Coverage);
        await SelectAsync(page, 9116);
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Tests);
    }

    [Test]
    public async Task A_refresh_never_changes_the_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9145);
        var detail = page.Panel.Detail;

        // As --action select-run:9145,tab:tests does it, through the page.
        await Assert.That(page.StartAction("tab:tests")).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Tests);

        page.Refresh();
        await page.WhenLoadedAsync();
        await Assert.That(detail.RefreshInPane(DevOpsDeck.App.Shared.Lists.SelectionLoad.Mark())).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(detail.Selected!.Id).IsEqualTo(9145);
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Tests);
    }

    [Test]
    public async Task The_memory_keeps_the_most_recent_runs_and_each_tabs_place()
    {
        var memory = new RunPaneMemory();
        memory.SetTab(1, RunPaneTab.Tests);
        memory.SetOffset(1, RunPaneTab.Tests, 420);
        for (var id = 2; id <= RunPaneMemory.Capacity + 1; id++)
        {
            memory.SetTab(id, RunPaneTab.Coverage);
        }

        await Assert.That(memory.Count).IsEqualTo(RunPaneMemory.Capacity);
        await Assert.That(memory.TabOf(1)).IsEqualTo(RunPaneTab.Stages);
        await Assert.That(memory.OffsetOf(1, RunPaneTab.Tests)).IsEqualTo(0);
        await Assert.That(memory.TabOf(RunPaneMemory.Capacity + 1)).IsEqualTo(RunPaneTab.Coverage);

        memory.SetOffset(7, RunPaneTab.Coverage, 120);
        await Assert.That(memory.OffsetOf(7, RunPaneTab.Coverage)).IsEqualTo(120);
        await Assert.That(memory.OffsetOf(7, RunPaneTab.Stages)).IsEqualTo(0);
    }

    // --- Keys and actions -------------------------------------------------------------------------------------------------

    [Test]
    public async Task Keys_1_to_3_and_tab_actions_show_the_tabs()
    {
        await Assert.That(PipelineKeyboard.ActionFor(Key.D1, KeyModifiers.None)).IsEqualTo("tab:stages");
        await Assert.That(PipelineKeyboard.ActionFor(Key.D2, KeyModifiers.None)).IsEqualTo("tab:tests");
        await Assert.That(PipelineKeyboard.ActionFor(Key.NumPad3, KeyModifiers.None)).IsEqualTo("tab:coverage");
        await Assert.That(PipelineKeyboard.ActionFor(Key.D4, KeyModifiers.None)).IsNull();

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        await Assert.That(tab.StartAction("tab:coverage")).IsTrue();
        await Assert.That(tab.Detail.Tab).IsEqualTo(RunPaneTab.Coverage);
        await Assert.That(tab.StartAction("tab:2")).IsTrue();
        await Assert.That(tab.Detail.Tab).IsEqualTo(RunPaneTab.Tests);
        await Assert.That(tab.StartAction("TAB:Stages")).IsTrue();
        await Assert.That(tab.Detail.Tab).IsEqualTo(RunPaneTab.Stages);
        await Assert.That(tab.StartAction("tab:files")).IsFalse();
    }

    [Test]
    public async Task The_footer_names_the_tab_keys_unless_a_jobs_log_takes_the_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);

        await Assert.That(tab.Detail.FooterKeys.Select(k => k.Keys)).Contains(PipelineRunDetailViewModel.TabsKeys);
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.OpenJobAction)).IsTrue();
        await Assert.That(tab.Detail.FooterKeys.Select(k => k.Keys)).DoesNotContain(PipelineRunDetailViewModel.TabsKeys);
    }

    [Test]
    public async Task A_jobs_log_covers_the_tabs_and_esc_comes_back_to_the_tab_it_left()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var detail = tab.Detail;
        detail.ShowTab(RunPaneTab.Tests);

        // The palette's "open the job log" from the Tests tab: the log takes the pane, and back is the Tests tab.
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.OpenJobAction)).IsTrue();
        await Assert.That(detail.IsLogOpen).IsTrue();
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.CloseLogAction)).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Tests);

        // A tab key while the log is open closes it and shows that tab.
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.OpenJobAction)).IsTrue();
        await Assert.That(tab.StartAction("tab:coverage")).IsTrue();
        await Assert.That(detail.IsLogOpen).IsFalse();
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Coverage);
    }

    [Test]
    public async Task Show_tests_opens_the_tests_tab_and_remembers_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var asked = 0;
        tab.Detail.TestsRequested += (_, _) => asked++;
        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.OpenFailedJobAction)).IsTrue();

        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.ShowTestsAction)).IsTrue();
        await tab.Detail.Tests.Loaded;

        await Assert.That(tab.Detail.IsLogOpen).IsFalse();
        await Assert.That(tab.Detail.Tab).IsEqualTo(RunPaneTab.Tests);
        await Assert.That(tab.Detail.PaneMemory.TabOf(9117)).IsEqualTo(RunPaneTab.Tests);
        await Assert.That(asked).IsEqualTo(1);
    }

    // 11 (#101's review): the rule is a failed check with failed tests. show-tests on a run whose tests did not fail shows
    // the Tests tab but does not keep it for the run.
    [Test]
    public async Task Show_tests_keeps_the_tests_tab_only_for_a_run_whose_tests_failed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9111);

        await Assert.That(tab.StartAction(PipelineRunDetailViewModel.ShowTestsAction)).IsTrue();
        await tab.Detail.Tests.Loaded;

        await Assert.That(tab.Detail.Tab).IsEqualTo(RunPaneTab.Tests);
        await Assert.That(tab.Detail.Tests.HasFailedTests).IsFalse();
        await Assert.That(tab.Detail.PaneMemory.TabOf(9111)).IsEqualTo(RunPaneTab.Stages);
    }

    // --- The link cursor per tab ------------------------------------------------------------------------------------------

    [Test]
    public async Task J_and_k_walk_the_shown_tabs_links_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var detail = tab.Detail;
        object[] Values() => [.. detail.Jobs.Items.Select(i => i.Value)];

        // Stages: the jobs and collapsed lines, no failed test.
        await Assert.That(Values().OfType<JobRow>().Count()).IsGreaterThan(0);
        await Assert.That(Values().OfType<FailedTestRow>()).IsEmpty();

        // Tests: the failed tests, in order, and no job.
        detail.ShowTab(RunPaneTab.Tests);
        await Assert.That(Values().OfType<JobRow>()).IsEmpty();
        await Assert.That(Values().OfType<FailedTestRow>().Select(f => f.Name)).IsEquivalentTo(detail.Tests.FailedTests.Select(f => f.Name));
        await Assert.That(detail.Jobs.Move(1)).IsTrue();
        await Assert.That(detail.Jobs.Current?.Value).IsTypeOf<FailedTestRow>();

        // Coverage: the rows shown (9117's eight modules, flat), after the header's pull request link when the run has one.
        detail.ShowTab(RunPaneTab.Coverage);
        await Assert.That(Values().OfType<FailedTestRow>()).IsEmpty();
        await Assert.That(Values().OfType<CoverageRow>().Select(r => r.Name)).IsEquivalentTo(detail.Tests.CoverageTree.Rows.Select(r => r.Name), CollectionOrdering.Matching);
        await Assert.That(Values().OfType<CoverageRow>().Count()).IsEqualTo(8);
        await Assert.That(Values().Length - Values().OfType<CoverageRow>().Count()).IsLessThanOrEqualTo(1);
    }

    [Test]
    public async Task A_pull_request_runs_link_stays_on_the_cursor_on_every_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9151);
        var detail = tab.Detail;
        await Assert.That(detail.Selected!.PullRequestLink).IsNotNull();

        foreach (var shown in RunPaneTabs.All)
        {
            detail.ShowTab(shown);
            await Assert.That(detail.Jobs.Items[0].Value).IsSameReferenceAs(detail.Selected!.PullRequestLink);
        }
    }

    // --- What each tab holds ----------------------------------------------------------------------------------------------

    [Test]
    public async Task The_test_runs_are_titled_only_when_failed_tests_come_before_them()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var failed = await OpenAsync(fixtures, test, 9117);
        await Assert.That((failed.Detail.Tests.HasFailedTests, failed.Detail.Tests.HasTestRuns, failed.Detail.Tests.ShowsTestRunsHeading)).IsEqualTo((true, true, true));

        // A green run with one test run: no list of test runs, no title.
        using var page = await PageAsync(test, 9145);
        await Assert.That((page.Panel.Detail.Tests.HasTestRuns, page.Panel.Detail.Tests.ShowsTestRunsHeading)).IsEqualTo((false, false));
    }

    [Test]
    public async Task Coverage_with_totals_and_no_modules_shows_the_totals_only()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9151);
        var tests = tab.Detail.Tests;

        await Assert.That(tests.HasCoverageTotals).IsTrue();
        await Assert.That(tests.HasCoverageModules).IsFalse();
        await Assert.That(tests.CoveragePartText).IsNull();
        await Assert.That(tests.NoCoverageText).IsNull();
    }

    // --- Reads ------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Switching_tabs_reads_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = await OpenAsync(fixtures, test, 9117);
        var before = fixtures.Requests.Count;

        foreach (var shown in new[] { RunPaneTab.Tests, RunPaneTab.Coverage, RunPaneTab.Stages, RunPaneTab.Tests })
        {
            tab.Detail.ShowTab(shown);
        }

        await tab.WhenIdleAsync();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    private static async Task<PipelineRunItemTab> OpenAsync(DefaultFixtures fixtures, TestServices test, int id)
    {
        var tab = new PipelineRunItemTab(id, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;
        return tab;
    }

    private static async Task<PipelinesViewModel> PageAsync(TestServices test, int runId)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await SelectAsync(page, runId);
        return page;
    }

    private static async Task SelectAsync(PipelinesViewModel page, int runId)
    {
        await Assert.That(page.StartAction($"select-run:{runId}")).IsTrue();
        await page.WhenLoadedAsync();
    }
}
