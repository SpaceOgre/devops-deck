using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// Shift+O and the "Link a folder" dialog in a real (headless) window over the fixtures' clones: Shift+O opens the diff's
/// file and stays a capital O in a text box; the dialog takes the keyboard, the page's keys do nothing behind it, and Esc
/// closes it and gives the focus back. The editor only records.
/// </summary>
public class OpenInEditorKeyTests
{
    [Test]
    public async Task Shift_O_opens_the_diffs_file_and_is_a_letter_in_the_filter_box()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, "select-pull-request:4821", "open-file:src/Export/RetryBudget.cs");
            var page = (PullRequestsViewModel)shell.CurrentPage!;

            var search = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchBox");
            search.Focus();
            Layouts.Settle(window);
            PressShiftO(window);
            var typed = search.Text;
            var fromBox = test.Editor.Opened.Count;

            search.Text = string.Empty;
            await shell.WhenIdleAsync();
            shell.StartAction("select-pull-request:4821");
            shell.StartAction("open-file:src/Export/RetryBudget.cs");
            await shell.WhenIdleAsync();
            Layouts.Settle(window);
            var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditorButton" && b.IsEffectivelyVisible);
            button.Focus(NavigationMethod.Tab);
            shell.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.Detail);
            PressShiftO(window);
            await page.Panel.Detail.EditorStarted.WaitAsync(TimeSpan.FromSeconds(10));
            var opened = test.Editor.Opened.ToList();
            window.Close();
            return (typed, fromBox, opened);
        });

        await Assert.That(seen.typed).IsEqualTo("O");
        await Assert.That(seen.fromBox).IsEqualTo(0);
        await Assert.That(seen.opened.Single()).Contains("orders-api-retry/src/Export/RetryBudget.cs:");
    }

    [Test]
    public async Task A_files_row_has_the_button_on_the_Files_tab_and_not_beside_a_diff()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, "select-pull-request:4821", "tab:files");
            int Shown() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("editor") && b.IsEffectivelyVisible);
            var onTab = Shown();
            shell.StartAction("open-file:src/Export/RetryBudget.cs");
            await shell.WhenIdleAsync();
            Layouts.Settle(window);
            var beside = Shown();
            window.Close();
            return (onTab, beside);
        });

        await Assert.That(seen.onTab).IsGreaterThan(0);
        await Assert.That(seen.beside).IsEqualTo(0);
    }

    [Test]
    public async Task The_dialog_holds_the_keyboard_and_Esc_gives_the_focus_back()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = await OpenAsync(test, "select-pull-request:4817", "open-file:1");
            var detail = ((PullRequestsViewModel)shell.CurrentPage!).Panel.Detail;
            var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditorButton" && b.IsEffectivelyVisible);
            button.Focus(NavigationMethod.Tab);
            shell.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.Detail);

            PressShiftO(window);
            var prompt = test.Services.Checkouts.Prompt;
            await Layouts.UntilAsync(window, () => prompt.IsOpen);

            var open = prompt.IsOpen;
            Layouts.Settle(window);
            var overlay = window.GetVisualDescendants().OfType<LinkFolderOverlay>().Single();
            var inDialog = IsFocused(window, overlay);
            var selected = detail.Selected?.Id;

            // j would move to the next pull request, Ctrl+K open the palette: neither happens behind the dialog.
            Press(window, Key.J, PhysicalKey.J, "j");
            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, null);
            Layouts.Settle(window);
            var after = (detail.Selected?.Id, shell.Palette.IsOpen);

            Press(window, Key.Escape, PhysicalKey.Escape, null);
            await detail.EditorStarted.WaitAsync(TimeSpan.FromSeconds(10));
            Layouts.Settle(window);
            var result = (open, inDialog, selected, after, closed: !prompt.IsOpen, back: button.IsFocused, stillDiff: detail.IsDiffOpen,
                started: test.Editor.Opened.Count);
            window.Close();
            return result;
        });

        await Assert.That(seen.open).IsTrue();
        await Assert.That(seen.inDialog).IsTrue();
        await Assert.That(seen.after.Id).IsEqualTo(seen.selected);
        await Assert.That(seen.after.IsOpen).IsFalse();
        await Assert.That(seen.closed).IsTrue();
        await Assert.That(seen.back).IsTrue();
        await Assert.That(seen.stillDiff).IsTrue();
        await Assert.That(seen.started).IsEqualTo(0);
    }

    private static async Task<(MainWindowViewModel Shell, MainWindow Window)> OpenAsync(TestServices test, params string[] actions)
    {
        var (shell, window) = ShellWindow.Create(test);
        window.Show();
        shell.Start(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();
        foreach (var action in actions)
        {
            shell.StartAction(action);
            await shell.WhenIdleAsync();
        }

        Layouts.Settle(window);
        return (shell, window);
    }

    private static void PressShiftO(Window window)
    {
        window.KeyPress(Key.O, RawInputModifiers.Shift, PhysicalKey.O, "O");
        if (window.FocusManager?.GetFocusedElement() is TextBox)
        {
            window.KeyTextInput("O");
        }

        window.KeyRelease(Key.O, RawInputModifiers.Shift, PhysicalKey.O, "O");
        Layouts.Settle(window);
    }

    private static void Press(Window window, Key key, PhysicalKey physical, string? symbol)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, symbol);
        window.KeyRelease(key, RawInputModifiers.None, physical, symbol);
        Layouts.Settle(window);
    }

    private static bool IsFocused(Window window, Visual container) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, container) || focused.GetVisualAncestors().Contains(container));
}
