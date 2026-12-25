using Avalonia.Controls;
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

                var put = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PutMine");
                put.Command!.Execute(null);
                await Layouts.SettleAsync(window);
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
}
