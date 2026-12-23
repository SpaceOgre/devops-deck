using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The diff's find row and Ctrl+F against the page's keys, in a real (headless) window: no key pressed in the find row
/// (its text box, the match case box, the previous and next buttons) starts an action, Ctrl+B alone hides the list as from any
/// text box; Ctrl+F in the box keeps what was
/// typed; Ctrl+F in a comment being written stays the comment's; a click on a line number picks no word; and Ctrl+F on a
/// file whose diff does not show goes to the list's filter.
/// </summary>
public class DiffFindKeysTests
{
    // Keys that are actions on a pull request's diff (approve, new comment, vote, the tree, tabs, Whole file, viewed).
    private static readonly (Key Key, RawInputModifiers Modifiers, PhysicalKey Physical, string Text)[] _actionKeys =
    [
        (Key.A, RawInputModifiers.None, PhysicalKey.A, "a"),
        (Key.N, RawInputModifiers.None, PhysicalKey.N, "n"),
        (Key.V, RawInputModifiers.None, PhysicalKey.V, "v"),
        (Key.B, RawInputModifiers.None, PhysicalKey.B, "b"),
        (Key.D1, RawInputModifiers.None, PhysicalKey.Digit1, "1"),
        (Key.D4, RawInputModifiers.None, PhysicalKey.Digit4, "4"),
        (Key.W, RawInputModifiers.Shift, PhysicalKey.W, "W"),
        (Key.V, RawInputModifiers.Shift, PhysicalKey.V, "V"),
        (Key.J, RawInputModifiers.Shift, PhysicalKey.J, "J"),
    ];

    [Test]
    public async Task No_key_in_the_find_row_starts_an_action_and_ctrl_F_there_keeps_what_was_typed()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var page = new RecordingPage(detail);
            page.Panes.Focus(Pane.Detail);
            var view = new PullRequestDetailView { DataContext = detail };
            var list = new PaneFrame { Content = new Button { Content = "row" } };
            var frame = new PaneFrame { Content = view };
            var root = new DockPanel { Children = { list, frame } };
            DockPanel.SetDock(list, Dock.Left);
            ListKeyboard.Attach(root, () => page, () => new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]), list, frame);
            var window = new Window { Width = 1440, Height = 900, Content = root };
            window.Show();
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            detail.StartAction("open-file:/src/Export/ExportWorker.cs");
            await detail.AllLoaded;
            Layouts.Settle(window);
            view.GetVisualDescendants().OfType<DiffView>().Single(d => d.IsEffectivelyVisible).Focus();

            // Ctrl+F, then "Retr" typed; Ctrl+F again in the box keeps it (selected, not replaced by a word).
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            window.KeyTextInput("Retr");
            Layouts.Settle(window);
            detail.FileDiff.Find.PickWord("budget");
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var box = view.GetVisualDescendants().OfType<FindBox>().Single(f => f.IsEffectivelyVisible);
            var keptText = detail.FileDiff.Find.FindText;
            var selectedAll = box.Box is { } text && text.SelectionStart == 0 && text.SelectionEnd == (text.Text?.Length ?? -1);
            var stillInBox = box.IsKeyboardFocusWithin;

            // Every action key, on each control of the find row: nothing starts, the diff stays as it was.
            var controls = new List<(string Name, InputElement Control)> { ("text box", box.Box!) };
            controls.AddRange(box.GetVisualDescendants().OfType<CheckBox>().Select(c => ("match case", (InputElement)c)));
            controls.AddRange(box.GetVisualDescendants().OfType<Button>().Select(b => (b.Name ?? "button", (InputElement)b)));
            var started = new List<string>();
            foreach (var (name, control) in controls)
            {
                control.Focus(NavigationMethod.Tab);
                Layouts.Settle(window);
                foreach (var (key, modifiers, physical, typed) in _actionKeys)
                {
                    page.Started.Clear();
                    window.KeyPress(key, modifiers, physical, typed);
                    window.KeyRelease(key, modifiers, physical, typed);
                    Layouts.Settle(window);
                    started.AddRange(page.Started.Select(s => $"{name}: {key} {modifiers} started {s}"));
                }
            }

            var unchanged = detail.IsDiffOpen && detail.Tab == PullRequestTab.Files && !detail.FileDiff.WholeFile
                && detail.FileDiff.Viewed == FileViewedState.NotViewed && !detail.IsFileTreeFocused;

            // Ctrl+B is the one key the find row gives on, as every text box does: it hides the list, and shows it again.
            box.Box!.Focus(NavigationMethod.Tab);
            Layouts.Settle(window);
            window.KeyPress(Key.B, RawInputModifiers.Control, PhysicalKey.B, null);
            Layouts.Settle(window);
            var listHidden = page.Panes.IsListHidden;
            box.Box!.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.B, RawInputModifiers.Control, PhysicalKey.B, null);
            Layouts.Settle(window);
            var listShown = !page.Panes.IsListHidden;

            // Esc on the match case box closes the find row too.
            controls[1].Control.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var result = (keptText, selectedAll, stillInBox, controls.Count, started, unchanged, listHidden, listShown, closed: !detail.FileDiff.Find.IsFindOpen);
            window.Close();
            return result;
        });

        await Assert.That(seen.keptText).IsEqualTo("Retr");
        await Assert.That(seen.selectedAll).IsTrue();
        await Assert.That(seen.stillInBox).IsTrue();
        await Assert.That(seen.Count).IsGreaterThanOrEqualTo(4);
        await Assert.That(seen.started).IsEmpty();
        await Assert.That(seen.unchanged).IsTrue();
        await Assert.That(seen.listHidden).IsTrue();
        await Assert.That(seen.listShown).IsTrue();
        await Assert.That(seen.closed).IsTrue();
    }

    [Test]
    public async Task Ctrl_F_and_F3_in_another_text_box_inside_the_diff_stay_that_box_s()
    {
        // Comments are typed in the action dialog today, outside the diff; any text box inside it (a reply written under a
        // thread) keeps Ctrl+F and F3, so one is put in the diff's own panel here.
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var diff = new FileDiffViewModel(new Host(), DiffMode.Unified);
            diff.Show(Host.File, 0, 1);
            await diff.Load.Loaded;
            var view = new FileDiffView { DataContext = diff };
            var window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            Layouts.Settle(window);
            var editor = new TextBox { AcceptsReturn = true };
            ((DockPanel)view.Content!).Children.Insert(0, editor);
            DockPanel.SetDock(editor, Dock.Top);
            Layouts.Settle(window);
            editor.Focus(NavigationMethod.Tab);
            window.KeyTextInput("Looks right");
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            window.KeyPress(Key.F3, RawInputModifiers.None, PhysicalKey.F3, null);
            Layouts.Settle(window);
            var result = (inEditor: editor.IsKeyboardFocusWithin, findOpen: diff.Find.IsFindOpen, text: editor.Text);
            window.Close();
            return result;
        });

        await Assert.That(seen.inEditor).IsTrue();
        await Assert.That(seen.findOpen).IsFalse();
        await Assert.That(seen.text).IsEqualTo("Looks right");
    }

    [Test]
    public async Task A_click_on_a_line_number_picks_no_word_and_one_on_the_text_does()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var diff = new FileDiffViewModel(new Host(), DiffMode.Unified);
            diff.Show(Host.File, 0, 1);
            await diff.Load.Loaded;
            var view = new FileDiffView { DataContext = diff };
            var window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            Layouts.Settle(window);
            var control = view.GetVisualDescendants().OfType<DiffView>().Single();
            var row = diff.Layout!.RowOf(new DiffPosition(DiffSide.Right, 30));
            var columns = control.ColumnsAt(control.Bounds.Width);
            var y = control.RowTop(row) + (control.RowHeight / 2);

            // Line 30 starts with "retryBudget" at column 0: a click on its new line number.
            var onNumber = control.TranslatePoint(new Point(columns.UnifiedText.X - (control.CharWidth * 3), y), window)!.Value;
            window.MouseDown(onNumber, MouseButton.Left);
            window.MouseUp(onNumber, MouseButton.Left);
            Layouts.Settle(window);
            var afterNumber = diff.Find.MatchWord;
            var cursorMoved = diff.CursorRow == row;

            var onText = control.TranslatePoint(new Point(columns.UnifiedText.X + (control.CharWidth * 3.5), y), window)!.Value;
            window.MouseDown(onText, MouseButton.Left);
            window.MouseUp(onText, MouseButton.Left);
            Layouts.Settle(window);
            var afterText = diff.Find.MatchWord;
            window.Close();
            return (afterNumber, cursorMoved, afterText);
        });

        await Assert.That(seen.afterNumber).IsNull();
        await Assert.That(seen.cursorMoved).IsTrue();
        await Assert.That(seen.afterText).IsEqualTo("retryBudget");
    }

    [Test]
    public async Task Ctrl_F_on_a_file_whose_diff_does_not_show_goes_to_the_list_filter()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test);
            window.Show();
            shell.Start(PullRequestsFeature.PageKey);
            await shell.WhenIdleAsync();
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            shell.StartAction("open-file:/docs/images/retry-budget-states.png");
            await shell.WhenIdleAsync();
            Layouts.Settle(window);
            var detail = ((PullRequestsViewModel)shell.CurrentPage!).Panel.Detail;
            var shown = detail.FileDiff.IsShown;

            // The keyboard in the diff's header (its Close button), the detail pane focused: Ctrl+F.
            var diffView = window.GetVisualDescendants().OfType<FileDiffView>().Single(v => v.IsEffectivelyVisible);
            diffView.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.IsEnabled).Focus(NavigationMethod.Tab);
            shell.Panes.Focus(Pane.Detail);
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            var result = (shown, detail.IsDiffOpen, findOpen: detail.FileDiff.Find.IsFindOpen, focusedName: focused?.Name);
            window.Close();
            return result;
        });

        await Assert.That(seen.shown).IsFalse();
        await Assert.That(seen.IsDiffOpen).IsTrue();
        await Assert.That(seen.findOpen).IsFalse();
        await Assert.That(seen.focusedName).IsEqualTo("SearchBox");
    }

    // 60 unindented lines; line 30 starts with "retryBudget" at column 0 and is changed.
    private sealed class Host : IFileDiffHost
    {
        public static readonly ChangedFile File = new("/src/Export/RetryBudget.cs", FileChangeKind.Edited, null);

        public Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken)
        {
            var old = Enumerable.Range(1, 60).Select(i => $"// line {i}").ToArray();
            old[29] = "retryBudget.Spend(1);";
            var @new = (string[])old.Clone();
            @new[29] = "retryBudget.Spend(tenant, 1);";
            return Task.FromResult(LoadFileDiff.Compare(
                file, Encoding.UTF8.GetBytes(string.Join("\n", old) + "\n"), Encoding.UTF8.GetBytes(string.Join("\n", @new) + "\n"), 2, CancellationToken.None));
        }

        public bool MoveFile(int delta) => false;

        public void CloseDiff()
        {
        }

        public Task CopyPathAsync(ChangedFile file) => Task.CompletedTask;

        public Task OpenInBrowserAsync(ChangedFile file) => Task.CompletedTask;

        public void SaveMode(DiffMode mode)
        {
        }

        public void SelectThread(ThreadRow thread)
        {
        }

        public void CommentOnLine()
        {
        }

        public void Shown()
        {
        }
    }

    // The page the router acts on, recording every action and move it is given.
    private sealed class RecordingPage(PullRequestDetailViewModel detail) : IPanePage
    {
        public List<string> Started { get; } = [];

        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "!4821";

        public IPaneSubject? Subject => null;

        public IPaneLinks? Links => detail.PaneLinks;

        public object? MoveSelection(int delta)
        {
            Started.Add($"move {delta}");
            return null;
        }

        public bool StartAction(string name)
        {
            Started.Add(name);
            return detail.StartAction(name);
        }
    }
}
