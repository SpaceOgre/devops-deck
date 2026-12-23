using System.Text;
using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// A changed file's diff in the pull request pane: what opening one reads (and what it does not read again), the
/// notes, the kinds of change, the caps, the mode and its fallback, the keys, and stopping a read for another file.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class FileDiffTests
{
    private static async Task<(DefaultFixtures Fixtures, TestServices Test, PullRequestPanel Panel)> OpenAsync()
    {
        var fixtures = new DefaultFixtures();
        var test = fixtures.Services();
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        panel.Detail.ShowTab(PullRequestTab.Files);
        await panel.Detail.AllLoaded;
        return (fixtures, test, panel);
    }

    private static FileRow File(PullRequestDetailViewModel detail, string path) =>
        detail.FileTree.FileRows.Single(f => f.Path == path);

    [Test]
    public async Task Opening_an_edited_file_reads_both_blobs_once_and_shows_its_changes()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var before = fixtures.Requests.Count;

        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;

        var asked = fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Count).IsEqualTo(2);
        await Assert.That(asked.All(r => r.Contains("/blobs/", StringComparison.Ordinal))).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileDiff);
        var diff = detail.FileDiff;
        await Assert.That(diff.IsShown).IsTrue();
        await Assert.That(diff.PositionText).IsEqualTo("6 of 9");
        await Assert.That(diff.KindLetter).IsEqualTo("M");
        await Assert.That(diff.StatsText).IsEqualTo("+26 −27");
        await Assert.That(diff.Layout!.ChangeRows.Count).IsGreaterThan(3);
        await Assert.That(diff.NewTokens).IsNotNull();

        // Back to the list and in again: from what is kept, nothing read.
        await Assert.That(((IPaneLinks)diff).Back()).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileTree);
        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 2);
    }

    [Test]
    public async Task An_added_file_reads_one_side_and_a_deleted_one_reads_its_old_side_at_the_common_commit()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        var before = fixtures.Requests.Count;
        await detail.OpenDiff(File(detail, "/src/Export/TenantBudget.cs"));
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 1);
        await Assert.That(detail.FileDiff.Loaded!.Diff!.Removed).IsEqualTo(0);
        await Assert.That(detail.FileDiff.Loaded.Diff.Added).IsGreaterThan(30);

        before = fixtures.Requests.Count;
        await detail.OpenDiff(File(detail, "/src/Export/RetryPolicy.cs"));
        await detail.AllLoaded;
        var asked = fixtures.Requests.Skip(before).Single();
        await Assert.That(asked).Contains("/items");
        await Assert.That(asked).Contains("versionDescriptor.version=c000000000000000000000000000000000004821");
        await Assert.That(detail.FileDiff.Loaded!.Diff!.Added).IsEqualTo(0);
        await Assert.That(detail.FileDiff.KindLetter).IsEqualTo("D");
    }

    [Test]
    public async Task The_notes_say_what_changed_besides_the_lines()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        await detail.OpenDiff(File(detail, "/src/Export/ExportWorker.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.NotesText).IsEqualTo("Only the line endings changed: CRLF → LF. No line is shown as changed.");
        await Assert.That(detail.FileDiff.Layout!.ChangeRows).IsEmpty();
        await Assert.That(detail.FileDiff.NoChangesText).IsNull();

        await detail.OpenDiff(File(detail, "/deploy/export-worker.yaml"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.NotesText).IsEqualTo("Encoding changed: UTF-8 with BOM → UTF-8.");

        await detail.OpenDiff(File(detail, "/web/src/export/retryBudget.ts"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.Layout!.Rows.Any(r => r.Kind == DiffRowKind.NoNewline)).IsTrue();

        await detail.OpenDiff(File(detail, "/src/Export/Options/ExportRetryOptions.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.RenamedFrom).IsEqualTo("from src/Export/RetryOptions.cs");
        await Assert.That(detail.FileDiff.StatsText).IsEqualTo("+3 −3");

        await detail.OpenDiff(File(detail, "/docs/images/retry-budget-states.png"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.IsShown).IsFalse();
        await Assert.That(detail.FileDiff.Loaded!.State).IsEqualTo(FileDiffState.Binary);
        await Assert.That(detail.FileDiff.Reason).StartsWith("This is a binary file (132 bytes)");
    }

    [Test]
    public async Task At_most_five_files_are_kept_and_another_pull_request_forgets_them()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var files = detail.FileTree.FileRows.ToList();

        foreach (var file in files.Take(7))
        {
            await detail.OpenDiff(file);
            await detail.AllLoaded;
        }

        await Assert.That(detail.FileDiff.KeptCount).IsEqualTo(FileDiffViewModel.MaxKept);

        // The first file was dropped: opening it reads again; the last five do not.
        var before = fixtures.Requests.Count;
        await detail.OpenDiff(files[6]);
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
        await detail.OpenDiff(files[0]);
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsGreaterThan(before);

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4817);
        await detail.AllLoaded;
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(detail.FileDiff.KeptCount).IsEqualTo(0);
        await Assert.That(detail.FileDiff.File).IsNull();
    }

    [Test]
    public async Task Another_file_chosen_while_one_is_read_drops_the_first_read()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        _ = detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        _ = detail.OpenDiff(File(detail, "/src/Export/TenantBudget.cs"));
        await detail.AllLoaded;

        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/TenantBudget.cs");
        await Assert.That(detail.FileDiff.Loaded!.File.Path).IsEqualTo("/src/Export/TenantBudget.cs");
        await Assert.That(detail.FileDiff.KeptCount).IsEqualTo(1);
    }

    [Test]
    public async Task Next_and_previous_file_and_change_go_in_the_files_order()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        // From the list: F8 opens the first file.
        await Assert.That(detail.StartAction(PullRequestActions.NextFile.Name)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.PositionText).IsEqualTo("1 of 9");
        await Assert.That(detail.StartAction(PullRequestActions.PreviousFile.Name)).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.NextFile.Name)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.PositionText).IsEqualTo("2 of 9");

        await Assert.That(detail.StartAction("open-file:src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        var changes = detail.FileDiff.Layout!.ChangeRows;
        int? scrolled = null;
        detail.FileDiff.ScrollRequested += (_, row) => scrolled = row;
        await Assert.That(detail.StartAction(PullRequestActions.NextChange.Name)).IsTrue();
        await Assert.That(detail.FileDiff.CurrentChange).IsEqualTo(0);
        await Assert.That(scrolled).IsEqualTo(changes[0]);
        await Assert.That(detail.StartAction(PullRequestActions.NextChange.Name)).IsTrue();
        await Assert.That(detail.FileDiff.ChangeText).IsEqualTo($"Change 2 of {changes.Count}");
        await Assert.That(detail.StartAction(PullRequestActions.PreviousChange.Name)).IsTrue();
        await Assert.That(detail.FileDiff.CurrentChange).IsEqualTo(0);

        // j/k move the line cursor one line (the change's first row, then the row under it), not from change to change.
        await Assert.That(detail.FileDiff.CursorRow).IsEqualTo(changes[0]);
        await Assert.That(((IPaneLinks)detail.FileDiff).Move(1)).IsTrue();
        await Assert.That(detail.FileDiff.CursorRow).IsEqualTo(changes[0] + 1);
        await Assert.That(detail.FileDiff.CurrentChange).IsEqualTo(0);

        await Assert.That(detail.StartAction(PullRequestActions.CloseDiff.Name)).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.NextChange.Name)).IsFalse();
    }

    [Test]
    public async Task Open_file_before_the_files_are_read_opens_it_once_they_are()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;

        await Assert.That(detail.StartAction("open-file:3")).IsTrue();
        await detail.AllLoaded;

        await Assert.That(detail.IsFilesTab).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.FileDiff.PositionText).IsEqualTo("3 of 9");
        await Assert.That(detail.FileDiff.IsShown).IsTrue();
        await Assert.That(detail.StartAction("open-file:no/such/file.cs")).IsFalse();
    }

    [Test]
    public async Task The_mode_is_saved_and_falls_back_to_unified_in_a_narrow_pane()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;
        var diff = detail.FileDiff;

        await Assert.That(detail.StartAction("diff-mode:side-by-side")).IsTrue();
        await Assert.That(test.Services.Settings.Current.DiffOptions.Mode).IsEqualTo(DiffMode.SideBySide);
        diff.AvailableWidth = 1000;
        await Assert.That(diff.Mode).IsEqualTo(DiffMode.SideBySide);
        await Assert.That(diff.Layout!.Mode).IsEqualTo(DiffMode.SideBySide);
        await Assert.That(diff.ModeNote).IsNull();

        diff.AvailableWidth = FileDiffViewModel.SideBySideMinWidth - 1;
        await Assert.That(diff.Mode).IsEqualTo(DiffMode.Unified);
        await Assert.That(diff.Layout!.Mode).IsEqualTo(DiffMode.Unified);
        await Assert.That(diff.ModeNote).IsEqualTo("Side by side needs a wider pane; showing unified.");
        await Assert.That(test.Services.Settings.Current.DiffOptions.Mode).IsEqualTo(DiffMode.SideBySide);

        await Assert.That(detail.StartAction(PullRequestActions.ToggleDiffMode.Name)).IsTrue();
        await Assert.That(test.Services.Settings.Current.DiffOptions.Mode).IsEqualTo(DiffMode.Unified);
        await Assert.That(detail.StartAction("diff-mode:sideways")).IsFalse();
    }

    [Test]
    public async Task Whole_file_shows_every_line_in_both_modes_keeps_the_keys_and_is_kept_for_the_next_file()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await detail.OpenDiff(File(detail, "/src/Export/ExportWorker.cs"));
        await detail.AllLoaded;
        var diff = detail.FileDiff;
        await Assert.That(diff.Layout!.HasGaps).IsTrue();
        var defaultRows = diff.Layout!.Rows.Count;
        var before = fixtures.Requests.Count;

        // Shift+W: every line shows (no gap row), the cursor, F7 and Comment on line keep working, nothing is read.
        await Assert.That(PullRequestKeyboard.ActionFor(Key.W, KeyModifiers.Shift)).IsEqualTo(PullRequestActions.ToggleWholeFile.Name);
        await Assert.That(detail.StartAction(PullRequestActions.ToggleWholeFile.Name)).IsTrue();
        await Assert.That(diff.WholeFile).IsTrue();
        await Assert.That(diff.Layout!.HasGaps).IsFalse();
        await Assert.That(diff.Layout!.Rows.Count).IsGreaterThan(defaultRows);
        await Assert.That(test.Services.Settings.Current.DiffOptions.WholeFile).IsTrue();
        await Assert.That(detail.StartAction("line:1")).IsTrue();
        await Assert.That(diff.CursorRow).IsEqualTo(0);

        // Side by side too.
        diff.AvailableWidth = 1000;
        await Assert.That(detail.StartAction("diff-mode:side-by-side")).IsTrue();
        await Assert.That(diff.Layout!.Mode).IsEqualTo(DiffMode.SideBySide);
        await Assert.That(diff.Layout!.HasGaps).IsFalse();
        await Assert.That(detail.StartAction("diff-mode:unified")).IsTrue();

        // The next file opens whole as well; still nothing read for it but its blobs.
        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.WholeFile).IsTrue();
        await Assert.That(detail.FileDiff.Layout!.HasGaps).IsFalse();
        await Assert.That(fixtures.Requests.Skip(before).All(r => r.Contains("/blobs/", StringComparison.Ordinal))).IsTrue();
        await Assert.That(detail.FileDiff.GoToChange(1)).IsTrue();
        await Assert.That(detail.FileDiff.GoToChange(1)).IsTrue();
        await Assert.That(detail.FileDiff.CursorRow).IsEqualTo(detail.FileDiff.Layout!.ChangeRows[1]);
        await Assert.That(detail.FileDiff.CommentAnchor).IsNotNull();

        // Back to the first file (kept: nothing read) and off: the default context again.
        await detail.OpenDiff(File(detail, "/src/Export/ExportWorker.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.Layout!.HasGaps).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.ToggleWholeFile.Name)).IsTrue();
        await Assert.That(detail.FileDiff.WholeFile).IsFalse();
        await Assert.That(detail.FileDiff.Layout!.HasGaps).IsTrue();
        await Assert.That(detail.FileDiff.Layout!.Rows.Count).IsEqualTo(defaultRows);
        await Assert.That(test.Services.Settings.Current.DiffOptions.WholeFile).IsFalse();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_gap_opens_and_expand_all_shows_every_line()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await detail.OpenDiff(File(detail, "/src/Export/ExportWorker.cs"));
        await detail.AllLoaded;
        var diff = detail.FileDiff;
        // Two gaps: the resolved thread on line 17 keeps its line and three on each side shown between them.
        var gaps = diff.Layout!.Rows.Where(r => r.Kind == DiffRowKind.Gap).ToList();
        await Assert.That(gaps.Count).IsEqualTo(2);

        foreach (var _ in gaps)
        {
            diff.ExpandCommand.Execute(diff.Layout!.Rows.First(r => r.Kind == DiffRowKind.Gap));
        }

        await Assert.That(diff.Layout!.HasGaps).IsFalse();

        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;
        await Assert.That(detail.StartAction(PullRequestActions.ExpandAll.Name)).IsTrue();
        await Assert.That(detail.FileDiff.Layout!.HasGaps).IsFalse();
    }

    [Test]
    [Arguments(Key.F7, KeyModifiers.None, "next-change")]
    [Arguments(Key.F7, KeyModifiers.Shift, "previous-change")]
    [Arguments(Key.F8, KeyModifiers.None, "next-file")]
    [Arguments(Key.F8, KeyModifiers.Shift, "previous-file")]
    public async Task F7_and_f8_move_between_changes_and_files(Key key, KeyModifiers modifiers, string action) =>
        await Assert.That(PullRequestKeyboard.ActionFor(key, modifiers)).IsEqualTo(action);

    [Test]
    public async Task Esc_in_the_detail_pane_closes_the_diff_first_and_keeps_the_focus()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);
        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, map), page, out _);
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Detail);

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, map), page, out _);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task On_the_files_tab_j_and_k_walk_the_files_and_enter_opens_the_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileTree);
        // The tree's rows: the deploy folder, its file, the docs/images folder, its file.
        for (var i = 0; i < 4; i++)
        {
            PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map), page, out _);
        }

        var second = detail.FileTree.FileRows.ElementAt(1);
        await Assert.That(second.IsCursor).IsTrue();
        await Assert.That(detail.FileTree.Current).IsSameReferenceAs(second);

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, map), page, out _);
        await detail.AllLoaded;
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.FileDiff.File).IsSameReferenceAs(second.File);

        // Shift+Enter on the file list opens the browser instead.
        ((IPaneLinks)detail.FileDiff).Back();
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.Shift, map), page, out _);
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(DevOpsDeck.App.Shared.Actions.ActionOutcome.Sent);
        await Assert.That(test.Launcher.Opened.Last().AbsoluteUri).EndsWith("?_a=files&path=%2Fdocs%2Fimages%2Fretry-budget-states.png");
        await Assert.That(detail.IsDiffOpen).IsFalse();
    }

    [Test]
    public async Task Copy_path_copies_the_path_without_its_leading_slash()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await detail.OpenDiff(File(detail, "/src/Export/RetryBudget.cs"));
        await detail.AllLoaded;

        await Assert.That(detail.StartAction(PullRequestActions.CopyPath.Name)).IsTrue();
        await test.Services.Actions.LastRun;

        await Assert.That(test.Clipboard.Copied.Last()).IsEqualTo("src/Export/RetryBudget.cs");
    }

    // The loader's rules without a request: kinds, caps, encodings, colours.
    private static ChangedFile Changed(string path, FileChangeKind kind = FileChangeKind.Edited) => new(path, kind, null);

    [Test]
    public async Task A_side_over_the_line_cap_is_not_compared()
    {
        var big = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("x\n", LoadFileDiff.MaxLines + 1)));

        var loaded = LoadFileDiff.Compare(Changed("/a.txt"), "x\n"u8.ToArray(), big, 2, CancellationToken.None);

        await Assert.That(loaded.State).IsEqualTo(FileDiffState.TooLarge);
        await Assert.That(loaded.Diff).IsNull();
        await Assert.That(loaded.Reason).IsEqualTo("A side has 20,001 lines, more than the 20,000 the diff viewer compares, so its diff is not shown here. Open in browser shows it.");
    }

    [Test]
    public async Task Colours_stop_over_their_cap_and_the_diff_still_shows()
    {
        var lines = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, LoadFileDiff.MaxColouredLines + 1).Select(i => $"var x{i} = {i};\n")));

        var loaded = LoadFileDiff.Compare(Changed("/a.cs"), lines, lines, 2, CancellationToken.None);
        var small = LoadFileDiff.Compare(Changed("/a.cs"), "var a = 1;\n"u8.ToArray(), "var a = 2;\n"u8.ToArray(), 2, CancellationToken.None);
        var unknown = LoadFileDiff.Compare(Changed("/a.unknown"), "a\n"u8.ToArray(), "b\n"u8.ToArray(), 2, CancellationToken.None);

        await Assert.That(loaded.State).IsEqualTo(FileDiffState.Shown);
        await Assert.That(loaded.NewTokens).IsNull();
        await Assert.That(loaded.Notes).Contains("No syntax colours: a side is over 10,000 lines.");
        await Assert.That(small.NewTokens).IsNotNull();
        await Assert.That(small.OldTokens!.Count).IsEqualTo(1);
        await Assert.That(unknown.NewTokens).IsNull();
        await Assert.That(unknown.Notes).IsEmpty();
    }

    [Test]
    public async Task Text_that_is_not_utf8_reads_as_latin1_and_says_so()
    {
        var loaded = LoadFileDiff.Compare(Changed("/a.txt"), "caf\xe9\n"u8.ToArray(), [(byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'s', (byte)'\n'], 2, CancellationToken.None);

        await Assert.That(loaded.State).IsEqualTo(FileDiffState.Shown);
        await Assert.That(loaded.Diff!.New.Lines[0]).IsEqualTo("cafés");
        await Assert.That(loaded.Notes).Contains("Not valid UTF-8 and no byte order mark: read as Latin-1, so some characters may show wrong.");
    }

    [Test]
    public async Task Utf16_sides_compare_as_text()
    {
        var old = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("a\nb\n")).ToArray();
        var @new = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("a\nc\n")).ToArray();

        var loaded = LoadFileDiff.Compare(Changed("/a.txt"), old, @new, 2, CancellationToken.None);

        await Assert.That(loaded.State).IsEqualTo(FileDiffState.Shown);
        await Assert.That(loaded.Diff!.Added).IsEqualTo(1);
        await Assert.That(loaded.Diff.Removed).IsEqualTo(1);
        await Assert.That(loaded.Notes).IsEmpty();
    }

    [Test]
    [Arguments(812L, "812 bytes")]
    [Arguments(1L, "1 byte")]
    [Arguments(348_160L, "340 KB")]
    [Arguments(1_048_576L, "1 MB")]
    [Arguments(1_572_864L, "1.5 MB")]
    public async Task Sizes_read_as_people_say_them(long bytes, string text) =>
        await Assert.That(LoadFileDiff.Size(bytes)).IsEqualTo(text);

    // The page the router acts on: only the detail pane's links and the focus matter here.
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
