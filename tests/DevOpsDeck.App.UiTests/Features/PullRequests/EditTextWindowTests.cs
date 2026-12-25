using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>The pencil on an own comment, and the dialog that comes back with both texts, in the app's window.</summary>
public class EditTextWindowTests
{
    private const string Comment = "/pullRequests/4821/threads/9/comments/2?";
    private static readonly string[] _open = ["select-pull-request:4821", "tab:comments"];
    private static readonly string[] _openStory = ["view:sprints", "select-work-item:4101", "tab:discussion"];

    [Test]
    public async Task The_pencil_is_reached_by_the_keyboard_and_both_texts_are_in_view_after_a_change_by_someone_else()
    {
        DefaultFixtures? held = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                foreach (var action in _open)
                {
                    shell.StartAction(action);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                Button Pencil(int comment) => window.GetVisualDescendants().OfType<CommentBlock>()
                    .First(b => b.DataContext is ThreadCommentRow { ThreadId: 9 } row && row.Id == comment)
                    .GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Edit");

                if (Pencil(1).IsVisible)
                {
                    found.Add("another person's comment has a pencil");
                }

                var pencil = Pencil(2);
                if (!pencil.IsVisible || pencil.Opacity != 0)
                {
                    found.Add("the pencil does not wait for the pointer or the focus");
                }

                pencil.BringIntoView();
                pencil.Focus(NavigationMethod.Tab);
                await Layouts.SettleAsync(window);
                if (pencil.Opacity != 1 || !pencil.IsHitTestVisible)
                {
                    found.Add("the pencil is not shown with the focus");
                }

                var actions = test.Services.Actions;
                pencil.Command!.Execute(pencil.CommandParameter);
                await Wait.ForAsync(actions.WhenConfirmingAsync());
                await Layouts.SettleAsync(window);
                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var box = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
                if (!box.IsFocused)
                {
                    found.Add("the box has not the focus");
                }

                actions.Comment = "Yes, it uses a lock on its own counter.";
                held!.Capture.MapBody = (uri, body) => uri.Contains(Comment, StringComparison.Ordinal)
                    ? body.Replace("Interlocked.CompareExchange", "Interlocked.Add", StringComparison.Ordinal) : body;
                await actions.ConfirmAndComeBackAsync();
                await Layouts.SettleAsync(window);

                dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var theirs = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().SingleOrDefault(t => t.Name == "Theirs" && t.IsEffectivelyVisible);
                if (theirs?.Text != "Yes, it uses `Interlocked.Add` on its own counter.")
                {
                    found.Add($"their text is not in view: {theirs?.Text}");
                }

                box = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
                if (box.Text != "Yes, it uses a lock on its own counter.")
                {
                    found.Add($"the typed text is not in the box: {box.Text}");
                }

                var put = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ReplaceTheirs");
                put.Focus(NavigationMethod.Tab);
                put.Command!.Execute(null);
                await Layouts.SettleAsync(window);
                if (!box.IsFocused)
                {
                    found.Add("after the decision the box has not the focus");
                }

                if (put.IsEffectivelyVisible || !actions.CanConfirm)
                {
                    found.Add("after the decision the dialog is not an edit again");
                }

                actions.Cancel();
                await actions.LastRun;
            },
            fixtures => held = fixtures,
            startPage: "pullrequests");

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task In_a_descriptions_conflict_both_ways_on_are_in_sight_and_undo_brings_mine_back()
    {
        const string Read = "/_apis/git/pullrequests/4821?";
        DefaultFixtures? held = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                shell.StartAction(_open[0]);
                await shell.WhenIdleAsync();
                var actions = test.Services.Actions;
                foreach (var height in new[] { 900, window.MinHeight })
                {
                    window.Height = height;
                    await Layouts.SettleAsync(window);
                    held!.Capture.MapBody = null;
                    shell.StartAction("edit-description");
                    await Wait.ForAsync(actions.WhenConfirmingAsync());
                    await Layouts.SettleAsync(window);
                    var mine = actions.Comment + "\n\nMine.";
                    var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                    var box = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
                    box.Text = mine;
                    held.Capture.MapBody = (uri, body) => uri.Contains(Read, StringComparison.Ordinal)
                        ? body.Replace("Export jobs retried", "Theirs: export jobs retried", StringComparison.Ordinal) : body;
                    await actions.ConfirmAndComeBackAsync();
                    await Layouts.SettleAsync(window);

                    var buttons = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Name is "UseTheirs" or "ReplaceTheirs").ToList();
                    var view = buttons[0].FindAncestorOfType<ScrollViewer>()!;
                    foreach (var button in buttons)
                    {
                        var top = button.TranslatePoint(default, view)!.Value.Y;
                        if (top < 0 || top + button.Bounds.Height > view.Viewport.Height)
                        {
                            found.Add($"{height}: {button.Name} is out of sight ({top:0} of {view.Viewport.Height:0})");
                        }
                    }

                    buttons.Single(b => b.Name == "UseTheirs").Command!.Execute(null);
                    await Layouts.SettleAsync(window);
                    if (!box.IsFocused || box.Text?.StartsWith("Theirs", StringComparison.Ordinal) != true)
                    {
                        found.Add($"{height}: their text or the focus is not in the box");
                    }

                    var save = dialog.GetVisualDescendants().OfType<Button>().First(b => ReferenceEquals(b.Command, actions.ConfirmCommand));
                    if (save.IsEffectivelyEnabled || actions.Mentions!.Suggestions.IsShown)
                    {
                        found.Add($"{height}: with just their text Save is on, or a list is open over the notice");
                    }

                    Keys.Press(window, Key.Z, RawInputModifiers.Control);
                    await Layouts.SettleAsync(window);
                    if (actions.Editing.Notice?.Title != "Your text replaces theirs")
                    {
                        found.Add($"{height}: after undo the notice says {actions.Editing.Notice?.Title}");
                    }

                    if (box.Text != mine || actions.SentComment.Contains("@Noor", StringComparison.Ordinal))
                    {
                        found.Add($"{height}: undo does not bring mine back, with its people");
                    }

                    // Nothing is kept for the next height.
                    actions.Cancel();
                    await actions.LastRun;
                    actions.RunFollowUpCommand.Execute(null);
                }
            },
            fixtures => held = fixtures,
            startPage: "pullrequests");

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_dialog_that_was_slow_to_read_does_not_open_over_the_filter_that_is_typed_in()
    {
        var held = new TaskCompletionSource();
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                foreach (var action in _open)
                {
                    shell.StartAction(action);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                var actions = test.Services.Actions;
                fixtures!.Capture.Hold = uri => uri.Contains(Comment, StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
                shell.StartAction("edit-comment:9:2");
                var filter = window.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible);
                filter.Focus();
                window.KeyTextInput("r");
                held.SetResult();
                await actions.Editing.Reading;
                await Layouts.SettleAsync(window);
                if (actions.IsConfirming || !filter.IsFocused || filter.Text != "r" || actions.LastResult?.FollowUp?.Label != "Open")
                {
                    found.Add($"open {actions.IsConfirming}, focus {filter.IsFocused}, text {filter.Text}, notice {actions.LastResult?.Message}");
                }
            },
            f => fixtures = f,
            startPage: "pullrequests");

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_pencil_that_is_off_takes_the_focus_and_says_why()
    {
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                foreach (var action in _openStory)
                {
                    shell.StartAction(action);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                var pencil = window.GetVisualDescendants().OfType<CommentBlock>()
                    .First(b => b.DataContext is DevOpsDeck.App.Features.WorkItems.WorkItemCommentRow { Id: 205 })
                    .GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Edit");
                pencil.Focus(NavigationMethod.Tab);
                if (!pencil.IsFocused || Avalonia.Automation.AutomationProperties.GetName(pencil) != "Edit your comment: This comment is kept as HTML, so it can only be edited in the browser.")
                {
                    found.Add($"out of reach or without its name: {Avalonia.Automation.AutomationProperties.GetName(pencil)}");
                }

                pencil.Command!.Execute(pencil.CommandParameter);
                if (test.Services.Actions.LastResult?.Message.Contains("kept as HTML", StringComparison.Ordinal) != true)
                {
                    found.Add("pressed, it does not say why");
                }
            },
            fixtures => fixtures.Capture.MapBody = (uri, body) => uri.Contains("/workItems/4101/comments", StringComparison.Ordinal)
                ? body.Replace("\"format\": \"markdown\"", "\"format\": \"html\"", StringComparison.Ordinal) : body,
            startPage: "sprints");

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }
}
