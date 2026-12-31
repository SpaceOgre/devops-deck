using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// Every dialog over the dimmed window, and the notice of a new version, shows the whole focus border of its main button: it stands outside the button, and
/// nothing above the button may cut it. A new dialog is one more line in <see cref="_dialogs"/>.
/// </summary>
public class DialogFocusRingTests
{
    private static readonly Dialog[] _dialogs =
    [
        new("Replace the token", typeof(ReplaceTokenOverlay), MainWindowViewModel.HomePage, (window, shell, test) =>
        {
            _ = test.Services.ReplaceToken.AskAsync();

            // Its main button is off until something is typed.
            test.Services.ReplaceToken.Current!.Token = "invented";
            return Task.CompletedTask;
        }),
        new("Change the project", typeof(ChangeProjectOverlay), MainWindowViewModel.SettingsPage, async (window, shell, test) =>
        {
            shell.StartAction(ConnectionSettingsViewModel.ChangeProjectActionName);
            var dialog = test.Services.ChangeProject.Current!;
            await dialog.WhenIdleAsync();

            // Its main button is off until something is changed.
            dialog.SelectedTeam = dialog.Teams.Matches.First(t => !Equals(t, dialog.SelectedTeam));
        }),
        new("Link a folder", typeof(LinkFolderOverlay), PullRequestsFeature.PageKey, async (window, shell, test) =>
        {
            foreach (var action in new[] { "select-pull-request:4817", "open-file:1" })
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
            }

            await Layouts.SettleAsync(window);
            window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditorButton" && b.IsEffectivelyVisible).Focus(NavigationMethod.Tab);
            shell.Panes.Focus(DevOpsDeck.App.Shared.Panes.Pane.Detail);
            window.KeyPress(Key.O, RawInputModifiers.Shift, PhysicalKey.O, "O");
            window.KeyRelease(Key.O, RawInputModifiers.Shift, PhysicalKey.O, "O");
            await Layouts.UntilAsync(window, () => test.Services.Checkouts.Prompt.IsOpen);
            await Layouts.SettleAsync(window);

            // Its main button is off until there is a folder to link: a found one, ticked.
            var link = test.Services.Checkouts.Prompt.Current!;
            link.Clones.Add(new CloneChoice(new CloneMatch(link.Repository, "invented", "main")) { IsChecked = true });
            link.LinkCommand.NotifyCanExecuteChanged();
        }),
        new("Send to Claude", typeof(SendToClaudeOverlay), PullRequestsFeature.PageKey, async (window, shell, test) =>
        {
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            shell.StartAction("send-to-claude");
            await test.Services.Claude.Current!.Ready;
        }),
        new("A confirm dialog", typeof(ConfirmDialog), MainWindowViewModel.HomePage, (window, shell, test) =>
        {
            _ = test.Services.Actions.RunAsync(new ActionRequest("Another action?", "It has a dialog.", "Nothing is sent.", "Do it", _ => Task.CompletedTask));
            return Task.CompletedTask;
        }),
        new("Save a view", typeof(ConfirmDialog), PullRequestsFeature.PageKey, (window, shell, test) =>
        {
            shell.StartAction(PullRequestsViewModel.SaveViewAction);
            ((PullRequestsViewModel)shell.CurrentPage!).Views.DialogName = "Team web";
            return Task.CompletedTask;
        }),
        new("The message of a new version", typeof(UpdateMessageView), MainWindowViewModel.HomePage, (window, shell, test) =>
        {
            shell.Services.Updates.Show(UpdateExamples.Find("message")!, isFound: true);
            return Task.CompletedTask;
        }),
    ];

    [Test]
    public async Task The_focused_main_button_of_each_dialog_has_its_whole_border()
    {
        var problems = new List<string>();
        var checkedDialogs = 0;
        foreach (var dialog in _dialogs)
        {
            problems.AddRange(await ShellWindow.RunAsync(
                async (window, shell, test, found) =>
                {
                    await dialog.Open(window, shell, test);
                    await Layouts.SettleAsync(window);
                    var overlay = window.GetVisualDescendants().OfType<Control>().First(c => c.GetType() == dialog.View && c.IsEffectivelyVisible);
                    // The primary button; where a dialog has none, its last one with words on it.
                    var buttons = overlay.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && !b.Classes.Contains("icon")).ToList();
                    var main = buttons.LastOrDefault(b => b.Classes.Contains("primary") || b.Name is "PrimaryButton" or "PART_PrimaryButton")
                        ?? buttons.LastOrDefault();
                    if (main is null)
                    {
                        found.Add($"{dialog.Name}: no main button");
                        return;
                    }

                    await Layouts.UntilAsync(window, () => main.IsEffectivelyEnabled, $"{dialog.Name}'s main button to be on");
                    main.Focus(NavigationMethod.Tab);
                    await Layouts.SettleAsync(window);
                    checkedDialogs++;
                    if (!main.Classes.Contains(":focus-visible"))
                    {
                        found.Add($"{dialog.Name}: the main button shows no border after the keyboard focus");
                    }
                    else if (FocusRings.Clipper(window, main) is { } clipper)
                    {
                        found.Add($"{dialog.Name}: the border of {Keys.Describe(main)} is cut by {Keys.Describe(clipper)}");
                    }
                },
                startPage: dialog.Page));
        }

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
        await Assert.That(checkedDialogs).IsEqualTo(_dialogs.Length);
    }

    private sealed record Dialog(string Name, Type View, string Page, Func<MainWindow, MainWindowViewModel, TestServices, Task> Open);
}
