using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.GitTags;

/// <summary>"New tag" in the window: the keyboard starts at what is missing, Enter creates nothing, and all it says is seen.</summary>
public class GitTagWindowTests
{
    [Test]
    public async Task The_keyboard_starts_at_what_is_missing_and_enter_creates_nothing()
    {
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, wrong) =>
            {
                var actions = shell.Services.Actions;

                // From the palette: the repository first.
                Check(shell.StartAction("palette:New tag") && shell.StartAction("palette-enter"), "the palette opens it");
                var form = (GitTagForm)(await actions.WhenConfirmingAsync()).Form!;
                await form.WhenCheckedAsync();
                await Layouts.UntilAsync(window, () => Focused() is "Repository");
                form.Fill("repository:docs-site");
                form.Fill("name:docs-2026.12");
                await Layouts.UntilAsync(window, () => form.Problem is null);
                await Layouts.SettleAsync(window);

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var view = dialog.GetVisualDescendants().OfType<TagFormView>().Single();
                foreach (var scroll in view.GetVisualAncestors().OfType<ScrollViewer>())
                {
                    Check(scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"all is seen without scrolling: {scroll.Extent.Height} in {scroll.Viewport.Height}");
                }

                var fields = view.GetVisualDescendants().OfType<ComboField>().Where(f => f.IsEffectivelyVisible).ToList();
                var lefts = fields.Select(f => Math.Round(f.TranslatePoint(default, view)!.Value.X)).Distinct().Count();
                Check((fields.Count, lefts) == (2, 1), $"the repository stands over the branch: {fields.Count} fields at {lefts} places");

                foreach (var box in view.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible && !b.AcceptsReturn).ToList())
                {
                    box.Focus(NavigationMethod.Tab);
                    Keys.Press(window, Key.Enter, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    Check(actions.PendingForm == form && !actions.IsSending, $"Enter on {Keys.Describe(box)} sends nothing");
                }

                actions.Cancel();
                await Layouts.UntilAsync(window, () => actions.Pending is null);

                // From a completed pull request only the name is missing.
                Check(shell.StartAction("open-beside:pullrequest:4760"), "the pull request opens");
                await Layouts.UntilAsync(window, () => shell.StartAction(NewGitTag.Name));
                form = (GitTagForm)(await actions.WhenConfirmingAsync()).Form!;
                await Layouts.UntilAsync(window, () => Focused() is "The tag's name");
                await form.WhenCheckedAsync();
                Check(form.Commit.Chosen is not null, "its merge commit is chosen");
                actions.Cancel();

                string? Focused() => window.FocusManager?.GetFocusedElement() is Control control
                    ? new Visual[] { control }.Concat(control.GetVisualAncestors()).OfType<Control>().Select(Avalonia.Automation.AutomationProperties.GetName).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                    : null;

                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            startPage: "pullrequests");
        await Assert.That(found).IsEmpty();
    }
}
