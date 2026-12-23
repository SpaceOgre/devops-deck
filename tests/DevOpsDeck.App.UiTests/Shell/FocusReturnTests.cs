using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.SidePane;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// Where the keyboard focus goes around navigation, the palette and a dialog, in the real window (headless): after a
/// dialog the palette started (confirmed or cancelled) the page's keys work; Esc in the palette gives the focus back to
/// the text box it came from (a filter box, Settings › Team profile's code box); a click on the rail shows no focus ring and
/// Enter on it does; a page the app shows by itself (a setting took the page away) leaves the focus on the rail; a page
/// without panes keeps a defined focus after the palette; a held Enter on the rail does not repeat into the page; and the
/// keys work on a first page still loading, then once its rows arrive.
/// </summary>
public class FocusReturnTests
{
    private static readonly string[] _profileJson = ["tab:profile", "profile:json"];

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task After_a_dialog_the_palette_started_the_page_keys_work(bool confirm)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.Current = shell.Palette.Rows.OfType<PaletteEntry>().First(e => e.Command.Title.EndsWith(": approve", StringComparison.Ordinal));
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!shell.Services.Actions.IsConfirming)
            {
                found.Add("the palette's approve opened no dialog");
                return;
            }

            Keys.Press(window, confirm ? Key.Enter : Key.Escape, RawInputModifiers.None);
            await shell.Services.Actions.LastRun;
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (shell.Services.Actions.IsConfirming)
            {
                found.Add("the dialog is still open");
                return;
            }

            NavigationKeysTests.CheckKeys(window, shell, confirm ? "after Confirm" : "after Cancel", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Esc_in_the_palette_gives_the_focus_back_to_the_filter_box()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.Name == "SearchBox");
            await PaletteRoundTrip(window, box, "the filter box", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_enter_on_a_row_that_opens_a_level_does_not_run_a_row_of_that_level()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.Current = shell.Palette.Rows.OfType<PaletteEntry>().Single(e => e.Label == PaletteLayout.AllCommandsTitle);

            await HoldEnter(window, shell);

            if (!shell.Palette.IsOpen || shell.Palette.Level?.Name != PaletteLayout.AllCommandsName || shell.Services.Actions.IsConfirming)
            {
                found.Add($"after a held Enter: open {shell.Palette.IsOpen}, level {shell.Palette.Level?.Name}, dialog {shell.Services.Actions.IsConfirming}");
            }

            // A key-up the window never saw: a press after a pause is a new one all the same.
            test.Time.Advance(TimeSpan.FromSeconds(2));
            shell.Palette.Current = shell.Palette.Rows.OfType<PaletteEntry>().First(e => e.Command.Title.EndsWith("Show comments", StringComparison.OrdinalIgnoreCase));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Layouts.SettleAsync(window);
            if (shell.Palette.IsOpen)
            {
                found.Add("Enter pressed again after a pause ran nothing");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_enter_that_closed_the_palette_reaches_neither_the_page_nor_a_dialog()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            // The rail's button has the focus: a repeat that reached it would go to Pull requests.
            window.RailButtons().First(b => b.CommandParameter as string == PullRequestsFeature.PageKey).Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.Filter = "theme: light";
            await HoldEnter(window, shell);
            if (shell.Palette.IsOpen || shell.CurrentPageKey != MainWindowViewModel.HomePage)
            {
                found.Add($"after a held Enter on a command: open {shell.Palette.IsOpen}, on {shell.CurrentPageKey}");
            }

            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.Current = shell.Palette.Rows.OfType<PaletteEntry>().First(e => e.Command.Title.EndsWith(": approve", StringComparison.Ordinal));
            await HoldEnter(window, shell);
            if (!shell.Services.Actions.IsConfirming)
            {
                found.Add("a held Enter confirmed the dialog its first press opened");
            }

            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        });

        await Assert.That(problems).IsEmpty();
    }

    // Enter pressed and held: the key's repeats arrive as key downs with no key up between them.
    private static async Task HoldEnter(MainWindow window, MainWindowViewModel shell)
    {
        for (var i = 0; i < 4; i++)
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
        }
    }

    [Test]
    public async Task Esc_from_a_second_level_of_the_palette_gives_the_focus_back_once_it_closes()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.Name == "SearchBox");
            box.Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            shell.Palette.OpenLevel("all");
            await Layouts.SettleAsync(window);

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!shell.Palette.IsOpen || shell.Palette.Level is not null)
            {
                found.Add("the first Esc did not go back to the first level");
            }

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.Palette.IsOpen || !box.IsFocused)
            {
                found.Add($"after the second Esc the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Esc_in_the_palette_gives_the_focus_back_to_the_profile_code_box()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            foreach (var action in _profileJson)
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var code = window.GetVisualDescendants().OfType<CodeBox>().First(c => c.IsEffectivelyVisible)
                .GetVisualDescendants().OfType<TextBox>().First();
            await PaletteRoundTrip(window, code, "the profile's code box", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_click_on_the_rail_shows_no_focus_ring_and_enter_on_it_does()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            await Click(window, PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (window.FocusManager?.GetFocusedElement() is not Control clicked || clicked.FindAncestorOfType<PaneFrame>(includeSelf: true) is null)
            {
                found.Add($"after the click the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
            else if (clicked.Classes.Contains(":focus-visible"))
            {
                found.Add($"after the click {Keys.Describe(clicked)} shows a focus ring");
            }

            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            window.RailButtons().First(b => b.CommandParameter as string == PullRequestsFeature.PageKey).Focus(NavigationMethod.Tab);
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (window.FocusManager?.GetFocusedElement() is not Control keyed || !keyed.Classes.Contains(":focus-visible"))
            {
                found.Add($"after Enter on the rail the focus ring is not shown on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(MainWindowViewModel.SettingsPage)]
    [Arguments(MainWindowViewModel.HomePage)]
    [Arguments(PullRequestsFeature.PageKey)]
    public async Task A_page_shown_at_start_has_the_focus_without_a_ring_until_tab(string page)
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var focused = window.FocusManager?.GetFocusedElement() as Control;
                if (focused is null || !focused.GetVisualAncestors().Contains(window.PageHost))
                {
                    found.Add($"at start the focus is on {Keys.Describe(focused)}, not in the page");
                }
                else if (focused.Classes.Contains(":focus-visible"))
                {
                    found.Add($"at start {Keys.Describe(focused)} shows a focus ring");
                }

                Keys.Press(window, Key.Tab, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Control tabbed || !tabbed.Classes.Contains(":focus-visible"))
                {
                    found.Add($"after Tab no focus ring on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }
                else if (ClippedRing(window, tabbed) is { } clipper)
                {
                    found.Add($"after Tab the focus ring of {Keys.Describe(tabbed)} is clipped by {Keys.Describe(clipper)}");
                }
            },
            startPage: page);

        await Assert.That(problems).IsEmpty();
    }

    // A keyboard user's first key after start: the focus given without a ring shows it once a key the page handles arrives
    // (j, the arrows, Enter on the list; Tab already did), not only after Tab. A key the page does not handle shows none.
    [Test]
    [Arguments(PullRequestsFeature.PageKey, Key.J)]
    [Arguments(PullRequestsFeature.PageKey, Key.Down)]
    [Arguments(PullRequestsFeature.PageKey, Key.K)]
    [Arguments(PullRequestsFeature.PageKey, Key.Enter)]
    [Arguments(PullRequestsFeature.PageKey, Key.L)]
    [Arguments(MainWindowViewModel.HomePage, Key.J)]
    [Arguments(MainWindowViewModel.SettingsPage, Key.Down)]
    public async Task The_first_key_the_page_handles_after_start_shows_the_ring(string page, Key key)
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is Control before && before.Classes.Contains(":focus-visible"))
                {
                    found.Add($"at start {Keys.Describe(before)} shows a ring");
                }

                Keys.Press(window, Key.F24, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is Control unhandled && unhandled.Classes.Contains(":focus-visible"))
                {
                    found.Add($"a key nothing handles showed the ring on {Keys.Describe(unhandled)}");
                }

                Keys.Press(window, key, RawInputModifiers.None);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Control after || !after.Classes.Contains(":focus-visible"))
                {
                    found.Add($"after {key} no ring on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }
            },
            startPage: page);

        await Assert.That(problems).IsEmpty();
    }

    // A click, then work in another app (the window loses and gets back the activation, no input it sees), then the rail is
    // built again: the click is no longer the last input, so the rail's button gets the focus with its ring.
    [Test]
    public async Task A_click_before_working_in_another_app_does_not_hide_the_ring_after_a_rebuild()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                // A press on the Sprints button released off it: the button has the focus (from a click: no ring) and nothing
                // is navigated.
                var sprints = window.RailButtons().First(b => b.CommandParameter as string == "sprints");
                var centre = sprints.TranslatePoint(new Point(sprints.Bounds.Width / 2, sprints.Bounds.Height / 2), window)!.Value;
                window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(new Point(window.Bounds.Width / 2, window.Bounds.Height / 2), MouseButton.Left, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Button { CommandParameter: "sprints" } pressed || pressed.Classes.Contains(":focus-visible"))
                {
                    found.Add($"after a press on the rail's Sprints button the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, with or without a ring");
                    return;
                }

                // What the window's Deactivated runs (the headless platform cannot take the activation away).
                window.InputWentElsewhere();
                test.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = false } });
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Button { CommandParameter: "sprints" } button)
                {
                    found.Add($"after the rebuild the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }
                else if (!button.Classes.Contains(":focus-visible"))
                {
                    found.Add("after the rebuild the rail's Sprints button has the focus without its ring: the click before the other app still counted");
                }
            });

        await Assert.That(problems).IsEmpty();
    }

    // Where TabBar clipped its tabs' rings: the first tab of each tab bar (flush with its bar's left edge, where a pane's
    // own clip would cut too), at the window's default width and then at its minimum.
    [Test]
    [Arguments("settings")]
    [Arguments("pullrequest")]
    [Arguments("side")]
    public async Task The_first_tab_of_a_tab_bar_shows_its_whole_ring(string place)
    {
        var tried = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                shell.NavigateTo(place == "settings" ? MainWindowViewModel.SettingsPage : PullRequestsFeature.PageKey);
                if (place != "settings")
                {
                    shell.StartAction("select-pull-request:4821");
                }

                if (place == "side")
                {
                    shell.StartAction("open-beside:workitem:4150");
                }

                await shell.WhenIdleAsync();
                if (shell.SidePane.ActiveTab is { } open)
                {
                    await open.WhenIdleAsync();
                }

                foreach (var width in new[] { window.Width, LayoutWidths.Token("Size.Window.MinWidth") })
                {
                    tried++;
                    window.Width = width;
                    // Each width starts as a window opened at it: from the page's list, or in the side pane just opened.
                    shell.Panes.Focus(Pane.List);
                    await Layouts.SettleAsync(window);
                    if (place == "side")
                    {
                        shell.Panes.Focus(Pane.Side);
                    }

                    await Layouts.SettleAsync(window);
                    var shown = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
                    Control? first = place switch
                    {
                        "settings" => shown.OfType<TabBarItem>().FirstOrDefault(t => t.GetVisualAncestors().Contains(window.PageHost)),
                        "pullrequest" => shown.OfType<TabBarItem>().FirstOrDefault(t => t.FindAncestorOfType<PaneFrame>() is { Name: "DetailFrame" }),
                        _ => shown.OfType<ItemTab>().FirstOrDefault(t => t.FindAncestorOfType<SidePaneView>() is not null),
                    };
                    if (first is null)
                    {
                        found.Add($"no first tab shown for {place} at {window.Bounds.Width} px");
                        continue;
                    }

                    // The side pane passes a tab's focus to its pane frame in a narrow window (the tab of the list's selection
                    // there): then that frame's ring is checked.
                    first.Focus(NavigationMethod.Tab);
                    await Layouts.SettleAsync(window);
                    var ringed = window.FocusManager?.GetFocusedElement() as Control;
                    if (ringed is not null && !ReferenceEquals(ringed, first) && !first.GetVisualAncestors().Contains(ringed))
                    {
                        found.Add($"focusing {Keys.Describe(first)} put the focus on {Keys.Describe(ringed)}, outside it");
                    }
                    else if (ringed is null || !ringed.Classes.Contains(":focus-visible"))
                    {
                        found.Add($"{Keys.Describe(first)} shows no ring after the keyboard focus, which is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }
                    else if (ClippedRing(window, ringed) is { } clipper)
                    {
                        found.Add($"the ring of {Keys.Describe(ringed)} at {window.Bounds.Width} px is clipped by {Keys.Describe(clipper)}");
                    }
                }
            });

        await Assert.That(problems).IsEmpty();
        await Assert.That(tried).IsEqualTo(2);
    }

    // The ancestor that clips the element's focus ring (its PART_FocusRing, which stands outside the element), or the window
    // when the ring is drawn past its edge, else null.
    private static Visual? ClippedRing(Window window, Control element)
    {
        var ring = element.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_FocusRing" && b.IsVisible);
        if (ring is null || ring.TranslatePoint(default, window) is not { } at)
        {
            return null;
        }

        var bounds = new Rect(at, ring.Bounds.Size);
        return ring.GetVisualAncestors().TakeWhile(a => a != window).FirstOrDefault(a =>
            a.ClipToBounds && a.TranslatePoint(default, window) is { } origin && !new Rect(origin, a.Bounds.Size).Contains(bounds))
            ?? (new Rect(window.Bounds.Size).Contains(bounds) ? null : window);
    }

    [Test]
    public async Task A_page_the_app_shows_by_itself_leaves_the_focus_on_the_rail()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                await Click(window, MergeQueueFeature.PageKey);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);

                // Walking the rail with the keys, when a setting takes the shown page away (home is shown instead) and
                // the rail is built again without it.
                window.RailButtons().First(b => b.CommandParameter as string == "sprints").Focus(NavigationMethod.Tab);
                await Layouts.SettleAsync(window);
                test.Services.Settings.Update(s => s with { MergeQueue = s.MergeQueueOptions with { ShowPage = false } });
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                if (shell.CurrentPageKey != MainWindowViewModel.HomePage)
                {
                    found.Add($"{shell.CurrentPageKey} shown, not home");
                }

                if (window.FocusManager?.GetFocusedElement() is not Button { CommandParameter: "sprints" })
                {
                    found.Add($"the focus moved from the rail's Sprints button to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }
            });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_page_without_panes_keeps_a_defined_focus_after_the_palette()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await Click(window, MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            var first = window.FocusManager?.GetFocusedElement() as Control;
            if (first is null || first.FindAncestorOfType<ContentControl>() is not { Name: "PageHost" } && !IsInPage(window, first))
            {
                found.Add($"Settings by a click: the focus is on {Keys.Describe(first)}");
                return;
            }

            await PaletteRoundTrip(window, first, "Settings' first control", found);

            // Nothing in the window had the focus (the window itself) when the palette opened: the page's first control takes it.
            window.Focus();
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            var after = window.FocusManager?.GetFocusedElement() as Control;
            if (after is null || !after.IsEffectivelyVisible || !IsInPage(window, after))
            {
                found.Add($"after Esc from no focus the focus is on {Keys.Describe(after)}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_held_enter_on_the_rail_does_not_repeat_into_the_page()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            window.RailButtons().First(b => b.CommandParameter as string == PullRequestsFeature.PageKey).Focus(NavigationMethod.Tab);

            // The key's repeats arrive as key downs with no key up between them.
            for (var i = 0; i < 4; i++)
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            if (shell.CurrentPageKey != PullRequestsFeature.PageKey || shell.Panes.Focused != Pane.List)
            {
                found.Add($"after a held Enter: {shell.CurrentPageKey}, the focus on {shell.Panes.Focused}");
            }

            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.Panes.Focused != Pane.Detail)
            {
                found.Add($"Enter pressed again after the release left the focus on {shell.Panes.Focused}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_keys_work_on_a_first_page_still_loading_and_once_its_rows_arrive()
    {
        var release = new TaskCompletionSource();
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var page = (IPanePage)shell.CurrentPage!;
                var focused = window.FocusManager?.GetFocusedElement() as Visual;
                if (page.SubjectName is not null)
                {
                    found.Add($"a row is selected before the rows arrived: {page.SubjectName}");
                }

                if (focused?.FindAncestorOfType<PaneFrame>(includeSelf: true) is not { IsActive: true })
                {
                    found.Add($"while loading the focus is on {Keys.Describe(focused)}");
                }

                Keys.Press(window, Key.B, RawInputModifiers.Control);
                var hidden = shell.Panes.IsListHidden;
                Keys.Press(window, Key.B, RawInputModifiers.Control);
                if (!hidden || shell.Panes.IsListHidden)
                {
                    found.Add("while loading Ctrl+B did not hide and show the list");
                }

                shell.Panes.Focus(Pane.List);
                release.SetResult();
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                NavigationKeysTests.CheckKeys(window, shell, "once the rows arrived", found);
            },
            fixtures => fixtures.Capture.Hold = _ => release.Task,
            waitIdle: false,
            startPage: PullRequestsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }

    // Ctrl+K with the focus on target, then Esc: the focus is back on target.
    private static async Task PaletteRoundTrip(MainWindow window, InputElement target, string name, List<string> found)
    {
        target.Focus(NavigationMethod.Tab);
        await Layouts.SettleAsync(window);
        window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
        await Layouts.SettleAsync(window);
        if (target.IsFocused)
        {
            found.Add($"the palette did not take the focus from {name}");
        }

        Keys.Press(window, Key.Escape, RawInputModifiers.None);
        await Layouts.SettleAsync(window);
        if (!target.IsFocused)
        {
            found.Add($"after Esc in the palette the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}, not {name}");
        }
    }

    private static async Task Click(MainWindow window, string pageKey)
    {
        var button = window.RailButtons().First(b => b.CommandParameter as string == pageKey);
        var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
        await Layouts.SettleAsync(window);
    }

    private static bool IsInPage(MainWindow window, Visual element) =>
        window.FindControl<ContentControl>("PageHost") is { } host && element.GetVisualAncestors().Contains(host);
}
