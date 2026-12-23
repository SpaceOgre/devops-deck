using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Deployments;

/// <summary>The Deploy dialog's branch field in the real window: typing, picking with the keyboard, and every width.</summary>
public class DeployBranchDialogTests
{
    private static readonly string[] _open = ["select-target:orders-api/Test", "deploy", "mode:Trial"];

    private static readonly string[] _lines =
        ["Keep the budget per tenant (3f9c2ab)", "This mode allows the branches main, release/* and feature/*."];

    [Test]
    public async Task A_branch_is_typed_and_picked_with_the_keyboard_and_enter_there_never_deploys()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var form = await OpenAsync(window, shell);
            var field = Field(window);
            var box = field.GetVisualDescendants().OfType<TextBox>().First();
            box.Focus();
            box.SelectAll();
            window.KeyTextInput("feature/exp");
            await Layouts.SettleAsync(window);
            Expect(found, "the list is open while typing", form.Source.IsDropDownOpen);
            Expect(found, $"typed: {form.Source.Text}", form.Source.Text == "feature/exp");
            Expect(found, "nothing is chosen by typing a part of a name", form.ChosenBranch is null);

            Press(window, Key.Down, PhysicalKey.ArrowDown);
            Press(window, Key.Enter, PhysicalKey.Enter);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            Expect(found, $"picked: {form.Source.Text}", form.ChosenBranch?.Name == "feature/export-retry");
            Expect(found, "the pick closed the list", !form.Source.IsDropDownOpen);

            // Checked: Enter in the field still sends nothing and leaves the dialog open.
            Expect(found, "check starts", shell.StartAction("check"));
            await form.WhenCheckedAsync();
            await Layouts.SettleAsync(window);
            Expect(found, $"checked: {form.State}", form.State == DryRunState.Passed);
            box.Focus();
            Press(window, Key.Enter, PhysicalKey.Enter);
            await Layouts.SettleAsync(window);
            Expect(found, "Enter in the field sends nothing", shell.Services.Actions is { IsConfirming: true, IsSending: false });
            shell.Services.Actions.Cancel();
            await Layouts.SettleAsync(window);
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Every_line_of_the_dialog_shows_whole_at_every_width()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var form = await OpenAsync(window, shell);
            Expect(found, "fills", form.Fill("branch:feature/export-retry"));
            await form.WhenCheckedAsync();
            foreach (var width in LayoutWidths.Sweep(1440, (int)LayoutWidths.Token("Size.Window.MinWidth")))
            {
                window.Width = width;
                await Layouts.SettleAsync(window);
                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();
                foreach (var expected in _lines)
                {
                    Expect(found, $"{width}: says {expected}", texts.Any(t => t.Text!.Contains(expected, StringComparison.Ordinal)));
                }

                var right = Field(window).TranslatePoint(new Point(Field(window).Bounds.Width, 0), window)!.Value.X;
                found.AddRange(texts
                    .Where(t => t.TextWrapping == TextWrapping.Wrap && t.TranslatePoint(new Point(t.Bounds.Width, 0), window)!.Value.X > right + 0.5)
                    .Select(t => $"{width}: cut: {t.Text}"));
            }

            shell.Services.Actions.Cancel();
            await Layouts.SettleAsync(window);
        });

        await Assert.That(string.Join('\n', problems.Distinct())).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Branches_that_could_not_be_read_are_read_again_from_the_keyboard_which_stays_in_the_dialog()
    {
        var refused = true;
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            var form = await OpenAsync(window, shell);
            var button = ReadAgain(window);
            Expect(found, "the button shows after a failed read", button is not null);
            button!.Focus();
            refused = false;
            Press(window, Key.Enter, PhysicalKey.Enter);
            await form.WhenCheckedAsync();
            await Layouts.SettleAsync(window);
            Expect(found, $"read again: {form.Source.Note}", form.Source.Matches.Count > 0 && form.ChosenBranch?.Name == "main");
            Expect(found, "the button is gone", ReadAgain(window) is null);
            Expect(found, "the field has the keyboard", Field(window).IsKeyboardFocusWithin && !form.Source.IsDropDownOpen);
            Expect(found, "nothing was sent", shell.Services.Actions is { IsConfirming: true, IsSending: false });
            shell.Services.Actions.Cancel();
            await Layouts.SettleAsync(window);
        },
        before: fixtures => fixtures.Capture.Status = (_, uri) =>
            refused && uri.Contains("/_apis/build/definitions/51?", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null);

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    private static Button? ReadAgain(Window window) =>
        window.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.IsEffectivelyVisible && b.Content is "Read the branches again");

    private static async Task<DeployForm> OpenAsync(Window window, DevOpsDeck.App.Shell.MainWindowViewModel shell)
    {
        shell.NavigateTo("deployments");
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
        foreach (var action in _open)
        {
            if (!shell.StartAction(action))
            {
                throw new InvalidOperationException($"'{action}' was not done.");
            }

            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
        }

        var form = (DeployForm)shell.Services.Actions.Pending!.Form!;
        await form.WhenCheckedAsync();
        await Layouts.SettleAsync(window);
        return form;
    }

    private static ComboField Field(Window window) =>
        window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible)
            .GetVisualDescendants().OfType<ComboField>().Single(f => f.IsEffectivelyVisible);

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
    }

    private static void Expect(List<string> found, string what, bool holds)
    {
        if (!holds)
        {
            found.Add($"not so: {what}");
        }
    }
}
