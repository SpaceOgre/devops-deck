using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Panes;

/// <summary>
/// A held action key acts once (the review of #93): the system repeats a held key's key-down without its key-up, and the
/// key router swallows those repeats for an action key, while j/k and the arrows keep repeating. In a real (headless)
/// window, through <see cref="ListKeyboard"/> and <see cref="KeyRepeat"/>.
/// </summary>
public class KeyRepeatTests
{
    [Test]
    public async Task A_held_action_key_starts_its_action_once_and_moving_keys_still_repeat()
    {
        var started = await HeadlessApp.RunAsync(() =>
        {
            var page = new RecordingPage();
            page.Panes.Focus(Pane.List);
            var focusable = new Button { Content = "row" };
            var list = new PaneFrame { Content = focusable };
            var frame = new PaneFrame { Content = new Button { Content = "detail" } };
            var root = new DockPanel { Children = { list, frame } };
            DockPanel.SetDock(list, Dock.Left);
            ListKeyboard.Attach(root, () => page, () => new PaneKeyMap("Task 4101", WorkItemKeyboard.Kind, [WorkItemKeyboard.Kind]), list, frame);
            var window = new Window { Width = 800, Height = 600, Content = root };
            KeyRepeat.Attach(window);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            focusable.Focus();

            // T held: one key-down, then three repeats (key-downs without a key-up); then released and pressed again.
            for (var i = 0; i < 4; i++)
            {
                window.KeyPress(Key.T, RawInputModifiers.None, PhysicalKey.T, "t");
            }

            window.KeyRelease(Key.T, RawInputModifiers.None, PhysicalKey.T, "t");
            window.KeyPress(Key.T, RawInputModifiers.None, PhysicalKey.T, "t");
            window.KeyRelease(Key.T, RawInputModifiers.None, PhysicalKey.T, "t");

            // S held (Move to sprint, sent at once when the story has no open child): once.
            for (var i = 0; i < 3; i++)
            {
                window.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
            }

            window.KeyRelease(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");

            // j held: every repeat moves.
            for (var i = 0; i < 3; i++)
            {
                window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
            }

            window.KeyRelease(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
            Dispatcher.UIThread.RunJobs();
            window.Close();
            return Task.FromResult(page.Started.ToList());
        });

        await Assert.That(started).IsEquivalentTo(["next-state", "next-state", "move-to-sprint", "move 1", "move 1", "move 1"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    // The page the router acts on, recording every action and move.
    private sealed class RecordingPage : IPanePage
    {
        public List<string> Started { get; } = [];

        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "Task 4101";

        public IPaneSubject? Subject => null;

        public IPaneLinks? Links => null;

        public object? MoveSelection(int delta)
        {
            Started.Add($"move {delta}");
            return null;
        }

        public bool StartAction(string name)
        {
            Started.Add(name);
            return true;
        }
    }
}
