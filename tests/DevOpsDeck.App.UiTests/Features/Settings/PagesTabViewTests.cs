using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Settings;

/// <summary>Settings › Pages in the real (headless) window: it fits at 1000 px, the keyboard reaches and keeps its rows.</summary>
public class PagesTabViewTests
{
    [Test]
    public async Task The_tab_fits_at_1000_px_and_tab_reaches_every_control()
    {
        var (clipped, rows, missed) = await InPages((window, view) =>
        {
            var clipped = view.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c is TextBlock or Switch or Button or ComboBox)
                .Where(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X > window.ClientSize.Width)
                .Select(c => c.GetType().Name)
                .ToList();
            var rows = view.GetVisualDescendants().OfType<ReorderRow>().Count();

            var wanted = view.GetVisualDescendants().OfType<Control>()
                .Where(c => c is Switch or Button or ComboBox && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable)
                .ToHashSet();
            wanted.First(c => c is Switch).Focus();
            var reached = new HashSet<Control>();
            for (var i = 0; i < 200; i++)
            {
                if (window.FocusManager?.GetFocusedElement() is Control focused)
                {
                    reached.Add(focused);
                }

                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                Layouts.SettleWithRenderTick();
            }

            return Task.FromResult((clipped, rows, wanted.Count(c => !reached.Contains(c))));
        });

        await Assert.That(clipped).IsEmpty();
        await Assert.That(rows).IsEqualTo(12); // eight pages and four blocks
        await Assert.That(missed).IsEqualTo(0);
    }

    [Test]
    public async Task Moving_a_row_keeps_the_focus_on_its_button_and_at_the_end_on_its_other_button()
    {
        var steps = await InPages((window, view) =>
        {
            var steps = new List<string>();
            Button ButtonOf(string key, int index) => view.GetVisualDescendants().OfType<ReorderRow>()
                .First(r => ((PlaceRow)r.DataContext!).Key == key)
                .GetVisualDescendants().OfType<Button>().Where(b => b is not Switch).ElementAt(index);
            void Press(Key key, PhysicalKey physical)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, null);
                window.KeyRelease(key, RawInputModifiers.None, physical, null);
                Layouts.SettleWithRenderTick();
            }

            void Note()
            {
                var focused = window.FocusManager?.GetFocusedElement() as Button;
                var row = focused?.FindAncestorOfType<ReorderRow>()?.DataContext as PlaceRow;
                var which = row is null ? "?" : ReferenceEquals(focused, ButtonOf(row.Key, 0)) ? "up" : "down";
                var at = ((PagesViewModel)view.DataContext!).Pages.ToList().FindIndex(r => r == row);
                steps.Add($"{row?.Key} {which} {at}");
            }

            ButtonOf("pipelines", 1).Focus(NavigationMethod.Tab);
            Press(Key.Enter, PhysicalKey.Enter);
            Note();
            Press(Key.Enter, PhysicalKey.Enter);
            Note();
            ButtonOf("sprints", 0).Focus(NavigationMethod.Tab);
            Press(Key.Enter, PhysicalKey.Enter);
            Note();
            ButtonOf("pullrequests", 0).Focus(NavigationMethod.Tab);
            Press(Key.Enter, PhysicalKey.Enter);
            Note();
            return Task.FromResult(steps);
        });

        // Pipelines goes past one page and keeps Down, then to the last place, where Down is off: Up of the same row. Pull requests goes to the first.
        await Assert.That(steps).IsEquivalentTo(
            ["pipelines down 6", "pipelines up 7", "sprints up 2", "pullrequests down 0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Home_lays_its_blocks_out_in_the_users_order_and_leaves_out_the_ones_that_are_off()
    {
        var blocks = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Settings.Update(s => s with
            {
                Pages = new PageLayoutSettings(Blocks: ["workitems", "runs", "pullrequests", "approvals"], BlocksOff: ["runs"]),
            });
            var (window, shell) = Window(test);
            try
            {
                shell.Start();
                await shell.WhenIdleAsync();
                await test.Sync.WhenSettledAsync();
                Layouts.SettleWithRenderTick();
                var view = window.GetVisualDescendants().OfType<MyWorkView>().Single();
                var panel = view.FindControl<StackPanel>("Blocks")!;
                return panel.Children.Where(c => c.Name?.EndsWith("Block", StringComparison.Ordinal) == true && c.IsEffectivelyVisible)
                    .Select(c => c.Name!).ToList();
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(blocks).IsEquivalentTo(
            ["WorkItemsBlock", "PullRequestsBlock", "ApprovalsBlock"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static Task<T> InPages<T>(Func<MainWindow, PagesTabView, Task<T>> check) => HeadlessApp.RunAsync(async () =>
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var (window, shell) = Window(test);
        try
        {
            shell.Start(MainWindowViewModel.SettingsPage);
            shell.StartAction("tab:pages");
            await shell.WhenIdleAsync();
            Layouts.SettleWithRenderTick();
            return await check(window, window.GetVisualDescendants().OfType<PagesTabView>().Single());
        }
        finally
        {
            window.Close();
        }
    });

    private static (MainWindow Window, MainWindowViewModel Shell) Window(TestServices test)
    {
        var (shell, window) = ShellWindow.Create(test, 1000);
        window.Show();
        return (window, shell);
    }
}
