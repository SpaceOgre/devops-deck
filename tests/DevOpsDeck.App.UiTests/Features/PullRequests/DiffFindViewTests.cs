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
/// The diff's matching word, find box, marks strip and Whole file in a real (headless) window: a click in a word or a
/// selection of one highlights it and a selection over two lines does not; Ctrl+F puts the keyboard in the find box,
/// typing stays there (no single-key action runs), Enter and F3 move, Esc closes it and gives the keys back to the diff,
/// then Esc clears the word, then goes back to the files; the strip draws a folded place at its gap and a click opens it.
/// </summary>
public class DiffFindViewTests
{
    private static readonly ChangedFile _file = new("/src/Export/RetryBudget.cs", FileChangeKind.Edited, null);

    // 60 lines; "retryBudget" on line 5 (folded away), on the changed line 30 and on line 55 (folded away).
    private static LoadedFileDiff Sample()
    {
        var old = Enumerable.Range(1, 60).Select(i => $"    // line {i}").ToArray();
        old[4] = "    var retryBudget = new Budget();";
        old[29] = "    retryBudget.Spend(1);";
        old[54] = "    return retryBudget;";
        var @new = (string[])old.Clone();
        @new[29] = "    retryBudget.Spend(tenant, 1);";
        return LoadFileDiff.Compare(
            _file, Encoding.UTF8.GetBytes(string.Join("\n", old) + "\n"), Encoding.UTF8.GetBytes(string.Join("\n", @new) + "\n"), 2, CancellationToken.None);
    }

    private sealed class Host : IFileDiffHost
    {
        public Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken) => Task.FromResult(Sample());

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

    // Where a line's character is in the window: the unified text column, the row's middle.
    private static Point At(Window window, DiffView view, int row, int column)
    {
        var columns = view.ColumnsAt(view.Bounds.Width);
        var charWidth = view.CharWidth;
        var local = new Point(columns.UnifiedText.X + (column * charWidth) + (charWidth / 2), view.RowTop(row) + (view.RowHeight / 2));
        return view.TranslatePoint(local, window) ?? default;
    }

    [Test]
    public async Task A_click_in_a_word_or_a_selection_of_one_highlights_it_and_a_selection_over_two_lines_does_not()
    {
        var (afterClick, afterSelection, afterTwoLines, drawn) = await HeadlessApp.RunAsync(async () =>
        {
            using var diff = new FileDiffViewModel(new Host(), DiffMode.Unified);
            diff.Show(_file, 0, 1);
            await diff.Load.Loaded;
            var view = new FileDiffView { DataContext = diff };
            var window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            Layouts.Settle(window);
            var control = view.GetVisualDescendants().OfType<DiffView>().Single();
            var row = diff.Layout!.RowOf(new DiffPosition(DiffSide.Right, 30));

            // A click in "retryBudget" (columns 4 to 14 of the added line 30).
            var inWord = At(window, control, row, 8);
            window.MouseDown(inWord, MouseButton.Left);
            window.MouseUp(inWord, MouseButton.Left);
            Layouts.Settle(window);
            var clicked = diff.Find.MatchWord;

            // A selection of exactly "Spend" (columns 16 to 21).
            window.MouseDown(At(window, control, row, 16) - new Point(3, 0), MouseButton.Left);
            window.MouseMove(At(window, control, row, 20) + new Point(3, 0));
            window.MouseUp(At(window, control, row, 20) + new Point(3, 0), MouseButton.Left);
            Layouts.Settle(window);
            var selected = diff.Find.MatchWord;
            var drawnMatches = control.WordMatches?.Count ?? 0;

            // A selection from line 29 over to line 30: no word.
            window.MouseDown(At(window, control, row - 2, 6), MouseButton.Left);
            window.MouseMove(At(window, control, row, 8));
            window.MouseUp(At(window, control, row, 8), MouseButton.Left);
            Layouts.Settle(window);
            var twoLines = diff.Find.MatchWord;
            window.Close();
            return (clicked, selected, twoLines, drawnMatches);
        });

        await Assert.That(afterClick).IsEqualTo("retryBudget");
        await Assert.That(afterSelection).IsEqualTo("Spend");
        await Assert.That(drawn).IsEqualTo(2);
        await Assert.That(afterTwoLines).IsNull();
    }

    [Test]
    public async Task Ctrl_F_types_in_the_box_Enter_and_F3_move_and_Esc_gives_the_keys_back_then_clears_the_word_then_closes()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var page = new Page(detail);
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
            var control = view.GetVisualDescendants().OfType<DiffView>().Single(d => d.IsEffectivelyVisible);
            control.Focus();
            detail.StartAction("word:budget");

            // Ctrl+F: the box, with the word in it, selected; typing replaces it and runs no key ("1" would be a tab).
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var inBox = window.FocusManager?.GetFocusedElement() is TextBox { Name: FindBox.PartText };
            var prefilled = detail.FileDiff.Find.FindText;
            window.KeyTextInput("Retry");
            window.KeyPress(Key.D1, RawInputModifiers.None, PhysicalKey.Digit1, "1");
            window.KeyTextInput("1");
            window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
            window.KeyTextInput("j");
            window.KeyPress(Key.W, RawInputModifiers.Shift, PhysicalKey.W, "W");
            window.KeyTextInput("W");
            Layouts.Settle(window);
            // 1 would be the Overview tab, Shift+W Whole file: neither ran (the cursor moves to the first match, on purpose).
            var stillDiff = detail.IsDiffOpen && detail.Tab == PullRequestTab.Files && !detail.FileDiff.WholeFile;
            var typed = detail.FileDiff.Find.FindText;
            detail.FileDiff.Find.FindText = "budget";
            var first = detail.FileDiff.Find.FindCountText;
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            var afterEnter = detail.FileDiff.Find.FindCountText;
            window.KeyPress(Key.F3, RawInputModifiers.Shift, PhysicalKey.F3, null);
            var afterShiftF3 = detail.FileDiff.Find.FindCountText;

            // Esc: the box closes and the diff has the keys; F3 there opens it again; Esc, Esc clears the word, Esc goes back.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var closed = !detail.FileDiff.Find.IsFindOpen;
            var focusOnDiff = ReferenceEquals(window.FocusManager?.GetFocusedElement(), control);
            window.KeyPress(Key.F3, RawInputModifiers.None, PhysicalKey.F3, null);
            Layouts.Settle(window);
            var reopened = detail.FileDiff.Find.IsFindOpen;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var wordBefore = detail.FileDiff.Find.MatchWord;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            var wordAfter = detail.FileDiff.Find.MatchWord;
            var openBeforeLast = detail.IsDiffOpen;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            var result = (inBox, prefilled, typed, stillDiff, first, afterEnter, afterShiftF3, closed, focusOnDiff, reopened, wordBefore, wordAfter, openBeforeLast, detail.IsDiffOpen);
            window.Close();
            return result;
        });

        await Assert.That(seen.inBox).IsTrue();
        await Assert.That(seen.prefilled).IsEqualTo("budget");
        await Assert.That(seen.typed).IsEqualTo("Retry1jW");
        await Assert.That(seen.stillDiff).IsTrue();
        await Assert.That(seen.afterEnter).IsNotEqualTo(seen.first);
        await Assert.That(seen.afterShiftF3).IsEqualTo(seen.first);
        await Assert.That(seen.closed).IsTrue();
        await Assert.That(seen.focusOnDiff).IsTrue();
        await Assert.That(seen.reopened).IsTrue();
        await Assert.That(seen.wordBefore).IsEqualTo("budget");
        await Assert.That(seen.wordAfter).IsNull();
        await Assert.That(seen.openBeforeLast).IsTrue();
        await Assert.That(seen.Item14).IsFalse();
    }

    [Test]
    public async Task The_strip_draws_a_folded_place_at_its_gap_and_a_click_on_it_opens_the_region()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var diff = new FileDiffViewModel(new Host(), DiffMode.Unified);
            diff.Show(_file, 0, 1);
            await diff.Load.Loaded;
            var view = new FileDiffView { DataContext = diff };
            var window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            Layouts.Settle(window);
            diff.Find.PickWord("retryBudget");
            Layouts.Settle(window);
            var control = view.GetVisualDescendants().OfType<DiffView>().Single();
            var strip = view.GetVisualDescendants().OfType<DiffMarkStrip>().Single();
            var folded = diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.Word && m.At == new DiffPosition(DiffSide.Right, 55));
            var gapRow = folded.Row;
            var isGap = diff.Layout!.Rows[gapRow].Kind == DiffRowKind.Gap;
            var rect = strip.RectOf(folded)!.Value;
            var expectedTop = control.RowTop(gapRow) * strip.Bounds.Height / control.Bounds.Height;
            var change = strip.RectOf(diff.Find.Marks.First(m => m.Kind == DiffMarkKind.Added))!.Value;

            window.MouseDown(strip.TranslatePoint(rect.Center, window)!.Value, MouseButton.Left);
            window.MouseUp(strip.TranslatePoint(rect.Center, window)!.Value, MouseButton.Left);
            Layouts.Settle(window);
            var opened = !diff.Layout!.IsHidden(new DiffPosition(DiffSide.Right, 55));
            var cursorThere = diff.CursorRow == diff.Layout!.RowOf(new DiffPosition(DiffSide.Right, 55));

            // Whole file: every row drawn, no gap; the button shows it is on.
            var wholeButton = view.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, diff.ToggleWholeFileCommand));
            wholeButton.Command!.Execute(null);
            Layouts.Settle(window);
            var whole = !control.Layout!.HasGaps && control.Layout.Rows.Count >= 60 && wholeButton.Classes.Contains("active");
            window.Close();
            return (isGap, top: rect.Top, expectedTop, changeTop: change.Top, opened, cursorThere, whole);
        });

        await Assert.That(seen.isGap).IsTrue();
        await Assert.That(Math.Abs(seen.top - seen.expectedTop)).IsLessThan(1.5);
        await Assert.That(seen.top).IsGreaterThan(seen.changeTop);
        await Assert.That(seen.opened).IsTrue();
        await Assert.That(seen.cursorThere).IsTrue();
        await Assert.That(seen.whole).IsTrue();
    }

    private sealed class Page(PullRequestDetailViewModel detail) : IPanePage
    {
        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "!4821";

        public IPaneSubject? Subject => null;

        public IPaneLinks? Links => detail.PaneLinks;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => detail.StartAction(name);
    }
}
