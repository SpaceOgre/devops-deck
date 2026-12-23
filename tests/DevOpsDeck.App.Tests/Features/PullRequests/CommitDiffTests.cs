using System.Text.Json.Nodes;
using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// One commit's changes in the pull request pane, opened from the Commits tab: its files, a file's diff against the
/// commit's first parent, Esc back to the files and to the Commits tab with the commit still under the cursor, a refresh
/// that keeps it open, another pull request that forgets it, no comments and no viewed marks, and a merge commit's note.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CommitDiffTests
{
    private const string Plain = "86f7e437faa5a7fce15d1ddcb9eaeaea377667b8";
    private const string Merge = "e9d71f5ee7c92d6dc9e92ffdad17b8bd49418f98";

    private static async Task<(DefaultFixtures Fixtures, TestServices Test, PullRequestPanel Panel)> OpenAsync()
    {
        var fixtures = new DefaultFixtures();
        var test = fixtures.Services();
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        panel.Detail.ShowTab(PullRequestTab.Commits);
        await panel.Detail.AllLoaded;
        return (fixtures, test, panel);
    }

    private static PaneKeyMap Map => new("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);

    [Test]
    public async Task Enter_on_a_commit_shows_its_files_and_enter_on_a_file_its_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);

        // J puts the cursor on the first commit (no row has it until then, as on every tab).
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, Map), page, out _);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, Map), page, out _);
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.IsCommitDiffOpen).IsFalse();
        await Assert.That(detail.IsTabsShown).IsFalse();
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(Plain);
        await Assert.That(detail.CommitDiff.ShortId).IsEqualTo("86f7e437");
        await Assert.That(detail.CommitDiff.FileDiff.BackText).IsEqualTo("Back to the commit's files");
        await Assert.That(detail.FileDiff.BackText).IsEqualTo("Back to Files");
        await Assert.That(detail.CommitDiff.Message).IsEqualTo("Keep one retry budget per tenant");
        await Assert.That(detail.CommitDiff.ScopeText).IsEqualTo("One commit of !4821, not the pull request's whole change");
        await Assert.That(detail.CommitDiff.IsMerge).IsFalse();
        await Assert.That(detail.CommitDiff.SummaryText).IsEqualTo("5 files · 2 added · 1 edited · 1 deleted · 1 renamed");
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.CommitDiff.FileTree);
        await Assert.That(detail.ShownFileTree).IsSameReferenceAs(detail.CommitDiff.FileTree);
        await Assert.That(detail.CommitDiff.FileTree.Current).IsSameReferenceAs(detail.CommitDiff.FileTree.FileRows[0]);

        // The first file is the image (docs/ sorts first); Enter on RetryBudget.cs, three rows down, opens its diff.
        detail.CommitDiff.FileTree.PutCursor(detail.CommitDiff.FileTree.FileRows.Single(f => f.Path == "/src/Export/RetryBudget.cs"));
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.None, Map), page, out _);
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitDiffOpen).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(detail.ShownFileDiff).IsSameReferenceAs(detail.CommitDiff.FileDiff);
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.CommitDiff.FileDiff);
        var diff = detail.CommitDiff.FileDiff;
        await Assert.That(diff.IsShown).IsTrue();
        await Assert.That(diff.StatsText).IsEqualTo("+26 −27");
        await Assert.That(diff.PositionText).IsEqualTo("3 of 5");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Whole_file_is_shared_with_the_pull_requests_own_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:1")).IsTrue();
        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        var diff = detail.CommitDiff.FileDiff;
        await Assert.That(diff.IsShown).IsTrue();
        var rows = diff.Layout!.Rows.Count;

        await Assert.That(detail.StartAction(PullRequestActions.ToggleWholeFile.Name)).IsTrue();
        await Assert.That(diff.WholeFile).IsTrue();
        await Assert.That(diff.Layout!.HasGaps).IsFalse();
        await Assert.That(diff.Layout!.Rows.Count).IsGreaterThanOrEqualTo(rows);
        await Assert.That(test.Services.Settings.Current.DiffOptions.WholeFile).IsTrue();

        // The pull request's own diff opens whole too.
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("open-file:/src/Export/ExportWorker.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.WholeFile).IsTrue();
        await Assert.That(detail.FileDiff.Layout!.HasGaps).IsFalse();
    }

    [Test]
    public async Task Shift_W_and_D_on_a_commit_s_file_list_change_and_save_nothing()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:1")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.IsCommitListShown).IsTrue();
        var mode = test.Services.Settings.Current.DiffOptions.Mode;

        // No diff shows: the keys are not handled (the router may give them to another), and nothing is switched or saved.
        await Assert.That(detail.StartAction(PullRequestActions.ToggleWholeFile.Name)).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.ToggleDiffMode.Name)).IsFalse();
        await Assert.That(detail.CommitDiff.FileDiff.WholeFile).IsFalse();
        await Assert.That(test.Services.Settings.Current.DiffOptions.WholeFile).IsFalse();
        await Assert.That(test.Services.Settings.Current.DiffOptions.Mode).IsEqualTo(mode);
    }

    [Test]
    public async Task Esc_goes_back_to_the_files_then_to_the_commits_tab_with_the_commit_under_the_cursor()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);
        await Assert.That(detail.StartAction("open-commit:2")).IsTrue();
        await Assert.That(detail.StartAction("open-file:/deploy/export-worker.yaml")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.IsCommitDiffOpen).IsTrue();

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, Map), page, out _);
        await Assert.That(detail.IsCommitDiffOpen).IsFalse();
        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(((FileRow)detail.CommitDiff.FileTree.Current!).Path).IsEqualTo("/deploy/export-worker.yaml");

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, Map), page, out _);
        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(detail.IsCommitsTab).IsTrue();
        await Assert.That(detail.IsTabsShown).IsTrue();
        await Assert.That(((CommitRow)detail.CommitCursor.Current!.Value).Id).IsEqualTo(Merge);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.Detail);

        // A third Esc leaves the pane, as on any tab.
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Escape, KeyModifiers.None, Map), page, out _);
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.List);
    }

    [Test]
    public async Task Shift_enter_on_a_commit_still_opens_its_page_in_the_browser()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);
        var before = fixtures.Requests.Count;

        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, Map), page, out _);
        PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.Enter, KeyModifiers.Shift, Map), page, out _);
        await test.Services.Actions.LastRun;

        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).EndsWith("/commit/" + Plain);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_merge_commit_says_it_is_compared_with_its_first_parent()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        await Assert.That(detail.StartAction("open-commit:e9d71f5e")).IsTrue();
        await detail.AllLoaded;

        await Assert.That(detail.CommitDiff.IsMerge).IsTrue();
        await Assert.That(detail.CommitDiff.MergeText).IsEqualTo("A merge commit: compared with its first parent, 84a51684 (it has 2 parents).");
        await Assert.That(detail.CommitDiff.Loaded!.Files.Versions!.CommonCommit).IsEqualTo("84a516841ba77a5b4648de2cd0dfcb30ea46dbb4");
        await Assert.That(detail.CommitDiff.Loaded.Files.Versions!.SourceCommit).IsEqualTo(Merge);

        // Its file's old side is read at the first parent, the new side at the commit.
        var before = fixtures.Requests.Count;
        await Assert.That(detail.StartAction("open-file:/web/src/export/retryBudget.ts")).IsTrue();
        await detail.AllLoaded;
        var asked = fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Count).IsEqualTo(2);
        await Assert.That(asked.Count(r => r.Contains("version=84a516841ba77a5b4648de2cd0dfcb30ea46dbb4", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(asked.Count(r => r.Contains("version=" + Merge, StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(detail.CommitDiff.FileDiff.IsShown).IsTrue();
    }

    [Test]
    public async Task Comments_threads_and_viewed_marks_are_off_with_one_line_saying_why()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        var diff = detail.CommitDiff.FileDiff;

        await Assert.That(diff.CommentsOffReason).IsEqualTo(CommitDiffViewModel.CommentsOffText);
        await Assert.That(diff.LineCommentCommand).IsNull();
        await Assert.That(diff.ShowsCommentButton).IsFalse();
        await Assert.That(diff.MarksViewed).IsFalse();
        await Assert.That(detail.CommitDiff.FileTree.MarksViewed).IsFalse();
        await Assert.That(detail.ShowsCommentKeys).IsFalse();
        await Assert.That(diff.ThreadOrder).IsEmpty();
        await Assert.That(diff.ThreadsText).IsNull();

        // The actions that would comment or mark are refused while a commit is open.
        await Assert.That(detail.StartAction("toggle-viewed")).IsFalse();
        await Assert.That(detail.StartAction("comment-on-line")).IsFalse();
        await Assert.That(detail.CommitDiff.FileTree.FileRows.Any(f => f.IsViewed)).IsFalse();
    }

    [Test]
    public async Task A_refresh_keeps_the_commit_and_its_diff_open()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await Assert.That(detail.StartAction("open-file:/src/Export/TenantBudget.cs")).IsTrue();
        await detail.AllLoaded;

        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.IsCommitDiffOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(Plain);
        await Assert.That(detail.CommitDiff.FileDiff.File!.Path).IsEqualTo("/src/Export/TenantBudget.cs");
        await Assert.That(detail.CommitDiff.FileDiff.IsShown).IsTrue();
    }

    [Test]
    public async Task A_refresh_that_re_creates_the_row_keeps_the_commit_and_the_files_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await Assert.That(detail.StartAction("open-file:/src/Export/TenantBudget.cs")).IsTrue();
        await detail.AllLoaded;
        var before = fixtures.Requests.Count;

        // The pull request moved to another group: a new row with the same id, as the lists' differ makes it and Keep
        // re-selects it.
        detail.Selected = Recreated(detail.Selected!, fixtures);
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.IsCommitDiffOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(Plain);
        await Assert.That(detail.CommitDiff.FileDiff.IsShown).IsTrue();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/commits/" + Plain, StringComparison.Ordinal))).IsFalse();

        // The selection passing through none hides the commit and keeps it for the same pull request.
        var row = detail.Selected;
        detail.Selected = null;
        await Assert.That(detail.IsDiffAreaShown).IsFalse();
        await Assert.That(detail.PaneLinks).IsNull();
        await Assert.That(detail.StartAction("next-file")).IsFalse();
        detail.Selected = row;
        await detail.AllLoaded;
        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.IsDiffAreaShown).IsTrue();
        await Assert.That(detail.CommitDiff.FileDiff.File!.Path).IsEqualTo("/src/Export/TenantBudget.cs");
    }

    [Test]
    public async Task A_refresh_that_re_creates_the_row_keeps_the_files_tab_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.IsDiffOpen).IsTrue();

        detail.Selected = Recreated(detail.Selected!, fixtures);
        await detail.AllLoaded;

        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/RetryBudget.cs");
        await Assert.That(detail.FileDiff.IsShown).IsTrue();
    }

    [Test]
    public async Task A_file_opened_while_a_re_created_row_reads_its_files_uses_the_versions_shown()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        // The deleted file without object ids: its old side is read by path at a commit of the versions.
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("/iterations/3/changes", StringComparison.Ordinal))
            {
                return body;
            }

            var changes = JsonNode.Parse(body)!.AsObject();
            foreach (var entry in changes["changeEntries"]!.AsArray().Where(e => ((string)e!["item"]!["path"]!).EndsWith("/RetryPolicy.cs", StringComparison.Ordinal)))
            {
                entry!["item"]!.AsObject().Remove("objectId");
                entry["item"]!.AsObject().Remove("originalObjectId");
            }

            return changes.ToJsonString();
        };
        detail.Selected = Recreated(detail.Selected!, fixtures);
        await detail.AllLoaded;
        await Assert.That(detail.StartAction("open-file:/src/Export/RetryBudget.cs")).IsTrue();
        await detail.AllLoaded;

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = uri => uri.Contains("/iterations", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        detail.Selected = Recreated(detail.Selected!, fixtures);
        await Assert.That(detail.Selected!.Files).IsNull();

        // A click on a file of the kept tree (F8 goes the same way).
        await detail.OpenFile(detail.FileTree.FileRows.Single(f => f.Path == "/src/Export/RetryPolicy.cs"));
        await detail.FileDiff.Load.Loaded;

        await Assert.That(detail.FileDiff.Loaded!.File.Path).IsEqualTo("/src/Export/RetryPolicy.cs");
        await Assert.That(detail.FileDiff.Loaded!.Reason).IsNull();
        await Assert.That(detail.FileDiff.IsShown).IsTrue();
        await Assert.That(detail.FileDiff.CommentAnchor!.SecondIteration).IsEqualTo(3);
        var read = detail.FileDiff.Loaded;

        release.SetResult();
        await detail.AllLoaded;

        await Assert.That(detail.FileDiff.Loaded).IsSameReferenceAs(read);
        await Assert.That(detail.FileDiff.CommentAnchor!.SecondIteration).IsEqualTo(3);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_refresh_that_moves_an_automatically_selected_pull_request_keeps_its_open_commit(bool withFileDiff)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        panel.IsOtherExpanded = true;
        var detail = panel.Detail;
        await detail.AllLoaded;

        // The row the page chose by itself. Its commit is answered with one of !4821's, which the fixtures have.
        await Assert.That(detail.Selected!.Id).IsEqualTo(4830);
        fixtures.Capture.MapUri = uri => uri.Contains("000000000503/commits/", StringComparison.Ordinal)
            ? uri[..uri.IndexOf("000000000503/commits/", StringComparison.Ordinal)] + "000000000501/commits/" + Plain + "?changeCount=1000&api-version=7.1"
            : uri;
        detail.ShowTab(PullRequestTab.Commits);
        await detail.AllLoaded;
        detail.OpenCommit(detail.CommitRows[0]);
        await detail.AllLoaded;
        if (withFileDiff)
        {
            await Assert.That(detail.StartAction("open-file:/src/Export/TenantBudget.cs")).IsTrue();
            await detail.AllLoaded;
        }

        var row = detail.Selected;
        fixtures.Capture.MapBody = (uri, body) =>
        {
            if (!uri.Contains("reviewerId", StringComparison.Ordinal))
            {
                return body;
            }

            var list = JsonNode.Parse(body)!.AsObject();
            list["value"]!.AsArray().Single(p => (int)p!["pullRequestId"]! == 4830)!["reviewers"]!.AsArray()
                .Single(r => (string)r!["id"]! == DefaultFixtures.Me.ToString())!["vote"] = 10;
            return list.ToJsonString();
        };
        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;

        await Assert.That(panel.Other.Any(r => r.Id == 4830)).IsTrue();
        await Assert.That(ReferenceEquals(row, detail.Selected)).IsFalse();
        await Assert.That(detail.Selected!.Id).IsEqualTo(4830);
        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.IsCommitDiffOpen).IsEqualTo(withFileDiff);
    }

    private static PullRequestRowViewModel Recreated(PullRequestRowViewModel row, DefaultFixtures fixtures)
    {
        var again = new PullRequestRowViewModel(row.Id);
        again.Update(row.Snapshot!, fixtures.Time.GetUtcNow());
        return again;
    }

    [Test]
    public async Task Another_pull_request_forgets_the_commit_and_coming_back_shows_the_commits_tab()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;

        detail.Selected = panel.CreatedByMe.First(r => r.Id != 4821);
        await detail.AllLoaded;
        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(detail.CommitDiff.Commit).IsNull();
        await Assert.That(detail.CommitDiff.FileTree.FileRows).IsEmpty();

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(detail.IsCommitsTab).IsTrue();
    }

    [Test]
    public async Task Another_tab_closes_the_commit()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:1")).IsTrue();
        await detail.AllLoaded;

        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(detail.ShownFileTree).IsSameReferenceAs(detail.FileTree);
    }

    [Test]
    public async Task Open_commit_names_a_commit_by_its_place_or_at_least_four_hex_digits()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        await Assert.That(detail.StartAction("open-commit:abc")).IsFalse();
        await Assert.That(detail.StartAction("open-commit:4")).IsFalse();
        await Assert.That(detail.StartAction("open-commit:ffff")).IsFalse();
        await Assert.That(detail.IsCommitOpen).IsFalse();
        await Assert.That(detail.StartAction("open-commit:E9D7")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(Merge);
    }

    [Test]
    public async Task Open_commit_before_the_commits_are_read_opens_it_once_they_are()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;

        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Commit!.Id).IsEqualTo(Plain);
        await Assert.That(detail.CommitDiff.Loaded).IsNotNull();
    }

    [Test]
    public async Task A_commit_that_cannot_be_read_shows_the_error_line()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        // The fixtures hold no answer for the oldest commit.
        await Assert.That(detail.StartAction("open-commit:3")).IsTrue();
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Error).IsNotNull();
        await Assert.That(detail.CommitDiff.FileTree.FileRows).IsEmpty();
    }

    [Test]
    public async Task Commit_changes_map_as_the_files_tab_does_against_the_first_parent()
    {
        var commit = new GitCommit(
            Plain, null, null, "x", false, ["1111111111111111111111111111111111111111", "2222222222222222222222222222222222222222"],
            [
                new GitChange(VersionControlChangeType.Edit, new GitChangeItem("/src", true, null), null),
                new GitChange(VersionControlChangeType.Edit | VersionControlChangeType.Rename, new GitChangeItem("/b.cs", false, null), "/a.cs"),
                new GitChange(VersionControlChangeType.Delete, new GitChangeItem("/c.cs", false, null), null),
            ],
            CommitTooManyChanges: true);

        var files = LoadCommitFiles.Map(commit, Plain);

        await Assert.That(files.IsMerge).IsTrue();
        await Assert.That(files.FirstParent).IsEqualTo("1111111111111111111111111111111111111111");
        await Assert.That(files.Files.Shown.Count).IsEqualTo(2);
        await Assert.That(files.Files.Shown[0].OriginalPath).IsEqualTo("/a.cs");
        await Assert.That(files.Files.Versions!.SourceCommit).IsEqualTo(Plain);
        await Assert.That(files.Files.Versions!.CommonCommit).IsEqualTo("1111111111111111111111111111111111111111");
        await Assert.That(files.Files.MayHaveMore).IsTrue();
    }

    [Test]
    public async Task A_commit_id_that_is_not_forty_hex_digits_shows_the_error_line_and_reads_nothing()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        var before = fixtures.Requests.Count;

        detail.OpenCommitDiff(new CommitRow(new PullRequestCommit("abc123", "Odd id", "Alex Example", null), fixtures.Time.GetUtcNow()));
        await detail.AllLoaded;

        await Assert.That(detail.IsCommitOpen).IsTrue();
        await Assert.That(detail.CommitDiff.Error).IsEqualTo("Could not load the commit's changes: \"abc123\" is not a 40 hex digit commit id.");
        await Assert.That(detail.CommitDiff.NoFilesText).IsNull();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);

        // A real commit after it clears the line.
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.CommitDiff.Error).IsNull();
        await Assert.That(detail.CommitDiff.Loaded).IsNotNull();
    }

    [Test]
    public async Task More_files_counts_the_changes_listed_folders_included_and_says_why()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:86f7e437")).IsTrue();
        await detail.AllLoaded;

        // 1000 changes listed, as many as asked for, of which 10 are folders: 990 files, and the list may be cut.
        var changes = Enumerable.Range(0, LoadPullRequestFiles.MaxRead)
            .Select(i => i < 10
                ? new GitChange(VersionControlChangeType.Edit, new GitChangeItem($"/f{i}", true, null), null)
                : new GitChange(VersionControlChangeType.Edit, new GitChangeItem($"/f{i % 10}/file{i}.cs", false, null), null))
            .ToList();
        var cut = LoadCommitFiles.Map(new GitCommit(Plain, null, null, "x", false, ["1111111111111111111111111111111111111111"], changes), Plain);
        await Assert.That(cut.Files.Read).IsEqualTo(990);
        await Assert.That(cut.Listed).IsEqualTo(1000);
        await Assert.That(cut.Files.MayHaveMore).IsTrue();
        detail.CommitDiff.SetLoaded(cut);
        await Assert.That(detail.CommitDiff.MoreText).IsEqualTo(
            "Azure DevOps listed 1000 changes, as many as asked for, so there may be more than the 990 files shown. Open the commit in the browser to see all.");

        // Fewer listed than asked: not cut. Too many, said by Azure DevOps: cut whatever the count.
        var whole = LoadCommitFiles.Map(new GitCommit(Plain, null, null, "x", false, ["1111111111111111111111111111111111111111"], changes[..999]), Plain);
        await Assert.That(whole.Files.MayHaveMore).IsFalse();
        var tooMany = LoadCommitFiles.Map(new GitCommit(Plain, null, null, "x", false, ["1111111111111111111111111111111111111111"], changes[..11], CommitTooManyChanges: true), Plain);
        detail.CommitDiff.SetLoaded(tooMany);
        await Assert.That(detail.CommitDiff.MoreText).IsEqualTo(
            "Azure DevOps says this commit has too many changes to list; 1 file shown. Open the commit in the browser to see all.");
    }

    [Test]
    public async Task A_merge_commit_with_no_change_listed_does_not_say_it_is_compared()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await Assert.That(detail.StartAction("open-commit:e9d71f5e")).IsTrue();
        await detail.AllLoaded;

        detail.CommitDiff.SetLoaded(LoadCommitFiles.Map(
            new GitCommit(Merge, null, null, "Merge", false, ["84a516841ba77a5b4648de2cd0dfcb30ea46dbb4", "d000000000000000000000000000000000004821"], []), Merge));

        await Assert.That(detail.CommitDiff.MergeText).IsEqualTo("A merge commit (it has 2 parents).");
        await Assert.That(detail.CommitDiff.NoFilesText).IsEqualTo(
            "Azure DevOps listed no change for this merge commit, so nothing is compared here. Open it in the browser to see what it merged.");
    }

    [Test]
    public async Task The_cursor_starts_on_a_row_the_tree_shows()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        await Assert.That(detail.StartAction("open-commit:e9d71f5e")).IsTrue();
        await detail.AllLoaded;

        var tree = detail.CommitDiff.FileTree;
        await Assert.That(tree.Current).IsNotNull();
        await Assert.That(tree.Rows.Contains(tree.Current!)).IsTrue();
        await Assert.That(tree.Current).IsTypeOf<FileRow>();
    }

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
