using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>
/// New user story in the real window: C only in the Backlog view's list, the title focused, Esc keeping what was typed,
/// and the form and its review inside the window from wide to narrow and at the minimum height.
/// </summary>
public class NewStoryWindowTests
{
    private static readonly string[] _backlog = ["view:backlog", "select-work-item:4166", "focus:list"];

    private static readonly string[] _texts = ["DescriptionBox", "AcceptanceBox"];

    private static readonly string[] _steps = ["description:One\\nTwo\\nThree", "review"];

    [Test]
    public async Task Both_long_texts_suggest_people_while_they_are_typed_in()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            foreach (var action in _backlog.Append("new-story"))
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var list = window.GetVisualDescendants().OfType<MentionList>().Single();
            foreach (var name in _texts)
            {
                var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == name);
                box.Focus();
                foreach (var c in "Ask @rob")
                {
                    window.KeyTextInput(c.ToString());
                }

                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var opened = list.IsVisible;
                await Press(window, shell, Key.Enter);
                if (!opened || list.IsVisible || box.Text != "Ask @Robin Sample ")
                {
                    found.Add($"{name}: opened {opened}, open after Enter {list.IsVisible}, text {box.Text}");
                }
            }

            var draft = ((NewStoryForm)shell.Services.Actions.PendingForm!).Draft;
            const string Sent = "Ask @<5A3C1E00-0000-4000-8000-000000000002> ";
            if (draft.Description != Sent || draft.AcceptanceCriteria != Sent)
            {
                found.Add($"sent: {draft.Description} / {draft.AcceptanceCriteria}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task C_opens_it_from_the_backlog_list_with_the_title_focused_and_nowhere_else()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var page = (SprintsViewModel)shell.CurrentPage!;

            // The Sprints view: nothing.
            await Press(window, shell, Key.C);
            if (shell.Services.Actions.Pending is not null || page.Backlog.NewStoryPreparing is not null)
            {
                found.Add("C opened something in the Sprints view.");
            }

            foreach (var action in _backlog)
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            // Typed in the filter box: a letter, not a command.
            var search = window.GetVisualDescendants().OfType<TextBox>().First(b => b.Name == "SearchBox" && b.IsEffectivelyVisible);
            search.Focus(NavigationMethod.Tab);
            await Press(window, shell, Key.C);
            if (shell.Services.Actions.Pending is not null)
            {
                found.Add("C opened the form from the filter box.");
            }

            await Press(window, shell, Key.Escape);
            await Layouts.SettleAsync(window);
            await Press(window, shell, Key.C);
            if (shell.Services.Actions.PendingForm is not NewStoryForm form)
            {
                found.Add($"C did not open the form from the backlog list; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}.");
                return;
            }

            await Layouts.SettleAsync(window);
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            if (focused is not TextBox { Name: "TitleBox" })
            {
                found.Add($"The title is not focused: {Keys.Describe(focused)}.");
            }

            window.KeyTextInput("Call the customer");
            await Layouts.SettleAsync(window);
            await Press(window, shell, Key.Escape);
            if (shell.Services.Actions.Pending is not null || page.Backlog.KeptDraft?.Title != "Call the customer" || form.TitleText != "Call the customer")
            {
                found.Add("Esc did not close the form and keep the title.");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Enter_in_the_title_reviews_focusing_back_and_a_second_enter_creates_nothing()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _backlog.Append("new-story").Append("title:Call the customer"))
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var form = (NewStoryForm)shell.Services.Actions.PendingForm!;
            await Press(window, shell, Key.Enter);
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            if (!form.IsReviewing || focused is not Button { Content: "Back" })
            {
                found.Add($"Enter did not open the review with Back focused: {Keys.Describe(focused)}.");
            }

            // Enter on Back goes back; nothing is created by it.
            await Press(window, shell, Key.Enter);
            if (form.IsReviewing || form.CreatedId is not null || form.TitleText != "Call the customer")
            {
                found.Add("Enter on Back did not go back with the title kept.");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Ctrl_Enter_in_the_review_sends_nothing_unless_Create_has_the_focus()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _backlog.Append("new-story").Append("title:Call the customer").Append("review"))
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var form = (NewStoryForm)shell.Services.Actions.PendingForm!;
            await form.WhenCheckedAsync();
            var fact = window.GetVisualDescendants().OfType<NewStoryFormView>().Single()
                .GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.IsEffectivelyVisible);
            fact.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            if (!shell.Services.Actions.CanConfirm || shell.Services.Actions.PendingForm != form || form.CreatedId is not null)
            {
                found.Add("Ctrl+Enter in the facts sent, or the review was not ready to send.");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(900d)]
    [Arguments(0d)]
    public async Task The_form_and_its_review_stay_in_the_window_from_wide_to_narrow(double height)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _backlog.Append("new-story").Append("title:A story with a long title that has to wrap or scroll in a narrow window"))
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var at = height > 0 ? height : LayoutWidths.Token("Size.Window.MinHeight");
            foreach (var step in _steps)
            {
                shell.StartAction(step);
                await shell.WhenIdleAsync();
                foreach (var width in LayoutWidths.NamedOnly((int)LayoutWidths.Token("Size.Window.MinWidth"), 1440))
                {
                    window.Width = width;
                    window.Height = at;
                    await Layouts.SettleAsync(window);
                    Check(window, $"{step} at {width} x {at}", found);
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_backlog_header_buttons_fit_in_the_list_at_its_narrowest()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _backlog)
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var view = window.GetVisualDescendants().OfType<SprintsView>().Single();
            var panes = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "Panes");
            panes.ColumnDefinitions[0].Width = new GridLength(LayoutWidths.Token("Size.ListPane.Min"));
            await Layouts.SettleAsync(window);
            var list = view.GetVisualDescendants().OfType<PaneFrame>().Single(f => f.Name == "ListFrame");
            foreach (var button in list.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.Content is "New user story" or "Expand all" or "Collapse all"))
            {
                var left = button.TranslatePoint(default, list)?.X ?? double.NaN;
                if (!(left >= 0 && left + button.Bounds.Width <= list.Bounds.Width + 0.5))
                {
                    found.Add($"{button.Content} spans {left:0}-{left + button.Bounds.Width:0} of {list.Bounds.Width:0}");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task Press(MainWindow window, MainWindowViewModel shell, Key key)
    {
        var physical = key switch { Key.C => PhysicalKey.C, Key.Enter => PhysicalKey.Enter, _ => PhysicalKey.Escape };
        window.KeyPress(key, RawInputModifiers.None, physical, key == Key.C ? "c" : null);
        window.KeyRelease(key, RawInputModifiers.None, physical, key == Key.C ? "c" : null);
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
    }

    // The dialog, its title and buttons inside the window, and nothing of the form wider than its place.
    private static void Check(Window window, string what, List<string> found)
    {
        Dispatcher.UIThread.RunJobs();
        var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().FirstOrDefault(d => d.IsEffectivelyVisible);
        if (dialog is null)
        {
            found.Add($"{what}: no dialog shown");
            return;
        }

        var parts = dialog.GetVisualDescendants().OfType<Control>().ToList();
        var buttons = parts.OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is "Cancel" or "Back"
            || (b.IsEffectivelyVisible && b.Name == ConfirmDialog.PrimaryPart));
        foreach (var control in buttons.Cast<Control>().Append(parts.First(c => c.Name == ConfirmDialog.TitlePart)).Append(dialog))
        {
            var origin = control.TranslatePoint(default, window) ?? default;
            if (origin.X < -0.5 || origin.Y < -0.5 || origin.X + control.Bounds.Width > window.Width + 0.5
                || origin.Y + control.Bounds.Height > window.Height + 0.5)
            {
                found.Add($"{what}: {control.GetType().Name} {control.Name} leaves the window");
            }
        }

        var view = parts.OfType<NewStoryFormView>().FirstOrDefault();
        if (view is null)
        {
            found.Add($"{what}: the form is not drawn");
            return;
        }

        foreach (var control in view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBox or ComboBox or SearchPicker))
        {
            var left = control.TranslatePoint(default, view)?.X ?? 0;
            if (left < -0.5 || left + control.Bounds.Width > view.Bounds.Width + 0.5)
            {
                found.Add($"{what}: {control.GetType().Name} is wider than the form");
            }
        }
    }
}
