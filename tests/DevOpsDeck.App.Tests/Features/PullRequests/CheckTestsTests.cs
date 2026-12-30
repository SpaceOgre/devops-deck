using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// A pull request's finished build checks show their tests and coverage in short on the Overview (<see cref="CheckTests"/>),
/// read on demand for the selected pull request; a check whose tests failed opens its run at the Tests section.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CheckTestsTests
{
    private static async Task<PullRequestPanel> PanelAsync(DefaultFixtures fixtures, TestServices test, IItemOpener? opener = null)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false, opener) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        return panel;
    }

    private static async Task SelectAsync(PullRequestPanel panel, int id)
    {
        var detail = panel.Detail;
        detail.Selected = detail.Selection.Rows().Single(r => r.Id == id);
        await WaitAsync(panel);
    }

    private static async Task WaitAsync(PullRequestPanel panel)
    {
        var detail = panel.Detail;
        await Wait.RoundsAsync(
            async () =>
            {
                await detail.AllLoaded;
                await detail.Checks.Tests.Loaded;
            },
            () => !detail.Checks.Tests.IsLoading && !detail.Checks.Failures.IsLoading);
    }

    [Test]
    public async Task A_failed_check_shows_its_totals_coverage_and_first_failed_tests()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await PanelAsync(fixtures, test);

        await SelectAsync(panel, 4809);

        var check = panel.Detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI");
        await Assert.That(check.TestsSummary).IsEqualTo("1,204 passed · 5 failed · 82.4 % lines");
        await Assert.That(check.FailedTestNames).IsEqualTo("Renamed_states_keep_their_numbers, Dispatched_is_after_packed, Exports_state_names and 2 more");
        await Assert.That(check.HasFailureText).IsTrue();
        await Assert.That(panel.Detail.Checks.Tests.Error).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_running_check_is_not_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await PanelAsync(fixtures, test);
        var before = fixtures.Requests.Count;

        await SelectAsync(panel, 4821);

        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);
        await Assert.That(panel.Detail.Checks.Entries.All(c => c.TestsSummary is null)).IsTrue();
    }

    private static CheckEntry Check(PullRequestPanel panel) => panel.Detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI");

    private static bool IsCoverageSummary(string uri) => uri.Contains("/_apis/test/codecoverage?", StringComparison.Ordinal) && !uri.Contains("flags=", StringComparison.Ordinal);

    private static bool IsTestRuns(string uri) => uri.Contains("/_apis/test/runs?", StringComparison.Ordinal);

    [Test]
    public async Task A_refusal_names_the_scope_on_the_check_is_not_asked_again_on_a_refresh_and_F5_asks_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => DefaultFixtures.IsTestsRead(uri) ? HttpStatusCode.Forbidden : null;
        using var panel = await PanelAsync(fixtures, test);

        await SelectAsync(panel, 4809);
        await Assert.That(Check(panel).TestsSummary).Contains("Test Management (Read)");
        var asked = fixtures.Requests.Count(DefaultFixtures.IsTestsRead);

        // A poll, another pull request and back: the refusal is kept with the row, so nothing is asked again.
        await panel.RefreshAndWaitAsync();
        await SelectAsync(panel, 4821);
        await SelectAsync(panel, 4809);
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(asked);

        // The token's scope is fixed; F5 asks again, once (a held key), and the check shows its numbers.
        fixtures.Capture.Status = null;
        var since = SelectionLoad.Mark();
        panel.Detail.RefreshInPane(since);
        panel.Detail.RefreshInPane(since);
        await WaitAsync(panel);
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead) - asked).IsEqualTo(3);
        await Assert.That(Check(panel).TestsSummary).IsEqualTo("1,204 passed · 5 failed · 82.4 % lines");
    }

    [Test]
    public async Task A_coverage_summary_that_fails_keeps_the_tests_and_is_asked_again_at_the_next_selection()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => IsCoverageSummary(uri) ? HttpStatusCode.InternalServerError : null;
        using var panel = await PanelAsync(fixtures, test);

        await SelectAsync(panel, 4809);

        // The tests stay shown; the coverage's failure is said under the checks.
        await Assert.That(Check(panel).TestsSummary).IsEqualTo("1,204 passed · 5 failed");
        await Assert.That(Check(panel).FailedTestNames).IsNotNull();
        await Assert.That(panel.Detail.Checks.Tests.Error).Contains("coverage");

        // Not kept as final: the next selection asks again, and the answer fills in.
        fixtures.Capture.Status = null;
        var before = fixtures.Requests.Count;
        await SelectAsync(panel, 4821);
        await SelectAsync(panel, 4809);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(3);
        await Assert.That(Check(panel).TestsSummary).IsEqualTo("1,204 passed · 5 failed · 82.4 % lines");
    }

    [Test]
    public async Task An_empty_answer_just_after_the_build_finished_is_asked_again_and_kept_once_the_window_has_passed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.MapBody = (uri, body) => IsTestRuns(uri) ? """{"count":0,"value":[]}""" : body;
        using var panel = await PanelAsync(fixtures, test);

        await SelectAsync(panel, 4809);
        await Assert.That(Check(panel).TestsSummary).IsEqualTo("82.4 % lines");

        // Within the window (the fixtures give no completion time, so it counts from the first read): asked again.
        test.Time.Advance(TimeSpan.FromMinutes(3));
        var before = fixtures.Requests.Count;
        await SelectAsync(panel, 4821);
        await SelectAsync(panel, 4809);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(2);

        // Past it: "nothing published" is kept, and a selection asks nothing.
        test.Time.Advance(RunTestRules.PublishWindow);
        await SelectAsync(panel, 4821);
        await SelectAsync(panel, 4809);
        before = fixtures.Requests.Count;
        await SelectAsync(panel, 4821);
        await SelectAsync(panel, 4809);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(0);

        // F5 still asks again for an empty answer.
        panel.Detail.RefreshInPane(SelectionLoad.Mark());
        await WaitAsync(panel);
        await Assert.That(fixtures.Requests.Skip(before).Count(DefaultFixtures.IsTestsRead)).IsEqualTo(2);
    }

    [Test]
    public async Task A_404_on_the_test_runs_is_an_error_not_a_build_without_tests()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => IsTestRuns(uri) ? HttpStatusCode.NotFound : null;
        using var panel = await PanelAsync(fixtures, test);

        await SelectAsync(panel, 4809);

        await Assert.That(panel.Detail.Checks.Tests.Error).Contains("test results");
        await Assert.That(Check(panel).TestsSummary).IsEqualTo("82.4 % lines");
        await Assert.That(panel.Detail.Selected!.CheckTests[9151].IsSettled(test.Time.GetUtcNow())).IsFalse();
    }

    [Test]
    public async Task Settled_means_read_without_an_error_and_not_an_empty_answer_inside_the_publish_window()
    {
        var finished = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var run = RunTestRules.Numbers(new AzureDevOps.Dtos.TestRun(1, "Unit tests", "Completed", 10, 10, 0, null, null, null, null, null, null), null);
        var full = new CheckTests(new RunTests([run], [], false), new RunCoverage([new CoverageNumber("Lines", 1, 2)], [])) { FinishedAt = finished };
        var empty = new CheckTests(new RunTests([], [], false), new RunCoverage([], [])) { FinishedAt = finished };

        await Assert.That(full.IsSettled(finished)).IsTrue();
        await Assert.That(full.IsComplete).IsTrue();
        await Assert.That(empty.IsSettled(finished + TimeSpan.FromMinutes(9))).IsFalse();
        await Assert.That(empty.IsSettled(finished + RunTestRules.PublishWindow)).IsTrue();
        await Assert.That(empty.IsComplete).IsFalse();
        await Assert.That((full with { CoverageError = "x" }).IsSettled(finished + TimeSpan.FromDays(1))).IsFalse();
        await Assert.That(CheckTests.Refused(finished, DevOpsDeck.AzureDevOps.Auth.AdoSignIn.AccessToken).IsSettled(finished)).IsTrue();
        await Assert.That(CheckTests.Refused(finished, DevOpsDeck.AzureDevOps.Auth.AdoSignIn.AccessToken).IsComplete).IsFalse();
    }

    [Test]
    public async Task A_failed_check_without_failed_tests_opens_its_failed_job_without_waiting_for_the_test_reads()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RunOpener(fixtures, test);
        using var panel = await PanelAsync(fixtures, test, opener);
        await SelectAsync(panel, 4809);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => DefaultFixtures.IsTestsRead(uri) ? release.Task : Task.CompletedTask;

        // The row does not know of failed tests (a build it has not read): the open goes to the failed job while the
        // tab's test and coverage reads are still held.
        var failed = CheckLinks.Of(new CheckRow("orders-api PR", StatusKind.Failed, "failed · required") { RunId = 9113 }, fixtures.Connection)!;
        await panel.Detail.Checks.OpenAsync(failed).WaitAsync(TimeSpan.FromSeconds(20));
        var run = opener.Tabs.Single();
        await Assert.That(run.Detail.IsLogOpen).IsTrue();
        await Assert.That(run.Detail.Tab).IsEqualTo(RunPaneTab.Stages);
        await Assert.That(run.Detail.Tests.TestsLoad.IsLoading).IsTrue();
        await Assert.That(opener.TestsShown).IsEqualTo(0);
        release.SetResult();
    }

    [Test]
    public async Task A_check_whose_tests_failed_opens_its_run_on_the_tests_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RunOpener(fixtures, test);
        using var panel = await PanelAsync(fixtures, test, opener);
        await SelectAsync(panel, 4809);
        var link = (CheckLink)panel.Detail.Checks.Entries.Single(c => c.Row.Name == "orders-api CI").Link!.Value;

        await panel.Detail.Checks.OpenAsync(link);
        var run = opener.Tabs.Single();
        await run.WhenIdleAsync();
        await run.Detail.Tests.Loaded;

        await Assert.That(opener.TestsShown).IsEqualTo(1);
        await Assert.That(run.Detail.IsLogOpen).IsFalse();
        await Assert.That(run.Detail.Tab).IsEqualTo(RunPaneTab.Tests);
        await Assert.That(run.Detail.Tests.FailedTests.Count).IsEqualTo(5);
        await Assert.That(panel.Detail.Checks.OpenError).IsNull();
    }

    // Opens a run as the window does (a run tab, shown), counting the times it is asked to show its Tests section.
    private sealed class RunOpener(DefaultFixtures fixtures, TestServices test) : IItemOpener
    {
        public List<PipelineRunItemTab> Tabs { get; } = [];

        public int TestsShown { get; private set; }

        public IItemTab? OpenBeside(ItemRef item)
        {
            var tab = new PipelineRunItemTab(int.Parse(item.Id, System.Globalization.CultureInfo.InvariantCulture), fixtures.Connection, test.Services);
            tab.Detail.TestsRequested += (_, _) => TestsShown++;
            tab.OnShown();
            Tabs.Add(tab);
            return tab;
        }

        public bool IsShowing(IItemTab tab) => Tabs.Contains(tab);
    }
}
