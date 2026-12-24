using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// Mention suggestions in a real (headless) message dialog: the list's keys against the box's and the dialog's own, a
/// click, undo, Backspace and where the list is placed. The text rules are in the fast set.
/// </summary>
public class MentionDialogTests
{
    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";

    private static readonly Uri _uri = new("https://dev.azure.com/sample-org/Sample%20Project/_apis/git/repositories/r/pullRequests/1/threads/1/comments?api-version=7.1");

    private sealed class People : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync() => Task.FromResult<MentionSourceResult>(new MentionPeopleRead(
        [
            Person(2, "Robin Sample"),
            Person(3, "Rosa Example"),
        ]));

        private static MentionPerson Person(int number, string name) =>
            new(Guid.Parse($"5a3c1e00-0000-4000-8000-{number:D12}"), new PersonKey($"{number}", name), "In your team");
    }

    /// <summary>A message dialog open over a window that closes it with Esc, as the main window does.</summary>
    private sealed class Dialog : IDisposable
    {
        private readonly Task<ActionOutcome> _running;

        public Dialog(double width = 1000, double height = 800)
        {
            var request = ActionRequest.ForWriteWithMessage(
                "Reply?",
                "Adds your reply.",
                text => new WriteRequest("POST", _uri, text),
                "orders-api · Add retry budget",
                "Reply",
                "Reply (Ctrl+Enter sends)",
                "Write your reply",
                (text, _) =>
                {
                    Sent.Add(text);
                    return Task.CompletedTask;
                }).WithMentions(new MentionLookup(null, [new People()]));
            _running = Pipeline.RunAsync(request);
            Window = new Window { Width = width, Height = height, Content = new ActionOverlay { DataContext = Pipeline } };
            Window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape), Command = Pipeline.EscapeCommand });
            Window.Show();
            Run();
            Box = Window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
            Box.Focus();
            Run();
        }

        public ActionPipeline Pipeline { get; } = new();

        public Window Window { get; }

        public TextBox Box { get; }

        public List<string> Sent { get; } = [];

        public MentionList List => Window.GetVisualDescendants().OfType<MentionList>().Single();

        public bool IsOpen => List.IsVisible;

        public void Run()
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        public void Type(string text)
        {
            foreach (var c in text)
            {
                Window.KeyTextInput(c.ToString());
            }

            Run();
        }

        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None, string? symbol = null)
        {
            Window.KeyPress(key, modifiers, physical, symbol);
            Window.KeyRelease(key, modifiers, physical, symbol);
            Run();
        }

        public void Dispose()
        {
            Pipeline.Cancel();
            // The run ends on this thread: waiting for it here would block it.
            for (var i = 0; i < 100 && !_running.IsCompleted; i++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Window.Close();
        }
    }

    private static Task<T> OnUi<T>(Func<T> test) => HeadlessApp.RunAsync(() => Task.FromResult(test()));

    [Test]
    public async Task Enter_and_tab_insert_the_selected_person_without_a_new_line()
    {
        var (text, sent, details, stayed) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("Hi @ro");
            dialog.Press(Key.Down, PhysicalKey.ArrowDown);
            dialog.Press(Key.Up, PhysicalKey.ArrowUp);
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            dialog.Type("and @ro");
            dialog.Press(Key.Down, PhysicalKey.ArrowDown);
            dialog.Press(Key.Tab, PhysicalKey.Tab);
            return (dialog.Box.Text, dialog.Pipeline.SentComment, dialog.Pipeline.PendingDetails, dialog.Box.IsFocused && dialog.Pipeline.IsConfirming);
        });

        await Assert.That(text).IsEqualTo("Hi @Robin Sample and @Rosa Example ");
        await Assert.That(sent).IsEqualTo($"Hi {Robin} and @<5A3C1E00-0000-4000-8000-000000000003> ");
        await Assert.That(details).Contains(sent);
        await Assert.That(stayed).IsTrue();
    }

    [Test]
    public async Task Esc_closes_only_the_list_and_the_next_esc_the_dialog()
    {
        var (open, closed, confirming, stillClosed, cancelled) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@r");
            var open = dialog.IsOpen;
            dialog.Press(Key.Escape, PhysicalKey.Escape);
            var closed = !dialog.IsOpen;
            var confirming = dialog.Pipeline.IsConfirming;
            dialog.Type("o");
            var stillClosed = !dialog.IsOpen;
            dialog.Press(Key.Escape, PhysicalKey.Escape);
            return (open, closed, confirming, stillClosed, !dialog.Pipeline.IsConfirming);
        });

        await Assert.That((open, closed, confirming, stillClosed, cancelled)).IsEqualTo((true, true, true, true, true));
    }

    [Test]
    public async Task Ctrl_enter_sends_while_the_list_is_open()
    {
        var sent = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("Ping @ro");
            dialog.Press(Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
            return dialog.Sent;
        });

        await Assert.That(sent).IsEquivalentTo(["Ping @ro"]);
    }

    [Test]
    public async Task With_no_match_the_list_closes_and_enter_is_a_new_line()
    {
        var (open, text) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@zz");
            var open = dialog.IsOpen;
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            dialog.Type("x");
            return (open, dialog.Box.Text!);
        });

        await Assert.That(open).IsFalse();
        await Assert.That(text.ReplaceLineEndings("\n")).IsEqualTo("@zz\nx");
    }

    [Test]
    public async Task A_click_inserts_and_keeps_the_focus_in_the_box()
    {
        var (text, focused) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@ro");
            var name = dialog.List.GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.Inlines?.Text?.Contains("Rosa", StringComparison.Ordinal) == true);
            var point = name.TranslatePoint(new Point(4, name.Bounds.Height / 2), dialog.Window)!.Value;
            dialog.Window.MouseDown(point, MouseButton.Left);
            dialog.Window.MouseUp(point, MouseButton.Left);
            dialog.Run();
            return (dialog.Box.Text, dialog.Box.IsFocused);
        });

        await Assert.That(text).IsEqualTo("@Rosa Example ");
        await Assert.That(focused).IsTrue();
    }

    [Test]
    public async Task Backspace_after_a_mention_removes_it_whole_and_undo_brings_it_back_as_one()
    {
        var (removed, removedSent, undone, undoneSent) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("Hi @ro");
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            // The space the insert added, then the mention.
            dialog.Press(Key.Back, PhysicalKey.Backspace);
            dialog.Press(Key.Back, PhysicalKey.Backspace);
            var removed = dialog.Box.Text;
            var removedSent = dialog.Pipeline.SentComment;
            dialog.Press(Key.Z, PhysicalKey.Z, RawInputModifiers.Control, "z");
            return (removed, removedSent, dialog.Box.Text, dialog.Pipeline.SentComment);
        });

        await Assert.That(removed).IsEqualTo("Hi ");
        await Assert.That(removedSent).IsEqualTo("Hi ");
        await Assert.That(undone).StartsWith("Hi @Robin Sample");
        await Assert.That(undoneSent).StartsWith($"Hi {Robin}");
    }

    [Test]
    public async Task Choosing_at_the_end_of_a_line_keeps_the_caret_on_it()
    {
        var (text, caret) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Box.Text = "\nnext";
            dialog.Box.CaretIndex = 0;
            dialog.Run();
            dialog.Type("@ro");
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            return (dialog.Box.Text!, dialog.Box.CaretIndex);
        });

        await Assert.That(text).IsEqualTo("@Robin Sample\nnext");
        await Assert.That(caret).IsEqualTo("@Robin Sample".Length);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task The_list_closes_when_the_focus_or_a_click_leaves_the_box(bool byKey)
    {
        var (open, after, confirming) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@ro");
            var open = dialog.IsOpen;
            if (byKey)
            {
                dialog.Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
            }
            else
            {
                var title = dialog.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Reply?");
                var point = title.TranslatePoint(new Point(2, 2), dialog.Window)!.Value;
                dialog.Window.MouseDown(point, MouseButton.Left);
                dialog.Window.MouseUp(point, MouseButton.Left);
                dialog.Run();
            }

            return (open, dialog.IsOpen, dialog.Pipeline.IsConfirming);
        });

        await Assert.That((open, after, confirming)).IsEqualTo((true, false, true));
    }

    [Test]
    public async Task A_key_that_changed_nothing_leaves_no_expectation_behind()
    {
        var sent = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@ro");
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            var picked = dialog.Box.Text;
            dialog.Box.Text = "@Robin Sample by hand";
            dialog.Run();
            dialog.Box.Text = "";
            dialog.Run();
            // Nothing to redo: the next change is not one.
            dialog.Press(Key.Y, PhysicalKey.Y, RawInputModifiers.Control, "y");
            dialog.Box.Text = picked;
            dialog.Run();
            return dialog.Pipeline.SentComment;
        });

        await Assert.That(sent).IsEqualTo("@Robin Sample ");
    }

    [Test]
    public async Task Typing_inside_a_mention_sends_it_as_plain_text()
    {
        var (text, sent) = await OnUi(() =>
        {
            using var dialog = new Dialog();
            dialog.Type("@ro");
            dialog.Press(Key.Enter, PhysicalKey.Enter);
            dialog.Box.CaretIndex = 3;
            dialog.Type("x");
            return (dialog.Box.Text, dialog.Pipeline.SentComment);
        });

        await Assert.That(text).IsEqualTo("@Roxbin Sample ");
        await Assert.That(sent).IsEqualTo(text);
    }

    [Test]
    [Arguments(1000, 800, 1)]
    [Arguments(900, 600, 7)]
    [Arguments(900, 480, 1)]
    public async Task The_list_stays_inside_the_window(int width, int height, int lines)
    {
        var (list, window, caretTop) = await OnUi(() =>
        {
            using var dialog = new Dialog(width, height);
            dialog.Box.Text = string.Concat(Enumerable.Repeat("line\n", lines - 1));
            dialog.Box.CaretIndex = dialog.Box.Text.Length;
            dialog.Run();
            dialog.Type("@");
            var origin = dialog.List.TranslatePoint(default, dialog.Window)!.Value;
            var presenter = dialog.Box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Single();
            var at = presenter.TranslatePoint(presenter.TextLayout.HitTestTextPosition(dialog.Box.Text!.Length - 1).Position, dialog.Window)!.Value;
            return (new Rect(origin, dialog.List.Bounds.Size), dialog.Window.ClientSize, at.Y);
        });

        await Assert.That(list.Width).IsGreaterThan(0);
        await Assert.That(list.Height).IsGreaterThan(0);
        await Assert.That(list.Left).IsGreaterThanOrEqualTo(0);
        await Assert.That(list.Top).IsGreaterThanOrEqualTo(0);
        await Assert.That(list.Right).IsLessThanOrEqualTo(window.Width);
        await Assert.That(list.Bottom).IsLessThanOrEqualTo(window.Height);
        // It never covers the line being typed.
        await Assert.That(list.Bottom <= caretTop || list.Top > caretTop).IsTrue();
    }
}
