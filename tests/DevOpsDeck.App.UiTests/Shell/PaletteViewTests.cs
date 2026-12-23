using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// The palette's text mode in a real view: an item result is drawn above the commands with its label, title and note,
/// Shift+Enter in the filter box opens the pasted link in the browser and Enter opens the item beside, as a keyboard
/// sends them; and the grouped rows: headings that the keys and the mouse skip, a level opened by a click, and a card
/// that stays inside the smallest window.
/// </summary>
public class PaletteViewTests
{
    private const string Link = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/docs-site/pullrequest/4760";

    [Test]
    public async Task In_the_smallest_window_the_rows_scroll_with_the_current_one_in_view_and_headings_are_skipped()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var registry = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(registry);
        var shell = new MainWindowViewModel(registry.Registry, test.Services);

        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            shell.Start("pullrequests");
            await shell.WhenIdleAsync();
            var view = new PaletteView { DataContext = shell.Palette };
            var window = new Window { Width = 900, Height = 480, Content = view };
            window.Show();
            shell.OpenPalette();
            var list = view.FindControl<ListBox>("CommandList")!;
            var card = view.FindControl<Border>("Card")!;
            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            Layout();
            var filter = view.FindControl<TextBox>("FilterBox")!;
            filter.Focus();

            // Just opened, the last row opens every command: a click on it opens that level and typing still works.
            var all = shell.Palette.Rows.OfType<PaletteEntry>().Last();
            list.ScrollIntoView(all);
            Layout();
            var row = list.ContainerFromItem(all)!;
            var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
            Layout();
            if (shell.Palette.Level?.Name != PaletteLayout.AllCommandsName || !filter.IsFocused)
            {
                found.Add($"a click on {all.Label} opened {shell.Palette.Level?.Name ?? "nothing"} (filter focused: {filter.IsFocused})");
            }

            if (card.Bounds.Bottom > window.Height)
            {
                found.Add($"the card ends at {card.Bounds.Bottom}");
            }

            var count = shell.Palette.Rows.OfType<PaletteEntry>().Count();
            for (var i = 0; i <= count; i++)
            {
                window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                Layout();
                if (shell.Palette.Current is not PaletteEntry current)
                {
                    found.Add($"Down reached {shell.Palette.Current}");
                    break;
                }

                var container = list.ContainerFromItem(current);
                var top = container?.TranslatePoint(default, list)?.Y;
                if (container is null || top < -0.5 || top + container.Bounds.Height > list.Bounds.Height + 0.5)
                {
                    found.Add($"{current.Label} is out of view at {top}");
                }
                else if (AutomationProperties.GetName(container) != current.AccessibleName)
                {
                    found.Add($"{current.Label} is announced as {AutomationProperties.GetName(container)}");
                }
            }

            // A heading selected in the list itself (as an automation client can) does not stay selected.
            list.SelectedItem = shell.Palette.Rows.OfType<PaletteHeading>().First();
            Layout();
            if (shell.Palette.Current is not PaletteEntry || !ReferenceEquals(list.SelectedItem, shell.Palette.Current))
            {
                found.Add($"a selected heading left {list.SelectedItem} selected, {shell.Palette.Current} current");
            }

            if (list.GetRealizedContainers().Any(c => c.DataContext is PaletteHeading && c.IsHitTestVisible))
            {
                found.Add("a heading can be clicked");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task One_press_of_enter_searches_and_opens_nothing_in_the_results_until_it_is_pressed_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var (shell, window) = ShellWindow.Create(test, 1200, 800);
            window.Show();
            shell.Start("pullrequests");
            await shell.WhenIdleAsync();
            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            void Down()
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                Layout();
            }

            shell.OpenPalette();
            shell.Palette.Filter = "invoice";
            Layout();
            Down();
            var searched = shell.Palette.Level?.IsSearch == true;
            // The key is still down: it repeats before and after the results arrive.
            Down();
            await shell.Palette.ResultsLoaded;
            Layout();
            Down();
            Down();
            var held = (Open: shell.Palette.IsOpen, Tabs: shell.SidePane.Tabs.Count, Browser: test.Launcher.Opened.Count);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines is { Count: > 0 } inlines ? inlines.OfType<Run>().Select(r => r.Text) : [t.Text]).ToList();

            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            test.Time.Advance(TimeSpan.FromSeconds(1));
            Down();
            var beside = shell.SidePane.ActiveTab?.Ref.ToString();
            window.Close();
            return (searched, held, texts, beside);
        });

        await Assert.That(seen.searched).IsTrue();
        await Assert.That(seen.held).IsEqualTo((true, 0, 0));
        await Assert.That(seen.texts).Contains("Work items");
        await Assert.That(seen.texts).Contains("Ready to verify");
        await Assert.That(seen.beside).IsEqualTo("workitem:4101");
    }

    [Test]
    public async Task A_row_pressed_is_the_one_the_release_opens_when_a_group_answers_above_it_in_between()
    {
        using var fixtures = new DefaultFixtures();
        var workItems = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("workitemsearchresults", StringComparison.Ordinal) ? workItems.Task : Task.CompletedTask;
        using var test = fixtures.Services();

        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var (shell, window) = ShellWindow.Create(test, 1200, 800);
            window.Show();
            shell.Start("pullrequests");
            await shell.WhenIdleAsync();
            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            shell.OpenPalette();
            shell.Palette.EnterSearch("invoice");
            await Layouts.UntilAsync(window, () => shell.Palette.Rows.OfType<PaletteEntry>().Count() >= 5);

            var view = window.GetVisualDescendants().OfType<PaletteView>().Single();
            var list = view.FindControl<ListBox>("CommandList")!;
            var entry = shell.Palette.Rows.OfType<PaletteEntry>().First(e => e.Command.Title == "invoice-table.ts");
            var row = list.ContainerFromItem(entry)!;
            var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            Layout();
            workItems.SetResult();
            await shell.Palette.ResultsLoaded;
            Layout();
            var current = shell.Palette.Selected?.Title;
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
            Layout();
            var opened = test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList();
            var tabs = shell.SidePane.Tabs.Count;
            window.Close();
            return (current, opened, tabs);
        });

        await Assert.That(seen.current).IsEqualTo("invoice-table.ts");
        await Assert.That(seen.tabs).IsEqualTo(0);
        await Assert.That(seen.opened.Single()).Contains("invoice-table.ts");
    }

    [Test]
    public async Task A_pasted_link_draws_its_row_and_shift_enter_opens_the_browser_and_enter_opens_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var registry = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(registry);
        var shell = new MainWindowViewModel(registry.Registry, test.Services);

        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var view = new PaletteView { DataContext = shell.Palette };
            var window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            shell.OpenPalette();
            shell.Palette.Filter = Link;
            test.Time.Advance(PaletteItems.Debounce);
            await shell.Palette.ResultsLoaded;
            window.UpdateLayout();

            var list = view.FindControl<ListBox>("CommandList")!;
            var texts = list.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines is { Count: > 0 } inlines ? inlines.OfType<Run>().Select(r => r.Text) : [t.Text]).Where(t => !string.IsNullOrEmpty(t)).ToList();
            var filter = view.FindControl<TextBox>("FilterBox")!;
            filter.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, null);
            var browser = test.Launcher.Opened.Select(u => u.AbsoluteUri).ToList();
            var closedByShiftEnter = !shell.Palette.IsOpen;

            shell.OpenPalette();
            shell.Palette.Filter = Link;
            window.UpdateLayout();
            filter.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            var beside = shell.SidePane.ActiveTab?.Ref.ToString();
            window.Close();
            return (texts, browser, closedByShiftEnter, beside);
        });

        await Assert.That(seen.texts).Contains("!4760");
        await Assert.That(seen.texts).Contains("Move the deployment guide under docs/operations");
        await Assert.That(seen.texts).Contains("Completed");
        await Assert.That(seen.browser.Single()).IsEqualTo(Link);
        await Assert.That(seen.closedByShiftEnter).IsTrue();
        await Assert.That(seen.beside).IsEqualTo("pullrequest:4760");
    }
}
