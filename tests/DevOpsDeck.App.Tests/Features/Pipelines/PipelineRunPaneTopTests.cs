using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>What a run's and a pipeline's pane show above their contents: the box, the buttons, More and the facts.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelineRunPaneTopTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task The_failed_tests_come_first_then_the_jobs_and_the_button_shows_them()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        var pane = page.Panel.Detail;

        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        await pane.AllLoaded;

        await Assert.That(pane.Top.Attention).IsEqualTo(new RunAttention(
            new PaneAttention(StatusKind.Failed, "6 of 1,102 tests failed", "Finds_couch_for_sofa: Expected 3 results, got 0.\nSearch API tests and 1 more job failed"),
            "Show the tests", PipelineRunDetailViewModel.ShowTestsAction));
        await Assert.That(pane.Top.StagesCount).IsEqualTo("3");
        await Assert.That(pane.Top.Commit).StartsWith("9c8d7e6f");

        // The button does what the tab's key does, and nothing is read for it.
        var before = fixtures.Requests.Count;
        pane.Top.ShowCauseCommand.Execute(null);
        await Assert.That(pane.IsTestsTab).IsTrue();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_rerun_one_stays_on_is_read_once_more_when_it_ends_and_the_box_names_the_new_results()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        var pane = page.Panel.Detail;
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        await pane.AllLoaded;
        var row = pane.Selected!;
        var first = row.Snapshot!;
        var before = fixtures.Requests.Count;

        // The new attempt goes, over several polls: nothing is read, and the old numbers are nobody's.
        foreach (var state in new[] { RunState.Queued, RunState.Running, RunState.Running })
        {
            row.Update(first with { State = state, Result = RunResult.None, FinishedAt = null }, _at);
        }

        await pane.AllLoaded;
        await Assert.That(Reads()).IsEmpty();
        await Assert.That(pane.Tests.TestsTab.Count).IsEmpty();
        await Assert.That(pane.Tests.CoverageTab.Count).IsEmpty();
        await Assert.That(pane.Tests.PartialText).IsEqualTo("These results are from before the rerun.");
        await Assert.That(pane.Tests.CoverageEarlierText).IsEqualTo("This coverage is from before the rerun.");
        await Assert.That(pane.Tests.FailedTests.Count).IsEqualTo(6);

        // It ends: read once, and until the answer nothing is said of the old ones.
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => DefaultFixtures.IsTestsRead(uri) ? release.Task : Task.CompletedTask;
        fixtures.Capture.MapBody = (_, body) => body.Replace("Finds_couch_for_sofa", "Finds_stool_for_seat", StringComparison.Ordinal);
        var second = first with { FinishedAt = first.FinishedAt!.Value.AddHours(1) };
        row.Update(second, _at);
        await Assert.That(pane.Tests.TestsTab.Count).IsEmpty();
        await Assert.That(pane.Top.Attention!.Box.Title).IsEqualTo("Search API tests and 1 more job failed");
        await Assert.That(pane.Top.Attention!.Action).IsEqualTo(PipelineRunDetailViewModel.OpenFailedJobAction);
        release.SetResult();
        await pane.AllLoaded;
        await Assert.That(pane.Top.Attention!.Box.Title).IsEqualTo("6 of 1,102 tests failed");
        await Assert.That(pane.Top.Attention!.Box.Detail!).StartsWith("Finds_stool_for_seat: ");
        await Assert.That(pane.Tests.TestsTab.Count).IsEqualTo("6 failed");
        await Assert.That(pane.Tests.PartialText).IsNull();
        await Assert.That(pane.Tests.CoverageEarlierText).IsNull();

        // The polls after it read nothing, nor does a late answer of the attempt before; each thing was read once.
        row.Update(second with { Reason = "x" }, _at);
        row.Update(first, _at);
        row.Update(second, _at);
        await pane.AllLoaded;
        await Assert.That(Reads().Count).IsEqualTo(13);
        await Assert.That(Reads().Distinct().Count()).IsEqualTo(13);

        // One that no poll saw going is another attempt too, by its later end.
        row.Update(second with { FinishedAt = second.FinishedAt!.Value.AddHours(1) }, _at);
        await pane.AllLoaded;
        await Assert.That(Reads().Count).IsEqualTo(26);

        List<string> Reads() => [.. fixtures.Requests.Skip(before).Where(DefaultFixtures.IsTestsRead)];
    }

    [Test]
    public async Task Names_a_build_gives_stay_one_line_each_in_the_box()
    {
        var name = new string('n', 400);
        foreach (var given in new[] { name, "first\nsecond" })
        {
            var shown = given == name ? RunFailure.Clean(name, RunFailure.MaxName)! : "first";
            await Assert.That(shown.Length).IsLessThanOrEqualTo(RunFailure.MaxName);
            var failed = Run(Stage(given, new FailedJobSnapshot(given, "e")));
            await Assert.That(RunAttention.Of(failed, null)!.Box.Title).IsEqualTo($"{shown} failed");

            var tests = new RunTests([], [new FailedTest(given, null, null, "m", null, null)], false);
            var box = RunAttention.Of(failed, tests)!.Box;
            await Assert.That(box.Detail).IsEqualTo($"{shown}: m\n{shown} failed");

            var waits = Run(Stage(given) with { AwaitingApproval = true }) with { State = RunState.Running, Result = RunResult.None };
            await Assert.That(RunAttention.Of(waits, null)!.Box.Title).IsEqualTo($"{shown} waits for approval");
        }
    }

    [Test]
    public async Task A_failed_job_says_its_first_error_and_a_run_that_needs_nothing_has_no_box()
    {
        var one = Run(Stage("Test", new FailedJobSnapshot("Unit tests", "first line\nsecond line")));
        var box = RunAttention.Of(one, null)!.Box;
        await Assert.That(box.Title).IsEqualTo("Unit tests failed");
        await Assert.That(box.Detail!).StartsWith("first line");
        await Assert.That(box.Detail!).DoesNotContain("\n");

        // Never more than three lines, however many jobs and stages failed.
        var many = Run(Stage("A", new FailedJobSnapshot("a", "x"), new FailedJobSnapshot("b", "y")), Stage("B", new FailedJobSnapshot("c", null)));
        await Assert.That(RunAttention.Of(many, null)!.Box.Title).IsEqualTo("a and 2 more jobs failed");

        foreach (var quiet in new[]
        {
            Run() with { Stages = null },
            one with { Result = RunResult.Succeeded },
            one with { Result = RunResult.Canceled },
            one with { State = RunState.Running, Result = RunResult.None },
        })
        {
            await Assert.That(RunAttention.Of(quiet, null)).IsNull();
        }
    }

    [Test]
    [Arguments("9124", StatusKind.Waiting, "Deploy to Test: approval timed out", "nobody approved it in time")]
    [Arguments("9125", StatusKind.Neutral, "Deploy to Prod rejected", "Rejected by Alex Example")]
    [Arguments("9130", StatusKind.Waiting, "Deploy to Prod waits for approval", null)]
    public async Task An_approval_that_stopped_or_holds_a_run_is_said(string run, StatusKind status, string title, string? detail)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:" + run)).IsTrue();
        await page.WhenLoadedAsync();

        var attention = page.Panel.Detail.Top.Attention!;
        await Assert.That(attention.Box.Status).IsEqualTo(status);
        await Assert.That(attention.Box.Title).IsEqualTo(title);
        await Assert.That(attention.ButtonText).IsNull();
        if (detail is null)
        {
            await Assert.That(attention.Box.Detail).IsNull();
        }
        else
        {
            await Assert.That(attention.Box.Detail!).Contains(detail);
        }
    }

    [Test]
    public async Task Every_action_is_a_button_or_in_More_and_More_ends_with_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        var run = page.Panel.Detail;

        await Assert.That(string.Join(", ", run.Top.More.Select(m => m.Text))).IsEqualTo("Send to Claude…, New tag…, Copy id, Copy link, Open in browser");
        await Assert.That(Missing(PipelineActions.All, [run.RerunFailedJobsAction, run.CancelAction, run.RunNewAction], run.Top.More)).IsEmpty();

        await PipelinesViewTests.ShowPipelinesAsync(page);
        await Assert.That(page.StartAction(PipelineListPanel.SelectAction + "46")).IsTrue();
        await page.WhenLoadedAsync();
        var pipeline = page.PipelineList.Detail;
        await Assert.That(Missing(PipelineListActions.All, [pipeline.RunNewAction], pipeline.More)).IsEmpty();
        await Assert.That(pipeline.Attention).IsNull();
        await Assert.That(pipeline.IsReadOld).IsFalse();

        static IEnumerable<string> Missing(IReadOnlyList<ActionDescriptor> all, BoundAction[] buttons, IReadOnlyList<MenuEntry> more) =>
            all.Where(a => a != PipelineActions.RetryStage && a != PipelineActions.RetryJobs && buttons.All(b => b.Action.Name != a.Name) && more.All(m => m.Text != a.Label && m.Name != a.Name))
                .Select(a => a.Name);
    }

    [Test]
    public async Task The_buttons_ask_about_the_run_that_is_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        var pane = page.Panel.Detail;

        // From one failed run to another: what is asked is about the second.
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction("select-run:9113")).IsTrue();
        await page.WhenLoadedAsync();
        pane.RerunFailedJobsAction.Command.Execute(null);
        var request = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(request.Details).Contains("/9113/");
        await Assert.That(request.Details).DoesNotContain("9117");
    }

    [Test]
    public async Task The_time_stands_out_after_a_failed_read_and_not_for_an_old_finished_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        var pane = page.Panel.Detail;
        await Assert.That(pane.Top.IsReadOld).IsFalse();

        fixtures.Capture.Status = (_, url) => url.Contains("/build/builds?", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        page.Panel.RefreshCommand.Execute(null);
        await test.Services.Sync.WhenSettledAsync();
        await Assert.That(pane.Top.IsReadOld).IsTrue();
    }

    [Test]
    public async Task Another_team_and_no_profile_get_a_box_of_the_runs_own_words_only()
    {
        using var fixtures = new DefaultFixtures(otherTeam: true);
        using var test = fixtures.Services();
        using var page = await RunPipelineTests.OpenAsync(test);
        await Assert.That(page.StartAction("scope:everyone")).IsTrue();
        await page.WhenLoadedAsync();
        foreach (var id in new[] { "6201", "6202", "6203" })
        {
            await Assert.That(page.StartAction("select-run:" + id)).IsTrue();
            await page.WhenLoadedAsync();
            await page.Panel.Detail.AllLoaded;
            var top = page.Panel.Detail.Top;
            await Assert.That(top.Attention?.Box.Title).IsNotEqualTo(string.Empty);
            var said = $"{top.Attention?.Box.Title} {top.Attention?.Box.Detail} {top.Reason}";
            await Assert.That(said).DoesNotContain("Prod");
            await Assert.That(said).DoesNotContain("Deployments page");
        }
    }

    private static StageSnapshot Stage(string name, params FailedJobSnapshot[] failed) =>
        new(name, name, 1, StageState.Completed, StageResult.Failed, failed);

    private static PipelineRunSnapshot Run(params StageSnapshot[] stages) => new(
        1, 2, "ci", "1", RunState.Completed, RunResult.Failed, "refs/heads/main", null, null, null, "Alex Example", "Manual", _at, _at, _at, null, stages);
}
