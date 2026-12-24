using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// Every detail pane's content stops at <c>Size.PaneContent.Max</c> on a wide pane (<see cref="ReadableWidth"/>), at the
/// left, and below it takes the whole width as before: each pane kind (and each of its tabs) laid out from 2400 px down
/// to 400 (<see cref="LayoutWidths.Sweep"/>, which names the maximum with the pane's insets). The content is never wider
/// than the maximum nor narrower than its slot below it, starts at the pane's inset, no text is drawn past it, and an
/// open diff and job log take the whole pane.
/// </summary>
public class PaneContentWidthTests
{
    private const int Widest = 2400;
    private const int Narrowest = 400;

    [Test]
    public async Task The_pull_request_pane_stops_at_the_maximum_on_every_tab_and_its_diff_takes_the_pane()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = Show(view);
            var found = new List<string>();
            foreach (var tab in new[] { PullRequestTab.Overview, PullRequestTab.Comments, PullRequestTab.Files, PullRequestTab.Commits })
            {
                detail.ShowTab(tab);
                await detail.AllLoaded;
                found.AddRange(Sweep(window, view, $"pull request {tab}"));
            }

            detail.StartAction("open-file:/src/Export/RetryBudget.cs");
            await detail.AllLoaded;
            found.AddRange(SweepFull(window, view, view.FindControl<Grid>("DiffGrid")!, "pull request diff"));
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_person_card_opens_by_the_avatar_it_came_from_in_capped_content()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = Widest, Height = 1600, Content = view };
            window.Show();
            var found = new List<string>();
            foreach (var tab in new[] { PullRequestTab.Overview, PullRequestTab.Comments })
            {
                detail.ShowTab(tab);
                await detail.AllLoaded;
                Layouts.ToWidth(window, Widest);

                // The avatar furthest right that the pane shows: a card from it must sit by it, inside the content.
                var anchor = view.GetVisualDescendants().OfType<Avatar>()
                    .Where(a => a.IsEffectivelyVisible && a.Person is not null && Boxes.Visible(a, window).Width > 0)
                    .MaxBy(a => a.TranslatePoint(default, window)!.Value.X);
                if (anchor is null)
                {
                    found.Add($"{tab}: no avatar shown");
                    continue;
                }

                PersonCard.Open(anchor, anchor.Person);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var card = PersonCard.Current;
                if (card is null)
                {
                    found.Add($"{tab}: no card opened");
                    continue;
                }

                var at = new Rect(anchor.TranslatePoint(default, window)!.Value, anchor.Bounds.Size);
                var box = new Rect(card.TranslatePoint(default, window)!.Value, card.Bounds.Size);
                if (Math.Abs(box.X - at.X) > 0.5 || box.Intersects(at) || Math.Min(Math.Abs(box.Top - at.Bottom), Math.Abs(at.Top - box.Bottom)) > 16)
                {
                    found.Add($"{tab}: the card {box} does not sit by the avatar {at} it came from");
                }

                PersonCard.Close();
                Dispatcher.UIThread.RunJobs();
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_work_item_pane_stops_at_the_maximum_with_its_environments_and_discussion()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var board = new SprintBoard(fixtures.Connection, test.Services, null) { IsPageVisible = true };
            await board.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();

            // 4131: children, the table of changes and a discussion.
            board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == 4131));
            await board.Detail.WhenIdleAsync();
            board.Detail.Top.AreChangesOpen = true;
            var view = new WorkItemDetailView { DataContext = board.Detail };
            var window = Show(view);
            var found = new List<string>();
            foreach (var tab in new[] { WorkItemTab.Overview, WorkItemTab.Discussion })
            {
                board.Detail.SelectedTab = tab;
                await board.Detail.WhenIdleAsync();
                found.AddRange(Sweep(window, view, $"work item {tab}"));
            }

            window.Close();
            board.IsPageVisible = false;
            board.Dispose();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_run_pane_stops_at_the_maximum_and_its_job_log_takes_the_pane()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction("select-run:9117");
            await page.WhenLoadedAsync();
            var detail = page.Panel.Detail;
            await detail.TimelineLoaded;
            var view = new PipelineRunDetailView { DataContext = detail };
            var window = Show(view);
            var found = Sweep(window, view, "run");

            page.StartAction("open-job");
            await detail.JobLog.Loaded;
            // The log takes the pane right of the steps column (a full-height column beside it once the pane holds both
            // minimums), else the whole width under the steps.
            var steps = view.FindControl<Border>("StepsHost")!;
            var splitter = view.FindControl<GridSplitter>("StepsSplitter")!;
            found.AddRange(SweepFull(window, view, view.FindControl<LogView>("Log")!, "job log",
                () => detail.JobLog.IsStepsBeside ? steps.TranslatePoint(default, view)!.Value.X + steps.Bounds.Width + splitter.Bounds.Width : 0));
            window.Close();
            page.OnHidden();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_approval_deploy_target_and_version_panes_stop_at_the_maximum()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            var found = new List<string>();

            using (var approvals = new ApprovalPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await approvals.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();
                approvals.Detail.Selected = approvals.VisibleRows()[0];
                found.AddRange(SweepAlone(new ApprovalDetailView { DataContext = approvals.Detail }, "approval"));
            }

            using (var deployments = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services))
            {
                deployments.OnShown();
                await deployments.WhenLoadedAsync();
                deployments.StartAction("select-target:orders-api/Test");
                await deployments.WhenLoadedAsync();
                found.AddRange(SweepAlone(new DeploymentTargetDetailView { DataContext = deployments.Targets.Detail }, "deploy target"));
                deployments.OnHidden();
            }

            using (var releases = new ReleasesViewModel(test.Services.Connection.Current!, test.Services))
            {
                releases.OnShown();
                await releases.WhenLoadedAsync();
                releases.StartAction("select-version:v2.8.0");
                await releases.WhenLoadedAsync();
                found.AddRange(SweepAlone(new ReleaseDetailView { DataContext = releases.Board.Detail }, "version"));
                releases.OnHidden();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static List<string> SweepAlone(Control view, string what)
    {
        var window = Show(view);
        var found = Sweep(window, view, what);
        window.Close();
        return found;
    }

    // Lays the pane out at every swept width and records content wider than the maximum, narrower than its slot below
    // it, not at the left, or text drawn past the content's right edge.
    private static List<string> Sweep(Window window, Control view, string what)
    {
        var max = (double)Application.Current!.FindResource("Size.PaneContent.Max")!;
        var problems = new List<string>();
        var capped = false;
        foreach (var width in LayoutWidths.Sweep(Widest, Narrowest, LayoutWidths.PaneContentFull()))
        {
            Layouts.ToWidth(window, width);
            var shown = view.GetVisualDescendants().OfType<ReadableWidth>()
                .Where(r => r.IsEffectivelyVisible && r.Child is { IsVisible: true })
                .ToList();
            if (shown.Count == 0)
            {
                problems.Add($"{what} {width}: no content stops at the maximum");
                continue;
            }

            foreach (var readable in shown)
            {
                var child = readable.Child!;
                var margin = child.Margin.Left + child.Margin.Right;
                var expected = Math.Min(readable.Bounds.Width - margin, max);
                capped |= readable.Bounds.Width - margin > max + 1;
                if (Math.Abs(child.Bounds.Width - expected) > 0.5)
                {
                    problems.Add($"{what} {width}: the content is {child.Bounds.Width} wide in a {readable.Bounds.Width} slot, not {expected}");
                }

                if (Math.Abs(child.Bounds.X - child.Margin.Left) > 0.5)
                {
                    problems.Add($"{what} {width}: the content starts at {child.Bounds.X}, not at its inset {child.Margin.Left}");
                }

                if (readable.TranslatePoint(default, view)!.Value.X + readable.Bounds.Width > view.Bounds.Width + 0.5)
                {
                    problems.Add($"{what} {width}: the content's slot leaves the pane");
                }

                var right = child.TranslatePoint(default, view)!.Value.X + child.Bounds.Width;
                problems.AddRange(child.GetVisualDescendants().OfType<TextBlock>()
                    .Select(t => (Text: t, Rect: Boxes.Visible(t, view)))
                    .Where(t => t.Rect.Width > 0 && t.Rect.Height > 0 && t.Rect.Right > right + 0.5)
                    .Select(t => $"{what} {width}: '{t.Text.Text}' is drawn to {t.Rect.Right}, past the content's {right}"));
            }
        }

        if (!capped)
        {
            problems.Add($"{what}: no width was wide enough to stop the content");
        }

        return problems;
    }

    // An open diff or job log: the whole pane at every width, never stopped at the maximum.
    private static List<string> SweepFull(Window window, Control view, Control full, string what, Func<double>? start = null)
    {
        var problems = new List<string>();
        foreach (var width in LayoutWidths.Sweep(Widest, Narrowest))
        {
            Layouts.ToWidth(window, width);
            if (!full.IsEffectivelyVisible)
            {
                problems.Add($"{what} {width}: not shown");
                continue;
            }

            var left = full.TranslatePoint(default, view)!.Value.X;
            var expected = start?.Invoke() ?? 0;
            if (Math.Abs(left - expected) > 0.5 || Math.Abs(left + full.Bounds.Width - view.Bounds.Width) > 0.5)
            {
                problems.Add($"{what} {width}: drawn from {left} to {left + full.Bounds.Width}, not from {expected} across the {view.Bounds.Width} px pane");
            }

            if (full.GetVisualAncestors().TakeWhile(a => a != view).OfType<ReadableWidth>().Any())
            {
                problems.Add($"{what} {width}: inside a ReadableWidth");
            }
        }

        return problems;
    }

    private static Window Show(Control view)
    {
        var window = new Window { Width = Widest, Height = 900, Content = view };
        window.Show();
        return window;
    }
}
