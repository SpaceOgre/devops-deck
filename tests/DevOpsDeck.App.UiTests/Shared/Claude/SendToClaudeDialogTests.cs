using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Claude;

/// <summary>The "Send to Claude" dialog in the window: its keys, and that it fits. The launcher only records.</summary>
public class SendToClaudeDialogTests
{
    [Test]
    [Arguments(900d)]
    [Arguments(0d)]
    public async Task A_plain_Enter_is_a_new_line_Ctrl_Enter_opens_Esc_cancels_and_the_buttons_stay_in_the_window(double height)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            window.Height = height > 0 ? height : LayoutWidths.Token("Size.Window.MinHeight");
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            async Task<SendToClaudeViewModel> OpenAsync()
            {
                shell.StartAction("send-to-claude");
                var opened = shell.Services.Claude.Current!;
                await opened.Ready;
                await Layouts.SettleAsync(window);
                return opened;
            }

            var dialog = await OpenAsync();
            var overlay = window.GetVisualDescendants().OfType<SendToClaudeOverlay>().Single();
            var box = overlay.GetVisualDescendants().OfType<TextBox>().First();
            if (!box.IsFocused)
            {
                found.Add("the prompt box does not have the focus");
            }

            foreach (var button in overlay.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is "Copy" or "Cancel" or "Open in Claude"))
            {
                var top = button.TranslatePoint(default, window)?.Y ?? double.NaN;
                if (!(top >= 0 && top + button.Bounds.Height <= window.ClientSize.Height))
                {
                    found.Add($"{button.Content} spans {top:0}–{top + button.Bounds.Height:0} in a window of {window.ClientSize.Height:0}");
                }
            }

            var editor = (ConsoleEditorLauncher)shell.Services.Checkouts.Editor;
            var lines = dialog.Text.Split('\n').Length;
            box.CaretIndex = 0;
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Layouts.SettleAsync(window);
            if (dialog.Text.Split('\n').Length != lines + 1 || !shell.Services.Claude.IsOpen || editor.Opened.Count != 0)
            {
                found.Add("a plain Enter did not only add a line");
            }

            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await Layouts.UntilAsync(window, () => dialog.IsOpened);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await Layouts.SettleAsync(window);
            if (!shell.Services.Claude.IsOpen || editor.Opened.Count != 1)
            {
                found.Add($"Ctrl+Enter opened {editor.Opened.Count} links, and the dialog is {(shell.Services.Claude.IsOpen ? "open" : "closed")}");
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (shell.Services.Claude.IsOpen)
            {
                found.Add("Esc did not close after an open");
            }

            // Open pressed itself: it is hidden with the focus on it, and the keys still work.
            dialog = await OpenAsync();
            Press(window, overlay, "Open in Claude");
            await Layouts.UntilAsync(window, () => dialog.IsOpened);
            await Layouts.SettleAsync(window);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (shell.Services.Claude.IsOpen || editor.Opened.Count != 2)
            {
                found.Add("Esc did not close after the Open button");
            }

            await OpenAsync();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (shell.Services.Claude.IsOpen || editor.Opened.Count != 2)
            {
                found.Add("Esc did not cancel");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(900d)]
    [Arguments(0d)]
    public async Task A_cut_prompt_shows_the_file_as_it_is_and_Esc_goes_back_first(double height)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            window.Height = height > 0 ? height : LayoutWidths.Token("Size.Window.MinHeight");
            window.Width = LayoutWidths.Token("Size.Window.MinWidth");
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            shell.Services.Settings.Update(s => s with { Claude = s.ClaudeOptions with { Route = ClaudeRoute.Terminal } });
            shell.StartAction("send-to-claude");
            var dialog = shell.Services.Claude.Current!;
            await dialog.Ready;
            await Layouts.SettleAsync(window);
            var overlay = window.GetVisualDescendants().OfType<SendToClaudeOverlay>().Single();

            void Fits(string view)
            {
                foreach (var part in overlay.GetVisualDescendants().OfType<Control>().Where(b => b.IsEffectivelyVisible && b is Button { Content: string } or CheckBox or TextBox))
                {
                    var top = part.TranslatePoint(default, window)?.Y ?? double.NaN;
                    if (!(top >= 0 && top + part.Bounds.Height <= window.ClientSize.Height) || part.Bounds.Height < 20)
                    {
                        found.Add($"{view}: {part.GetType().Name} {(part as Button)?.Content} spans {top:0}–{top + part.Bounds.Height:0} in a window of {window.ClientSize.Height:0}");
                    }
                }
            }

            Fits("prompt");
            Press(window, overlay, "Everything Claude will read");
            await Layouts.SettleAsync(window);
            Fits("file");
            var shown = overlay.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible);
            if (!shown.IsReadOnly || shown.Text != dialog.FileText)
            {
                found.Add("the second view does not show the file");
            }

            if (!shown.IsFocused)
            {
                found.Add("the file box does not have the focus");
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (dialog.IsFileShown || !shell.Services.Claude.IsOpen)
            {
                found.Add("Esc did not go back to the prompt");
            }

            if (!overlay.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible).IsFocused)
            {
                found.Add("the prompt box does not have the focus again");
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Layouts.SettleAsync(window);
            if (shell.Services.Claude.IsOpen)
            {
                found.Add("a second Esc did not cancel");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task In_the_lowest_window_a_failed_open_keeps_the_buttons_and_the_details_scroll(bool file)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            window.Height = LayoutWidths.Token("Size.Window.MinHeight");
            window.Width = LayoutWidths.Token("Size.Window.MinWidth");
            shell.NavigateTo(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            shell.Services.Settings.Update(s => s with { Claude = s.ClaudeOptions with { Route = ClaudeRoute.Terminal } });
            var editor = (ConsoleEditorLauncher)shell.Services.Checkouts.Editor;
            editor.ClaudeAnswer = () => Task.FromResult(false);
            shell.StartAction("send-to-claude");
            var dialog = shell.Services.Claude.Current!;
            await dialog.Ready;
            await Layouts.SettleAsync(window);
            var overlay = window.GetVisualDescendants().OfType<SendToClaudeOverlay>().Single();
            if (file)
            {
                Press(window, overlay, "Everything Claude will read");
                await Layouts.SettleAsync(window);
            }

            // From the box that shows: the keys work there in both views.
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await Layouts.UntilAsync(window, () => dialog.IsProblem);
            await Layouts.SettleAsync(window);

            var card = overlay.FindControl<Border>("Card")!;
            var bottom = card.TranslatePoint(default, window)!.Value.Y + card.Bounds.Height;
            if (bottom > window.ClientSize.Height)
            {
                found.Add($"the dialog ends at {bottom:0} in a window of {window.ClientSize.Height:0}");
            }

            var details = overlay.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Details");
            var parts = overlay.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
            var status = parts.OfType<TextBlock>().Single(t => t.Text == dialog.Status);
            var buttons = parts.OfType<Button>().Where(b => b.Content is "Copy" or "Cancel" or "Open in Claude").ToList();
            var box = parts.OfType<TextBox>().Single();
            if (buttons.Count != 3 || box.Bounds.Height < LayoutWidths.Token("Size.Row.Double"))
            {
                found.Add($"{buttons.Count} buttons and a box of {box.Bounds.Height:0}");
            }

            var above = 0d;
            foreach (var part in new Control[] { box, details, status }.Concat(buttons.Take(1)))
            {
                var top = part.TranslatePoint(default, window)!.Value.Y;
                if (top < above || part.Bounds.Height < 1 || top + part.Bounds.Height > bottom)
                {
                    found.Add($"{part.GetType().Name} spans {top:0}–{top + part.Bounds.Height:0}, under {above:0} and above {bottom:0}");
                }

                above = top + part.Bounds.Height;
            }

            if (details.Extent.Height <= details.Viewport.Height)
            {
                found.Add("the details have nothing to scroll: this window does not test it");
            }

            details.ScrollToEnd();
            await Layouts.SettleAsync(window);
            var folder = parts.OfType<TextBlock>().Single(t => t.Text == dialog.FolderText);
            var end = folder.TranslatePoint(new Point(0, folder.Bounds.Height), details)!.Value.Y;
            if (end > details.Bounds.Height + 1)
            {
                found.Add($"the folder line ends at {end:0} in details of {details.Bounds.Height:0}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static void Press(Window window, SendToClaudeOverlay overlay, string content)
    {
        overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == content).Focus();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
    }
}
