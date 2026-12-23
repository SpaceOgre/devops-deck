using System.Text;
using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Panes;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The matching word and the find box in a file's diff, on the view model: what a word highlights (both sides, folded
/// lines too), Ctrl+Shift+Down / Up and F3 going to places in collapsed regions (opening them), the count, match case,
/// side by side, the marks beside the scroll bar, another file, and Esc's order (find, then the word, then the files).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DiffFindTests
{
    private static readonly ChangedFile _file = new("/src/Export/RetryBudget.cs", FileChangeKind.Edited, null);
    private static readonly ChangedFile _other = new("/src/Export/TenantBudget.cs", FileChangeKind.Edited, null);

    // 60 lines; "retryBudget" on line 5 (in a gap), on the changed line 30 (both sides) and on line 55 (in a gap).
    private static LoadedFileDiff Sample(ChangedFile file)
    {
        var old = Enumerable.Range(1, 60).Select(i => $"    // line {i}").ToArray();
        old[4] = "    var retryBudget = new Budget();";
        old[29] = "    retryBudget.Spend(1);";
        old[54] = "    return retryBudget;";
        var @new = (string[])old.Clone();
        @new[29] = "    retryBudget.Spend(tenant, 1);";
        return LoadFileDiff.Compare(
            file, Encoding.UTF8.GetBytes(string.Join("\n", old) + "\n"), Encoding.UTF8.GetBytes(string.Join("\n", @new) + "\n"), 2, CancellationToken.None);
    }

    private sealed class Host(Func<ChangedFile, Task<LoadedFileDiff>>? load = null) : IFileDiffHost
    {
        public bool Closed { get; private set; }

        public Task<LoadedFileDiff> LoadAsync(ChangedFile file, CancellationToken cancellationToken) => load?.Invoke(file) ?? Task.FromResult(Sample(file));

        public bool MoveFile(int delta) => false;

        public void CloseDiff() => Closed = true;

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

    private static LoadedFileDiff Compare(ChangedFile file, string[] old, string[] @new) =>
        LoadFileDiff.Compare(
            file, Encoding.UTF8.GetBytes(string.Join("\n", old) + "\n"), Encoding.UTF8.GetBytes(string.Join("\n", @new) + "\n"), 2, CancellationToken.None);

    private static async Task<FileDiffViewModel> ShowAsync(Func<ChangedFile, LoadedFileDiff> sample)
    {
        var diff = new FileDiffViewModel(new Host(f => Task.FromResult(sample(f))), DiffMode.Unified);
        diff.Show(_file, 0, 1);
        await diff.Load.Loaded;
        return diff;
    }

    private static ThreadRow Row(PullRequestThread thread)
    {
        var pipeline = new DevOpsDeck.App.Shared.Actions.ActionPipeline();
        var none = new DevOpsDeck.App.Shared.Actions.BoundActions<ThreadSubject>(pipeline, () => null);
        var action = none.Add(PullRequestActions.Reply, null, (Func<ThreadSubject, DevOpsDeck.App.Shared.Actions.ActionRequest>)(_ => null!));
        return new ThreadRow(thread, DateTimeOffset.UnixEpoch, new CommentRendering(null, new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })), action, action, action);
    }

    private static async Task<(FileDiffViewModel Diff, Host Host)> ShowAsync()
    {
        var host = new Host();
        var diff = new FileDiffViewModel(host, DiffMode.Unified);
        diff.Show(_file, 0, 2);
        await diff.Load.Loaded;
        return (diff, host);
    }

    private static DiffPosition Right(int line) => new(DiffSide.Right, line);

    [Test]
    public async Task A_word_highlights_every_place_and_esc_clears_it_before_going_back()
    {
        var (diff, host) = await ShowAsync();
        using var owned = diff;
        var layout = diff.Layout!;
        await Assert.That(layout.IsHidden(Right(5))).IsTrue();
        await Assert.That(layout.IsHidden(Right(55))).IsTrue();

        diff.Find.PickWord("retryBudget");

        await Assert.That(diff.Find.MatchWord).IsEqualTo("retryBudget");
        await Assert.That(diff.Find.WordMatches.Count).IsEqualTo(4);
        await Assert.That(diff.Find.Marks.Count(m => m.Kind == DiffMarkKind.Word)).IsEqualTo(4);
        await Assert.That(diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.Word && m.At == Right(55)).Row).IsEqualTo(layout.RowOf(Right(55)));

        // Whitespace, punctuation, one letter: no word.
        diff.Find.PickWord("x");
        await Assert.That(diff.Find.MatchWord).IsNull();
        diff.Find.PickWord("retryBudget");

        // Esc: the word first, then back to the files.
        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(diff.Find.MatchWord).IsNull();
        await Assert.That(diff.Find.Marks.Any(m => m.Kind == DiffMarkKind.Word)).IsFalse();
        await Assert.That(host.Closed).IsFalse();
        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(host.Closed).IsTrue();
    }

    [Test]
    public async Task Ctrl_shift_down_goes_to_the_next_place_and_opens_its_region_round()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        await Assert.That(PullRequestKeyboard.ActionFor(Key.Down, KeyModifiers.Control | KeyModifiers.Shift)).IsEqualTo(PullRequestActions.NextWord.Name);
        await Assert.That(PullRequestKeyboard.ActionFor(Key.Up, KeyModifiers.Control | KeyModifiers.Shift)).IsEqualTo(PullRequestActions.PreviousWord.Name);
        await Assert.That(diff.Find.MoveWord(1)).IsFalse();
        diff.Find.PickWord("retryBudget");

        // The cursor starts on the first change (the removed line 30): the next place is the added line 30.
        var moved = new List<DiffMatchTarget>();
        diff.Find.MatchScrollRequested += (_, target) => moved.Add(target);
        await Assert.That(diff.Find.MoveWord(1)).IsTrue();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(30)));
        await Assert.That(diff.Find.MoveWord(1)).IsTrue();
        await Assert.That(diff.Layout!.IsHidden(Right(55))).IsFalse();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(55)));
        await Assert.That(diff.Find.MoveWord(1)).IsTrue();
        await Assert.That(diff.Layout!.IsHidden(Right(5))).IsFalse();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(5)));
        await Assert.That(moved.Last()).IsEqualTo(new DiffMatchTarget(diff.Layout!.RowOf(Right(5)), null, 8, 11));
        await Assert.That(diff.Find.MoveWord(-1)).IsTrue();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(55)));
    }

    [Test]
    public async Task Find_starts_with_the_word_counts_moves_round_and_opens_regions()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        var focus = 0;
        diff.Find.FindFocusRequested += (_, _) => focus++;
        diff.Find.PickWord("retryBudget");

        diff.Find.OpenFind();

        await Assert.That(diff.Find.IsFindOpen).IsTrue();
        await Assert.That(focus).IsEqualTo(1);
        await Assert.That(diff.Find.FindText).IsEqualTo("retryBudget");
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(4);

        // From the cursor (the first change): the removed line 30 is the second place.
        await Assert.That(diff.Find.FindCountText).IsEqualTo("2 of 4");
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        await Assert.That(diff.Find.FindCountText).IsEqualTo("3 of 4");
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        await Assert.That(diff.Find.FindCountText).IsEqualTo("4 of 4");
        await Assert.That(diff.Layout!.IsHidden(Right(55))).IsFalse();
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        await Assert.That(diff.Find.FindCountText).IsEqualTo("1 of 4");
        await Assert.That(diff.Layout!.IsHidden(Right(5))).IsFalse();
        await Assert.That(diff.Find.Marks.Count(m => m.Kind == DiffMarkKind.Find)).IsEqualTo(3);
        await Assert.That(diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.CurrentFind).At).IsEqualTo(Right(5));

        // Case is ignored unless asked.
        diff.Find.FindText = "RETRYBUDGET";
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(4);
        diff.Find.FindMatchCase = true;
        await Assert.That(diff.Find.FindCountText).IsEqualTo("No matches");
        await Assert.That(diff.Find.MoveFind(1)).IsFalse();
        diff.Find.FindMatchCase = false;
        diff.Find.FindText = "spend(";
        await Assert.That(diff.Find.FindCountText).IsEqualTo("1 of 2");
    }

    [Test]
    public async Task Esc_closes_find_first_then_clears_the_word_then_goes_back()
    {
        var (diff, host) = await ShowAsync();
        using var owned = diff;
        var closed = 0;
        diff.Find.FindClosed += (_, _) => closed++;
        diff.Find.PickWord("retryBudget");
        diff.Find.OpenFind();
        diff.Find.FindText = "line";

        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(diff.Find.IsFindOpen).IsFalse();
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(0);
        await Assert.That(closed).IsEqualTo(1);
        await Assert.That(diff.Find.Marks.Any(m => m.Kind is DiffMarkKind.Find or DiffMarkKind.CurrentFind)).IsFalse();
        await Assert.That(diff.Find.MatchWord).IsEqualTo("retryBudget");

        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(diff.Find.MatchWord).IsNull();
        await Assert.That(host.Closed).IsFalse();
        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(host.Closed).IsTrue();

        // F3 with the box closed opens it again, with what it had.
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        await Assert.That(diff.Find.IsFindOpen).IsTrue();
        await Assert.That(diff.Find.FindText).IsEqualTo("line");
    }

    [Test]
    public async Task Side_by_side_finds_on_both_sides_and_a_selection_on_one_line_starts_the_find()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        diff.AvailableWidth = 1000;
        diff.SetMode(DiffMode.SideBySide);
        var changed = diff.Layout!.RowOf(Right(30));
        diff.SelectedRange = new DiffTextRange(changed, 4, changed, 15, DiffSide.Left);

        diff.Find.OpenFind();

        await Assert.That(diff.Find.FindText).IsEqualTo("retryBudget");
        await Assert.That(diff.Find.FindMatches.All.Count(m => diff.Layout!.RowOf(m.Position) == changed)).IsEqualTo(2);
        await Assert.That(diff.Find.FindMatches.All.Select(m => m.Side).Distinct().Count()).IsEqualTo(2);
        await Assert.That(diff.Find.FindCountText).IsEqualTo("2 of 4");

        // Back to unified: searched again in that order; the count stays right.
        diff.SetMode(DiffMode.Unified);
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(4);
        await Assert.That(diff.Layout!.Mode).IsEqualTo(DiffMode.Unified);
    }

    [Test]
    public async Task A_mark_click_goes_to_its_line_opening_its_region()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        var scrolled = new List<int>();
        diff.ScrollRequested += (_, row) => scrolled.Add(row);
        diff.Find.PickWord("retryBudget");
        var hidden = diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.Word && m.At == Right(55));
        await Assert.That(diff.Layout!.Rows[hidden.Row].Kind).IsEqualTo(DiffRowKind.Gap);

        diff.Find.GoToMarkCommand.Execute(hidden);

        await Assert.That(diff.Layout!.IsHidden(Right(55))).IsFalse();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(55)));
        await Assert.That(scrolled.Last()).IsEqualTo(diff.Layout!.RowOf(Right(55)));

        // A change's mark: its row.
        var change = diff.Find.Marks.First(m => m.Kind == DiffMarkKind.Added);
        diff.Find.GoToMarkCommand.Execute(change);
        await Assert.That(diff.CursorRow).IsEqualTo(change.Row);
    }

    [Test]
    public async Task Another_file_keeps_the_find_box_searched_again_and_drops_the_word()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        diff.Find.PickWord("retryBudget");
        diff.Find.OpenFind();
        diff.Find.FindText = "Spend";

        diff.Show(_other, 1, 2);
        await diff.Load.Loaded;

        await Assert.That(diff.Find.MatchWord).IsNull();
        await Assert.That(diff.Find.IsFindOpen).IsTrue();
        await Assert.That(diff.Find.FindText).IsEqualTo("Spend");
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(2);
        await Assert.That(diff.Find.Marks.Count(m => m.Kind is DiffMarkKind.Find or DiffMarkKind.CurrentFind)).IsEqualTo(2);
    }

    [Test]
    public async Task Whole_file_and_find_show_every_place_without_a_gap()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        diff.ApplyWholeFile(true);
        diff.Find.OpenFind();
        diff.Find.FindText = "retryBudget";

        await Assert.That(diff.Layout!.HasGaps).IsFalse();
        await Assert.That(diff.Find.Marks.Where(m => m.Kind is DiffMarkKind.Find or DiffMarkKind.CurrentFind)
            .All(m => diff.Layout!.Rows[m.Row].Kind != DiffRowKind.Gap)).IsTrue();
    }

    [Test]
    public async Task Typing_searches_from_where_it_began_and_opens_regions_only_in_passing_until_the_user_settles()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        var line55 = Right(55);
        var line5 = Right(5);
        diff.Find.OpenFind();

        // "retu": only "return" on line 55, folded: shown, its region opened in passing.
        diff.Find.FindText = "retu";
        await Assert.That(diff.Find.FindMatches.All[diff.Find.CurrentFind].Line).IsEqualTo(54);
        await Assert.That(diff.Layout!.IsHidden(line55)).IsFalse();

        // Backspace to "ret": searched again from where the typing began (the first change, line 30), not from line 55;
        // line 55's region closes again.
        diff.Find.FindText = "ret";
        await Assert.That(diff.Find.FindMatches.All[diff.Find.CurrentFind].Line).IsEqualTo(29);
        await Assert.That(diff.Layout!.IsHidden(line55)).IsTrue();

        // "var r" is only on line 5 (folded): shown in passing; Enter settles there and its region stays.
        diff.Find.FindText = "var r";
        await Assert.That(diff.Layout!.IsHidden(line5)).IsFalse();
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        diff.Find.FindText = "return";
        await Assert.That(diff.Layout!.IsHidden(line5)).IsFalse();
        await Assert.That(diff.Layout!.IsHidden(line55)).IsFalse();

        // Esc on a place settles there too: line 55 stays open.
        diff.Find.CloseFind();
        await Assert.That(diff.Layout!.IsHidden(line55)).IsFalse();

        // Typing to nothing puts the cursor back where the typing began.
        diff.Find.OpenFind();
        var start = diff.CursorRow;
        diff.Find.FindText = "retu";
        diff.Find.FindText = "retuX";
        await Assert.That(diff.Find.FindMatches.Count).IsEqualTo(0);
        await Assert.That(diff.CursorRow).IsEqualTo(start);
    }

    [Test]
    public async Task Next_goes_to_a_second_place_on_the_caret_s_line_and_into_the_region_the_cursor_is_on()
    {
        var old = Enumerable.Range(1, 60).Select(i => $"// line {i}").ToArray();
        old[4] = "var retryBudget = 1;";
        old[29] = "Spend(1);";
        var @new = (string[])old.Clone();
        @new[29] = "Spend(retryBudget, retryBudget);";
        using var diff = await ShowAsync(f => Compare(f, old, @new));
        var row = diff.Layout!.RowOf(Right(30));

        // The cursor on the folded region that hides line 5: next is line 5, not line 30 under it.
        var gap = diff.Layout!.RowOf(Right(5));
        await Assert.That(diff.Layout!.Rows[gap].Kind).IsEqualTo(DiffRowKind.Gap);
        diff.PickLine(new DevOpsDeck.App.Shared.Design.Controls.DiffLineTarget(gap, null));
        diff.Find.PickWord("retryBudget");
        await Assert.That(diff.Find.MoveWord(1)).IsTrue();
        await Assert.That(diff.Find.WordMatches.All[diff.Find.CurrentWord].Line).IsEqualTo(4);

        diff.Find.ClearWord();

        // A click in the first "retryBudget" of "Spend(retryBudget, retryBudget)" (column 8): next is the second one there.
        row = diff.Layout!.RowOf(Right(30));
        diff.PickLine(new DevOpsDeck.App.Shared.Design.Controls.DiffLineTarget(row, null));
        diff.Find.PickWordAt(new DevOpsDeck.App.Shared.Design.Controls.DiffWordPick("retryBudget", row, null, 8));
        await Assert.That(diff.Find.MoveWord(1)).IsTrue();
        await Assert.That(diff.Find.WordMatches.All[diff.Find.CurrentWord]).IsEqualTo(new DiffMatch(DiffSide.Right, 29, 19, 11));

        // From the same caret, previous goes back round (line 5 is before line 30).
        diff.Find.PickWordAt(new DevOpsDeck.App.Shared.Design.Controls.DiffWordPick("retryBudget", row, null, 8));
        await Assert.That(diff.Find.MoveWord(-1)).IsTrue();
        await Assert.That(diff.Find.WordMatches.All[diff.Find.CurrentWord].Line).IsEqualTo(4);

        // The find box the same way.
        var again = diff.Layout!.RowOf(Right(30));
        diff.PickLine(new DevOpsDeck.App.Shared.Design.Controls.DiffLineTarget(again, null));
        diff.Find.PickWordAt(new DevOpsDeck.App.Shared.Design.Controls.DiffWordPick(null, again, null, 8));
        diff.Find.OpenFind();
        diff.Find.FindText = "retryBudget";
        await Assert.That(diff.Find.MoveFind(1)).IsTrue();
        await Assert.That(diff.Find.FindMatches.All[diff.Find.CurrentFind]).IsEqualTo(new DiffMatch(DiffSide.Right, 29, 19, 11));
    }

    [Test]
    public async Task Threads_above_the_rows_get_a_mark_at_the_top_and_a_folded_thread_s_mark_opens_its_region()
    {
        var (diff, _) = await ShowAsync();
        using var owned = diff;
        var comment = new ThreadComment(1, "Noor Sample", "Look here", null);

        // On an earlier version (a left anchor against another base) and on the file: above the first row.
        var earlier = new PullRequestThread(7, ThreadStatus.Active, _file.Path, 12, [comment])
        {
            Anchor = new DiffThreadAnchor(_file.Path, DiffSide.Left, 12, 1, 12, 5, 1, 2, 3),
        };
        var onLine = new PullRequestThread(8, ThreadStatus.Active, _file.Path, 55, [comment])
        {
            Anchor = new DiffThreadAnchor(_file.Path, DiffSide.Right, 55, 1, 55, 5, 1, 1, 3),
        };
        diff.SetThreads([Row(earlier), Row(onLine)], 3, null);

        var top = diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.Thread && m.Row == -1);
        var scrolled = new List<int>();
        diff.ThreadScrollRequested += (_, row) => scrolled.Add(row);
        diff.Find.GoToMarkCommand.Execute(top);
        await Assert.That(top.At).IsNull();
        await Assert.That(scrolled).IsEquivalentTo([-1]);

        // A thread's mark goes to its own line, which a folded region opens for.
        var mark = diff.Find.Marks.Single(m => m.Kind == DiffMarkKind.Thread && m.Row >= 0);
        await Assert.That(mark.At).IsEqualTo(Right(55));
        var folded = DiffMarks.Of(diff.Layout!, [(diff.Layout!.RowOf(Right(5)), Right(5))], DiffMatches.None, DiffMatches.None, -1).Single(m => m.Kind == DiffMarkKind.Thread);
        await Assert.That(diff.Layout!.IsHidden(Right(5))).IsTrue();
        diff.Find.GoToMarkCommand.Execute(folded);
        await Assert.That(diff.Layout!.IsHidden(Right(5))).IsFalse();
        await Assert.That(diff.CursorRow).IsEqualTo(diff.Layout!.RowOf(Right(5)));
    }

    [Test]
    public async Task At_the_size_limit_a_keystroke_searches_relayouts_and_marks_once_with_the_matches_capped()
    {
        // 20,000 lines a side (the viewer's cap), each with "retryBudget" twice, a change every 100 lines (many regions).
        var old = Enumerable.Range(1, 20_000).Select(i => $"    var v{i} = Spend(retryBudget, retryBudget, {i});").ToArray();
        var @new = (string[])old.Clone();
        for (var i = 50; i < @new.Length; i += 100)
        {
            @new[i] = $"    var v{i} = Spend(retryBudget, tenant);";
        }

        using var diff = await ShowAsync(f => Compare(f, old, @new));
        diff.Find.OpenFind();
        diff.Find.PickWord("retryBudget");
        await Assert.That(diff.Find.MarksToolTip).Contains("10000+ places");

        foreach (var text in new[] { "r", "re", "ret", "retr", "retry", "retryB", "retry", "retr" })
        {
            var built = diff.Find.MarksBuilt;
            diff.Find.FindText = text;
            await Assert.That(diff.Find.MarksBuilt - built).IsEqualTo(1);
            await Assert.That(diff.Find.FindMatches.IsCapped).IsTrue();
        }

        // Every keystroke: the search over both sides, the relayout of the region opened in passing (and closed), and one
        // marks build of at most 10,000 places: the work is bounded by the cap, not by the file. No wall-clock limit (it
        // measured about 30 to 80 ms, but failed under a loaded machine's full suite); the cap and the one build per
        // keystroke are what keep it fast.
        await Assert.That(diff.Find.FindMatches.IsCapped).IsTrue();
        await Assert.That(diff.Find.FindCountText).EndsWith("10000+");
    }

    [Test]
    public async Task Find_and_the_word_s_keys_do_nothing_while_a_diff_loads()
    {
        var loading = new TaskCompletionSource<LoadedFileDiff>();
        using var diff = new FileDiffViewModel(new Host(_ => loading.Task), DiffMode.Unified);
        diff.Show(_file, 0, 1);

        foreach (var action in new[] { PullRequestActions.FindInFile.Name, PullRequestActions.FindNext.Name, "find:retry", "word:retryBudget" })
        {
            await Assert.That(DiffFindActions.Start(diff, action)).IsFalse();
        }

        await Assert.That(diff.Find.IsFindOpen).IsFalse();
        loading.SetResult(Sample(_file));
        await diff.Load.Loaded;
        await Assert.That(DiffFindActions.Start(diff, PullRequestActions.FindInFile.Name)).IsTrue();
    }
}
