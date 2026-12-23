using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Settings;

/// <summary>
/// Settings with a help topic beside it, in the real (headless) window with its keys sent as a keyboard would: a
/// drop-down (the Deployments form's "Deployed with") keeps its own keys (type-ahead "l", F6), while the side pane's keys still work from the page.
/// </summary>
public class SettingsPaneKeysTests
{
    [Test]
    public async Task A_drop_down_on_settings_keeps_l_and_f6_and_the_page_still_goes_beside_with_l()
    {
        var (afterL, afterF6, fromPage) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test);
            window.Show();
            try
            {
                shell.Start(MainWindowViewModel.SettingsPage);
                shell.StartAction("tab:profile");
                shell.StartAction("profile:edit:deployments");
                shell.OpenBeside(new ItemRef("help", "deploy-targets"));
                await shell.WhenIdleAsync();
                shell.Panes.Focus(Pane.Detail);
                Settle();

                var page = window.GetVisualDescendants().OfType<SettingsView>().Single();
                var combo = page.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible); // "Deployed with"
                combo.Focus();
                window.KeyPress(Key.L, RawInputModifiers.None, PhysicalKey.L, "l");
                Settle();
                var l = shell.Panes.Focused;
                window.KeyPress(Key.F6, RawInputModifiers.None, PhysicalKey.F6, null);
                Settle();
                var f6 = shell.Panes.Focused;

                // From the page itself (its frame, not a drop-down) l still goes to the side pane.
                page.FindControl<Control>("PageFrame")!.Focus();
                window.KeyPress(Key.L, RawInputModifiers.None, PhysicalKey.L, "l");
                Settle();
                return (l, f6, shell.Panes.Focused);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(afterL).IsEqualTo(Pane.Detail);
        await Assert.That(afterF6).IsEqualTo(Pane.Detail);
        await Assert.That(fromPage).IsEqualTo(Pane.Side);
    }

    [Test]
    public async Task With_a_topic_beside_settings_the_focus_rules_after_navigation_and_the_palette_hold()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            shell.OpenBeside(new ItemRef("help", "team-profile"));
            await Layouts.SettleAsync(window);

            // A click on the rail: Settings' first control has the focus (as without a tab beside), and l goes beside.
            var button = window.RailButtons().First(b => b.CommandParameter as string == MainWindowViewModel.SettingsPage);
            var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            var first = window.FocusManager?.GetFocusedElement() as Control;
            if (first is null || first is PaneFrame || !InPage(window, first))
            {
                found.Add($"Settings by a click: the focus is on {Keys.Describe(first)}");
                return;
            }

            Keys.Press(window, Key.L, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.Panes.Focused != Pane.Side)
            {
                found.Add($"l from Settings' first control left the focus on {shell.Panes.Focused}");
            }

            // The palette from the side pane: Esc gives the focus back there.
            var inSide = window.FocusManager?.GetFocusedElement() as Control;
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.Panes.Focused != Pane.Side || !ReferenceEquals(window.FocusManager?.GetFocusedElement(), inSide))
            {
                found.Add($"after Esc in the palette from the side pane the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            // The palette from the page's first control: Esc gives the focus back to it.
            first.Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!first.IsFocused)
            {
                found.Add($"after Esc in the palette from the page the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static bool InPage(MainWindow window, Visual element) =>
        window.FindControl<ContentControl>("PageHost") is { } host && element.GetVisualAncestors().Contains(host);

    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }
}
