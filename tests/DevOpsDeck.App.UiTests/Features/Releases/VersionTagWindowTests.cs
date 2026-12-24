using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The dialog of a new version in the window: all it says is read without scrolling, no key alone creates the tag, and
/// choosing a commit keeps the keyboard's place.
/// </summary>
public class VersionTagWindowTests
{
    [Test]
    public async Task No_key_alone_creates_a_tag_and_the_list_of_commits_gives_the_focus_back()
    {
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, wrong) =>
            {
                var actions = shell.Services.Actions;
                var picked = shell.StartAction("select-version:v2.9.0") && shell.StartAction("tag-version");
                Check(picked, "the dialog opens");
                var form = (VersionTagForm)(await actions.WhenConfirmingAsync()).Form!;
                await form.WhenCheckedAsync();
                await form.WhenCheckedAsync();
                await Layouts.SettleAsync(window);

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                foreach (var scroll in dialog.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.GetVisualDescendants().OfType<TagFormView>().Any()))
                {
                    Check(scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"all is seen without scrolling: {scroll.Extent.Height} in {scroll.Viewport.Height}");
                }

                // Enter in every box and on the button itself: nothing is sent, and the dialog stays.
                form.Fill("version:v2.9.1");
                await form.WhenCheckedAsync();
                await Layouts.SettleAsync(window);
                Check(actions.CanConfirm, $"it could be created: {form.Problem}");
                Control[] stops =
                [
                    .. dialog.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled),
                    dialog.GetVisualDescendants().OfType<Button>().Single(b => b is { Name: "PART_Primary" or "PART_Danger", IsEffectivelyVisible: true }),
                ];
                Check(stops.Length >= 4, $"the branch, the version, the message and the button, not {stops.Length}");
                foreach (var stop in stops)
                {
                    stop.Focus(NavigationMethod.Tab);
                    Keys.Press(window, Key.Enter, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    Check(actions.PendingForm == form && !actions.IsSending, $"Enter on {Keys.Describe(stop)} sends nothing");
                }

                // The list: its box has the focus, an arrow and Enter take a commit, and the focus is on its button again.
                var view = dialog.GetVisualDescendants().OfType<TagFormView>().Single();
                var button = view.FindControl<Button>("CommitButton")!;
                button.Focus(NavigationMethod.Tab);
                Keys.Press(window, Key.Space, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => window.FocusManager?.GetFocusedElement() is TextBox { Name: "SearchBox" });
                Keys.Press(window, Key.Down, RawInputModifiers.None);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => button.IsFocused);
                Check(form.Commit is { IsOpen: false, IsNewest: false }, "the second commit was taken");

                // Esc closes the list first, then the dialog.
                Keys.Press(window, Key.Space, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => form.Commit.IsOpen);
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => button.IsFocused);
                Check(!form.Commit.IsOpen && actions.PendingForm == form, "Esc goes back to the fields");
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => actions.Pending is null);

                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            startPage: "releases");
        await Assert.That(found).IsEmpty();
    }
}
