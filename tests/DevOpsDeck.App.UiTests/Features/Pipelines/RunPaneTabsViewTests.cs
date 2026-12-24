using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The run pane's tabs in a real (headless) <see cref="PipelineRunDetailView"/> on the Pipelines page: each run keeps each
/// tab's scroll place (going back to a run shows its tab where it was left; another run starts at the top), and
/// <c>show-tests</c> shows the Tests tab at its failed tests.
/// </summary>
public class RunPaneTabsViewTests
{
    [Test]
    public async Task Each_run_keeps_its_tab_and_that_tabs_scroll_place()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            var detail = page.Panel.Detail;
            var view = new PipelineRunDetailView { DataContext = detail };
            var window = new Window { Width = 900, Height = 420, Content = view };
            window.Show();
            var found = new List<string>();

            await SelectAsync(page, 9117);
            detail.ShowTab(RunPaneTab.Tests);
            Layouts.Settle(window);
            var tests = view.FindControl<ScrollViewer>("TestsScroll")!;
            if (tests.Extent.Height <= tests.Viewport.Height + 100)
            {
                found.Add($"9117's Tests tab does not scroll ({tests.Extent.Height:0} in {tests.Viewport.Height:0})");
            }

            tests.Offset = new Vector(0, 100);
            Layouts.Settle(window);

            // Another run: it starts on Stages, at the top.
            await SelectAsync(page, 9145);
            Layouts.Settle(window);
            if (detail.Tab != RunPaneTab.Stages || view.FindControl<ScrollViewer>("StagesScroll")!.Offset.Y != 0)
            {
                found.Add($"9145 shows {detail.Tab} at {view.FindControl<ScrollViewer>("StagesScroll")!.Offset.Y:0}");
            }

            // Back: the Tests tab where it was left.
            await SelectAsync(page, 9117);
            Layouts.Settle(window);
            if (detail.Tab != RunPaneTab.Tests || Math.Abs(tests.Offset.Y - 100) > 1)
            {
                found.Add($"back on 9117: {detail.Tab} at {tests.Offset.Y:0}, not Tests at 100");
            }

            // Its Stages tab was never scrolled: at the top.
            detail.ShowTab(RunPaneTab.Stages);
            Layouts.Settle(window);
            if (view.FindControl<ScrollViewer>("StagesScroll")!.Offset.Y != 0)
            {
                found.Add("9117's Stages tab is not at the top");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Show_tests_shows_the_tests_tab_at_its_failed_tests()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 900, Height = 420, Content = view };
            window.Show();
            Layouts.Settle(window);
            var found = new List<string>();

            if (!tab.StartAction(PipelineRunDetailViewModel.ShowTestsAction))
            {
                found.Add("show-tests did nothing");
            }

            await tab.Detail.Tests.Loaded;
            Layouts.Settle(window);
            var scroll = view.FindControl<ScrollViewer>("TestsScroll")!;
            var heading = view.FindControl<TextBlock>("FailedTestsHeading")!;
            var top = heading.TranslatePoint(default, scroll)!.Value.Y;
            if (!scroll.IsEffectivelyVisible || !heading.IsEffectivelyVisible || top < -0.5 || top > scroll.Viewport.Height)
            {
                found.Add($"the failed tests are not in view ({top:0} in {scroll.Viewport.Height:0})");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Coverage_without_modules_shows_its_totals_and_no_modules_heading()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9151, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            tab.Detail.ShowTab(RunPaneTab.Coverage);
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 900, Height = 700, Content = view };
            window.Show();
            Layouts.Settle(window);
            var shown = view.FindControl<Control>("CoverageSection")!.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Bounds.Height > 0 && t.Text is { Length: > 0 }).Select(t => t.Text!).ToList();
            window.Close();
            var found = new List<string>();
            if (!shown.Any(t => t.EndsWith(" %", StringComparison.Ordinal)))
            {
                found.Add("no coverage total shown");
            }

            found.AddRange(shown.Where(t => t.Contains("odules", StringComparison.Ordinal)).Select(t => $"\"{t}\" shown without modules"));
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task SelectAsync(PipelinesViewModel page, int runId)
    {
        if (!page.StartAction($"select-run:{runId}"))
        {
            throw new InvalidOperationException($"run {runId} is not on the page");
        }

        await page.WhenLoadedAsync();

        // Each selection reads the run's tests again: its Tests tab has its length back once they are in.
        await page.Panel.Detail.Tests.Loaded;
    }
}
