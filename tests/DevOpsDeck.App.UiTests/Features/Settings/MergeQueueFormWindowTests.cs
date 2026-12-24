using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Settings;

/// <summary>
/// The merge queue form in the window: opening it writes nothing, a part goes in with the keyboard alone and the box has the
/// keyboard again after it, and nothing is cut at any width.
/// </summary>
public class MergeQueueFormWindowTests
{
    [Test]
    public async Task The_form_opens_unchanged_takes_parts_by_keyboard_and_fits_every_width()
    {
        var (steps, problems) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1440);
            window.Show();
            var steps = new List<string>();
            var problems = new List<string>();
            try
            {
                shell.Start("mergequeue");
                await shell.WhenIdleAsync();
                shell.StartAction("go:settings");
                shell.StartAction("tab:profile");
                await shell.WhenIdleAsync();
                var requests = fixtures.Requests.Count;
                shell.StartAction("profile:edit:merge-queue");
                await shell.WhenIdleAsync();
                Layouts.SettleWithRenderTick();
                var view = window.GetVisualDescendants().OfType<MergeQueueFormView>().Single(v => v.IsEffectivelyVisible);
                var form = (MergeQueueForm)view.DataContext!;
                var editor = (ProfileEditorViewModel)window.GetVisualDescendants().OfType<ProfileTabView>().Single().DataContext!;

                steps.Add($"opened: dirty {editor.IsDirty}, same text {editor.Draft!.Text == editor.Draft.AppliedText}, rows {form.Readings.Rows.Count}, requests {fixtures.Requests.Count - requests}");

                var box = Named<TextBox>(view, "Text 4");
                box.Focus();
                Keys.Press(window, Key.Home, RawInputModifiers.None);
                Keys.Press(window, Key.Tab, RawInputModifiers.None);
                steps.Add($"after Tab: {AutomationProperties.GetName((window.FocusManager!.GetFocusedElement() as Visual)!.FindAncestorOfType<ActionMenuButton>()!)}");
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                Layouts.SettleWithRenderTick();
                steps.Add($"after the part: {form.Rows[3].Field.Text}, the box has the keyboard {box.IsFocused}, caret {box.CaretIndex}");
                window.KeyTextInput(" x");
                Layouts.SettleWithRenderTick();
                steps.Add($"typed on: {box.Text}, dirty {editor.IsDirty}");

                form.Rows[2].Field.Load("^On (the platform|time), (?<activity>.+)$");
                form.Rows[1].Field.Text = "A longer text that names no place at all, {activity}";
                foreach (var width in LayoutWidths.Sweep(1440, (int)LayoutWidths.Token("Size.Window.MinWidth")))
                {
                    window.Width = width;
                    Layouts.SettleWithRenderTick();
                    problems.AddRange(view.GetVisualDescendants().OfType<Control>()
                        .Where(c => c is TextBlock or TextBox or ComboBox or Button && c.IsEffectivelyVisible)
                        .Where(c => c.FindAncestorOfType<TextBox>() is null && Boxes.Of(c, window).Right > window.ClientSize.Width + 0.5)
                        .Select(c => $"{width}: past the window: {Keys.Describe(c)}"));
                    problems.AddRange(view.GetVisualDescendants().OfType<TextBox>()
                        .Where(b => b.IsEffectivelyVisible && b.Bounds.Width < 120)
                        .Select(b => $"{width}: {b.Bounds.Width} px for {Keys.Describe(b)}"));
                }
            }
            finally
            {
                window.Close();
            }

            return (steps, problems.Distinct().ToList());
        });

        await Assert.That(string.Join("\n", steps)).IsEqualTo(string.Join("\n",
            "opened: dirty False, same text True, rows 7, requests 0",
            "after Tab: Put a part in: Text 4",
            "after the part: {place}No ticket{anything}, the box has the keyboard True, caret 7",
            "typed on: {place} xNo ticket{anything}, dirty True"));
        await Assert.That(problems).IsEmpty();
    }

    private static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
}
