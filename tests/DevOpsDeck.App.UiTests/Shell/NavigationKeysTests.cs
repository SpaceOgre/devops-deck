using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// The page's keys right after it is reached, in the real window (headless, with the app's styles): by a click on its
/// rail button, by "Go to" in the palette, and by the keyboard on the rail (a focused button and Enter), from Settings
/// and from the page itself. The list pane has the keyboard focus as on the first show, and the router's keys work at once:
/// Ctrl+B hides and shows the list, F6 and h move the pane focus, j and k move the selection. The rail stays reachable
/// with Shift+Tab and is walked with Up and Down. Before the fix the click left the keyboard focus on the rail button and
/// the first show left it nowhere, so no key reached the page's router.
/// </summary>
public class NavigationKeysTests
{
    private static readonly string[] _pages = [MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, MergeQueueFeature.PageKey, "sprints", "releases", "pipelines", "deployments", "wiki"];

    public enum Route
    {
        RailClick,
        Palette,
        Keyboard,
    }

    public static IEnumerable<string> Pages() => _pages;

    // The three routes one after the other in one window: each starts from Settings, a page without panes.
    [Test]
    [MethodDataSource(nameof(Pages))]
    public async Task The_router_keys_work_right_after_navigating(string pageKey)
    {
        var tried = 0;
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            // From a page without panes, then again to the page already shown.
            foreach (var (route, from) in Enum.GetValues<Route>().SelectMany(route => new[] { (route, MainWindowViewModel.SettingsPage), (route, pageKey) }))
            {
                tried++;
                shell.NavigateTo(from);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (from == pageKey)
                {
                    // Something outside the page holds the keyboard focus, as after a click on the rail.
                    window.RailButtons()[0].Focus(NavigationMethod.Pointer);
                    await Layouts.SettleAsync(window);
                }

                await Navigate(window, shell, pageKey, route);
                var at = $"{pageKey} by {route} from {from}";
                if (shell.CurrentPageKey != pageKey)
                {
                    found.Add($"{at}: {shell.CurrentPageKey} shown");
                    continue;
                }

                CheckKeys(window, shell, at, found);
            }
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(tried).IsEqualTo(6); // 3 routes, each from 2 pages
    }

    [Test]
    public async Task The_first_show_gives_the_list_the_keyboard_focus()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await Task.CompletedTask;
            CheckKeys(window, shell, "first show of home", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_rail_is_reached_with_shift_tab_walked_with_up_and_down_and_enter_opens_the_page_with_its_keys()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var reached = false;
            for (var i = 0; i < 80 && !reached; i++)
            {
                window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
                await Layouts.SettleAsync(window);
                reached = window.RailButtons().Any(b => b.IsFocused);
            }

            if (!reached)
            {
                found.Add("Shift+Tab never reached the rail");
                return;
            }

            var buttons = window.RailButtons();
            buttons[0].Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            await Layouts.SettleAsync(window);
            if (!buttons[1].IsFocused)
            {
                found.Add("Down did not move to the rail's second button");
            }

            window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
            await Layouts.SettleAsync(window);
            if (!buttons[^1].IsFocused)
            {
                found.Add("End did not move to the rail's last button");
            }

            window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            await Layouts.SettleAsync(window);
            if (AutomationProperties.GetName(buttons[1]) != "Pull requests" || !buttons[1].IsFocused)
            {
                found.Add($"Home, Down, Up, Down is not on Pull requests ({AutomationProperties.GetName(buttons[1])})");
            }

            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (shell.CurrentPageKey != PullRequestsFeature.PageKey)
            {
                found.Add($"Enter on the rail showed {shell.CurrentPageKey}");
            }

            CheckKeys(window, shell, "Pull requests by Enter on the rail", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_keys_work_after_a_palette_command_and_after_esc_in_the_palette()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.Filter = "View: hide the list";
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!shell.Panes.IsListHidden || shell.Palette.IsOpen)
            {
                found.Add($"the palette's command did not hide the list ({string.Join(", ", shell.Palette.Items.Take(3).Select(c => c.Title))})");
            }

            Keys.Press(window, Key.B, RawInputModifiers.Control);
            if (shell.Panes.IsListHidden)
            {
                found.Add($"Ctrl+B after the palette's command did nothing; the keyboard focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            shell.Panes.Focus(Pane.List);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (shell.Palette.IsOpen)
            {
                found.Add("Esc did not close the palette");
            }

            CheckKeys(window, shell, "after Esc in the palette", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_text_box_or_a_dialog_keeps_the_focus_when_the_page_is_shown_again()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.Name == "SearchBox");
            box.Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);

            // The page asked for again while typing in its filter box (a "Go to" from elsewhere would close the palette first).
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await Layouts.SettleAsync(window);
            if (!box.IsFocused)
            {
                found.Add($"the filter box lost the focus to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            // A confirm dialog open over the page keeps its focus.
            shell.StartAction("approve");
            await Layouts.UntilAsync(window, () => window.GetVisualDescendants().OfType<ConfirmDialog>().Any(d => d.IsEffectivelyVisible), "the vote is asked about");
            await Layouts.SettleAsync(window);
            var dialogFocus = window.FocusManager?.GetFocusedElement() as Visual;
            if (dialogFocus?.FindAncestorOfType<ConfirmDialog>() is null)
            {
                found.Add($"no dialog has the focus: {Keys.Describe(dialogFocus)}");
                return;
            }

            shell.NavigateTo(PullRequestsFeature.PageKey);
            await Layouts.SettleAsync(window);
            if (!ReferenceEquals(window.FocusManager?.GetFocusedElement(), dialogFocus))
            {
                found.Add($"the dialog lost the focus to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
        });

        await Assert.That(problems).IsEmpty();
    }

    // The keyboard focus in the page's list pane, then the keys: Ctrl+B twice, F6 to the detail pane, h back, j and k.
    internal static void CheckKeys(MainWindow window, MainWindowViewModel shell, string at, List<string> found)
    {
        var focused = window.FocusManager?.GetFocusedElement() as Visual;
        var page = (IPanePage)shell.CurrentPage!;
        if (page.Panes.Focused != Pane.List || focused?.FindAncestorOfType<PaneFrame>(includeSelf: true) is not { } frame || frame.IsActive != true)
        {
            found.Add($"{at}: the keyboard focus is on {Keys.Describe(focused)}, pane {page.Panes.Focused}");
            return;
        }

        Keys.Press(window, Key.B, RawInputModifiers.Control);
        if (!shell.Panes.IsListHidden)
        {
            found.Add($"{at}: Ctrl+B did not hide the list");
        }

        // Hiding the focused list gave the detail pane the focus; showing it again moves nothing.
        Keys.Press(window, Key.B, RawInputModifiers.Control);
        if (shell.Panes.IsListHidden || shell.Panes.Focused != Pane.Detail)
        {
            found.Add($"{at}: Ctrl+B again: list hidden {shell.Panes.IsListHidden}, focus on {shell.Panes.Focused}");
        }

        Keys.Press(window, Key.F6, RawInputModifiers.None);
        if (shell.Panes.Focused != Pane.List)
        {
            found.Add($"{at}: F6 from the detail pane left the focus on {shell.Panes.Focused}");
        }

        Keys.Press(window, Key.F6, RawInputModifiers.None);
        if (shell.Panes.Focused != Pane.Detail)
        {
            found.Add($"{at}: F6 from the list left the focus on {shell.Panes.Focused}");
        }

        Keys.Press(window, Key.H, RawInputModifiers.None);
        if (shell.Panes.Focused != Pane.List)
        {
            found.Add($"{at}: h left the focus on {shell.Panes.Focused}");
        }

        var first = page.SubjectName;
        Keys.Press(window, Key.J, RawInputModifiers.None);
        var second = page.SubjectName;
        Keys.Press(window, Key.K, RawInputModifiers.None);
        if (first is null || second == first || page.SubjectName != first)
        {
            found.Add($"{at}: j and k went {first} → {second} → {page.SubjectName}");
        }
    }

    private static async Task Navigate(MainWindow window, MainWindowViewModel shell, string pageKey, Route route)
    {
        var button = window.RailButtons().First(b => b.CommandParameter as string == pageKey);
        switch (route)
        {
            case Route.RailClick:
                var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
                break;
            case Route.Palette:
                window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
                await Layouts.SettleAsync(window);
                shell.Palette.Filter = "Go to " + AutomationProperties.GetName(button);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                break;
            case Route.Keyboard:
                button.Focus(NavigationMethod.Tab);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                break;
        }

        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
    }

    // Only ConfirmDialogPlainWordsTests still calls these two; every other class uses ShellWindow and Layouts.
    internal static Task<List<string>> InWindow(Func<MainWindow, MainWindowViewModel, List<string>, Task> body) => ShellWindow.RunAsync(body);

    internal static Task Settle(Window window) => Layouts.SettleAsync(window);
}
