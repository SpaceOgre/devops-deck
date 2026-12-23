using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// An open job's keys in the real (headless) window, through the key router: Esc from the steps column goes back to the
/// run's stages and the footer says so ("Esc stages"), then back to the list; F leaves the column for the log's area also
/// when no log shows; and a run tab in the side pane shows the same keys in the footer as the page footers do.
/// </summary>
public class JobLogWindowTests
{
    [Test]
    public async Task Esc_from_the_steps_goes_to_the_stages_then_the_list_and_the_footer_says_so()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9117");
                await shell.WhenIdleAsync();
                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PipelineRunDetailView>().Single(v => v.IsEffectivelyVisible);
                var steps = view.FindControl<Border>("StepsHost")!;
                var frame = view.FindAncestorOfType<PaneFrame>()!;

                // Opened by keys from the detail pane (j j to the first failed job, Enter): the keyboard follows into the
                // log's lines, as #81's focus rules leave it in the page.
                window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
                window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await ((PipelineRunDetailViewModel)view.DataContext!).JobLog.Loaded;
                await Layouts.SettleAsync(window);
                var inLines = IsIn(window, view.FindControl<LogView>("Log")!);

                // F from the pane's frame: into the steps column.
                window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
                await Layouts.SettleAsync(window);
                var inSteps = IsIn(window, steps);
                var escWhileOpen = Footer(window).Hints?.EscText;

                // Esc from the column: the log closes, the keys stay in the detail pane (the run's stages).
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                await Layouts.SettleAsync(window);
                var detail = (PipelineRunDetailViewModel)view.DataContext!;
                var logClosed = !detail.IsLogOpen;
                var focusAfterFirst = shell.Panes.Focused;
                var keysInPane = IsIn(window, frame);
                var escAfter = Footer(window).Hints?.EscText;

                // Esc again: back to the list.
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                await Layouts.SettleAsync(window);
                return (inLines, inSteps, escWhileOpen, logClosed, focusAfterFirst, keysInPane, escAfter, focusAfterSecond: shell.Panes.Focused);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(seen.inLines).IsTrue();
        await Assert.That(seen.inSteps).IsTrue();
        await Assert.That(seen.escWhileOpen).IsEqualTo("stages");
        await Assert.That(seen.logClosed).IsTrue();
        await Assert.That(seen.focusAfterFirst).IsEqualTo(Pane.Detail);
        await Assert.That(seen.keysInPane).IsTrue();
        await Assert.That(seen.escAfter).IsEqualTo("list");
        await Assert.That(seen.focusAfterSecond).IsEqualTo(Pane.List);
    }

    // With no log shown, F did nothing in the column, so the keyboard could not leave it.
    [Test]
    public async Task F_leaves_the_steps_for_the_logs_area_when_the_step_has_no_log()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9117");
                await shell.WhenIdleAsync();
                shell.StartAction("open-job");
                await shell.WhenIdleAsync();
                shell.StartAction("open-step:Publish test results");
                await shell.WhenIdleAsync();
                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PipelineRunDetailView>().Single(v => v.IsEffectivelyVisible);
                PressF(window);
                await Layouts.SettleAsync(window);
                var inSteps = IsIn(window, view.FindControl<Border>("StepsHost")!);
                PressF(window);
                await Layouts.SettleAsync(window);
                var inArea = IsIn(window, view.FindControl<DockPanel>("LogArea")!);
                PressF(window);
                await Layouts.SettleAsync(window);
                var backInSteps = IsIn(window, view.FindControl<Border>("StepsHost")!);
                return (inSteps, inArea, backInSteps);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(seen.inSteps).IsTrue();
        await Assert.That(seen.inArea).IsTrue();
        await Assert.That(seen.backInSteps).IsTrue();
    }

    // A press is a key-down and a key-up: a second key-down without a key-up is a held key's repeat, which the key router
    // swallows for an action key.
    private static void PressF(Window window)
    {
        window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
        window.KeyRelease(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
    }

    // The side pane's footer names a run tab's keys as the page footers do, and what Esc does there.
    [Test]
    public async Task A_run_tab_in_the_side_pane_shows_its_keys_in_the_footer()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9142");
                await shell.WhenIdleAsync();
                shell.StartAction($"open-beside:{PipelinesFeature.RunItemKind}:9117");
                await shell.WhenIdleAsync();
                var tab = shell.SidePane.Active!.Tab;
                await tab.WhenIdleAsync();
                shell.Panes.Focus(Pane.Side);
                await Layouts.SettleAsync(window);
                var rerun = ((PipelineRunItemTab)tab).Detail.RerunHint;
                var closed = (Texts(window), Footer(window).Hints?.EscText);

                await Assert.That(tab.StartAction("open-job")).IsTrue();
                await tab.WhenIdleAsync();
                await ((PipelineRunItemTab)tab).Detail.JobLog.Loaded;
                await Layouts.SettleAsync(window);
                var open = (Texts(window), Footer(window).Hints?.EscText);

                // The page's own keys stay off while the side pane has the focus.
                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);
                return (rerun, closed, open, detail: Texts(window));
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(seen.closed.Item1).Contains(seen.rerun);
        await Assert.That(seen.closed.Item1).DoesNotContain("steps / log");
        await Assert.That(seen.closed.Item2).IsEqualTo("back");
        await Assert.That(seen.open.Item1).Contains("steps / log");
        await Assert.That(seen.open.Item2).IsEqualTo("stages");
        await Assert.That(seen.detail).DoesNotContain("steps / log");
    }

    // Before: a running job's view had no Refresh. The job's header has one, with F5 (which reads the job again from
    // any pane, with the page's lists: RefreshKeyTests).
    [Test]
    public async Task The_jobs_header_has_refresh_with_its_f5()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9120");
                await shell.WhenIdleAsync();
                shell.StartAction("open-job");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PipelineRunDetailView>().Single(v => v.IsEffectivelyVisible);
                var detail = (PipelineRunDetailViewModel)view.DataContext!;
                await detail.JobLog.Loaded;
                await Layouts.SettleAsync(window);
                var button = view.FindControl<ActionButton>("JobRefresh")!;
                return (button.IsEffectivelyVisible, button.IsEffectivelyEnabled, button.Keys);
            }
            finally
            {
                window.Close();
            }
        });

        // What F5 reads, from each pane, is RefreshKeyTests' (the job's cases among them).
        await Assert.That(seen.Item1).IsTrue();
        await Assert.That(seen.Item2).IsTrue();
        await Assert.That(seen.Item3).IsEqualTo("F5");
    }

    // Before: three rows of the steps column looked selected at once (the open job, the cursor's step and the
    // shown step all took the selected colour). Only the shown step does now.
    [Test]
    public async Task Only_the_shown_step_has_the_selected_colour_in_the_steps_column()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9120");
                await shell.WhenIdleAsync();
                shell.StartAction("open-job");
                await shell.WhenIdleAsync();
                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<PipelineRunDetailView>().Single(v => v.IsEffectivelyVisible);
                var detail = (PipelineRunDetailViewModel)view.DataContext!;
                await detail.JobLog.Loaded;

                // The cursor onto an earlier step, the shown step left as it is.
                await Assert.That(detail.JobLog.Steps.MoveTo(detail.JobLog.Outline.OfType<StepRow>().First(s => s.Name == "Initialize job"))).IsTrue();
                await Layouts.SettleAsync(window);
                window.TryFindResource("Surface.Selected", window.ActualThemeVariant, out var selected);
                var colour = ((Avalonia.Media.ISolidColorBrush)selected!).Color;
                var rows = view.FindControl<ItemsControl>("OutlineList")!.GetRealizedContainers()
                    .SelectMany(c => c.GetVisualDescendants().OfType<Button>().Take(1))
                    .ToList();
                var strong = rows.Where(b => b.Background is Avalonia.Media.ISolidColorBrush brush && brush.Color == colour)
                    .Select(b => b.DataContext switch { StepRow s => $"step {s.Name}", LogJobRow j => $"job {j.Name}", _ => "?" })
                    .ToList();
                var cursor = rows.Single(b => b.DataContext is StepRow { Name: "Initialize job" });
                return (strong, cursorMarked: cursor.Classes.Contains("link-cursor"), shown: detail.JobLog.Step!.Name);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(seen.shown).IsEqualTo("Run tests");
        await Assert.That(seen.strong).IsEquivalentTo(["step Run tests"]);
        await Assert.That(seen.cursorMarked).IsTrue();
    }

    private static int Count(DefaultFixtures fixtures, string path) => fixtures.Requests.Count(r => r.Contains(path, StringComparison.Ordinal));

    // Enter on a coverage folder row that has the keyboard's focus (as after a click on it) opens it once, and again closes
    // it: the key router takes Enter in its tunnel, so the row's button never also clicks.
    [Test]
    public async Task Enter_on_a_focused_coverage_folder_toggles_it_once()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, PipelinesFeature.PageKey);
            try
            {
                shell.StartAction("select-run:9111");
                await shell.WhenIdleAsync();
                var view = window.GetVisualDescendants().OfType<PipelineRunDetailView>().Single(v => v.IsEffectivelyVisible);
                var detail = (PipelineRunDetailViewModel)view.DataContext!;
                await detail.Tests.Loaded;
                detail.ShowTab(RunPaneTab.Coverage);
                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);
                var tree = detail.Tests.CoverageTree;
                var folder = tree.Rows.First(r => r.IsFolder);
                detail.Jobs.MoveTo(folder);
                await Layouts.SettleAsync(window);
                var list = view.FindControl<ItemsControl>("CoverageList")!;
                var button = list.ContainerFromItem(folder)!.GetVisualDescendants().OfType<Button>().First();
                button.Focus();
                await Layouts.SettleAsync(window);
                var focused = window.FocusManager?.GetFocusedElement() == button;
                var rows = tree.Rows.Count;

                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await Layouts.SettleAsync(window);
                var afterFirst = (folder.IsExpanded, tree.Rows.Count > rows);

                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await Layouts.SettleAsync(window);
                return (focused, afterFirst, closed: !folder.IsExpanded && tree.Rows.Count == rows);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(seen.focused).IsTrue();
        await Assert.That(seen.afterFirst).IsEqualTo((true, true));
        await Assert.That(seen.closed).IsTrue();
    }

    private static async Task<(MainWindowViewModel Shell, MainWindow Window)> OpenAsync(TestServices test, string page)
    {
        var (shell, window) = ShellWindow.Create(test, 1600);
        window.Show();
        shell.Start(page);
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
        return (shell, window);
    }

    private static PaneFooter Footer(Window window) =>
        window.GetVisualDescendants().OfType<PaneFooter>().Single(f => f.IsEffectivelyVisible);

    // The footer's shown hint texts.
    private static List<string> Texts(Window window) =>
        [.. Footer(window).GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 }).Select(t => t.Text!)];

    private static bool IsIn(Window window, Visual host) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (focused == host || host.IsVisualAncestorOf(focused));
}
