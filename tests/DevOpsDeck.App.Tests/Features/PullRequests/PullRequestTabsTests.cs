using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The pull request pane's tabs (keys, what each loads, the comment keys from another tab), the Files tab, and the
/// threads updated in place and collapsed when long.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestTabsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    [Test]
    [Arguments(Key.D1, "tab:overview")]
    [Arguments(Key.D2, "tab:comments")]
    [Arguments(Key.D3, "tab:files")]
    [Arguments(Key.D4, "tab:commits")]
    [Arguments(Key.NumPad3, "tab:files")]
    [Arguments(Key.V, "expand-thread")]
    public async Task Digits_show_the_tabs_and_v_expands_a_thread(Key key, string action)
    {
        await Assert.That(PullRequestKeyboard.ActionFor(key, KeyModifiers.None)).IsEqualTo(action);
        await Assert.That(PullRequestTabs.TryParseAction(action, out _)).IsEqualTo(action.StartsWith("tab:", StringComparison.Ordinal));
    }

    [Test]
    public async Task Tab_actions_read_names_and_digits()
    {
        await Assert.That(PullRequestTabs.TryParseAction("tab:Comments", out var comments)).IsTrue();
        await Assert.That(comments).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(PullRequestTabs.TryParseAction("tab:3", out var files)).IsTrue();
        await Assert.That(files).IsEqualTo(PullRequestTab.Files);
        await Assert.That(PullRequestTabs.TryParseAction("tab:diff", out _)).IsFalse();
        await Assert.That(PullRequestTabs.TryParseAction("comments", out _)).IsFalse();
    }

    private static PullRequestThread Thread(int id, ThreadStatus status) => new(id, status, null, null, []);

    [Test]
    public async Task The_comments_tab_counts_every_shown_thread_and_leads_with_the_unresolved_ones()
    {
        await Assert.That(PullRequestTabs.CommentsCount([], 0)).IsEqualTo(new TabCount("", "", "No comments"));
        await Assert.That(PullRequestTabs.CommentsCount([Thread(1, ThreadStatus.Fixed), Thread(2, ThreadStatus.Closed), Thread(3, ThreadStatus.WontFix)], 0))
            .IsEqualTo(new TabCount("3", "", "3 threads, all resolved"));
        await Assert.That(PullRequestTabs.CommentsCount([Thread(1, ThreadStatus.Fixed)], 0))
            .IsEqualTo(new TabCount("1", "", "1 thread, resolved"));
        await Assert.That(PullRequestTabs.CommentsCount([Thread(1, ThreadStatus.Active), Thread(2, ThreadStatus.Fixed), Thread(3, ThreadStatus.Fixed)], 0))
            .IsEqualTo(new TabCount("3", "1", "1 unresolved of 3 threads"));
        await Assert.That(PullRequestTabs.CommentsCount([Thread(1, ThreadStatus.Pending)], 0))
            .IsEqualTo(new TabCount("1", "1", "1 unresolved of 1 thread"));
    }

    [Test]
    public async Task Before_the_threads_are_read_the_row_count_is_never_shown_as_a_total()
    {
        await Assert.That(PullRequestTabs.CommentsCount(null, 2))
            .IsEqualTo(new TabCount("…", "2", "2 unresolved; the total shows once the threads are read"));
        await Assert.That(PullRequestTabs.CommentsCount(null, 0)).IsEqualTo(new TabCount("", "", null));
        await Assert.That(PullRequestTabs.CommentsCount(null, null)).IsEqualTo(new TabCount("", "", null));
    }

    [Test]
    public async Task A_tab_tooltip_names_the_count_in_words()
    {
        await Assert.That(DevOpsDeck.App.Shared.Design.Controls.TabBarItem.Tip("Comments", "1 unresolved of 3 threads", "2"))
            .IsEqualTo("Comments: 1 unresolved of 3 threads (2)");
        await Assert.That(DevOpsDeck.App.Shared.Design.Controls.TabBarItem.Tip("Files", null, "3")).IsEqualTo("Files (3)");
    }

    [Test]
    public async Task A_pull_request_not_looked_at_yet_opens_on_overview_and_loads_no_files_or_commits()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;

        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Overview);
        await Assert.That(detail.StartAction("tab:files")).IsTrue();
        await detail.AllLoaded;
        var before = fixtures.Requests.Count;

        // Moving down the list (j, j): each new pull request opens on Overview, so its files and commits are not read.
        foreach (var id in (int[])[4821, 4817, 4809])
        {
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == id);
            await detail.AllLoaded;
            await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Overview);
            await Assert.That(detail.IsOverviewTab).IsTrue();
        }

        var asked = fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Any(r => r.Contains("/iterations", StringComparison.Ordinal) || r.Contains("/commits", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Going_back_to_a_pull_request_shows_the_tab_it_was_left_on()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        var first = panel.CreatedByMe.Single(r => r.Id == 4821);
        var second = panel.CreatedByMe.Single(r => r.Id == 4809);

        detail.Selected = first;
        await Assert.That(detail.StartAction("tab:comments")).IsTrue();
        detail.Selected = second;
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Overview);
        detail.ShowTab(PullRequestTab.Commits);

        detail.Selected = first;
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(detail.IsCommentsTab).IsTrue();

        detail.Selected = second;
        await detail.AllLoaded;
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Commits);
        await Assert.That(detail.CommitsCount).IsNotEmpty();
    }

    [Test]
    public async Task A_refresh_keeps_the_tab_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;

        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;

        await Assert.That(detail.Selected!.Id).IsEqualTo(4821);
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Files);
    }

    [Test]
    public async Task The_pane_memory_keeps_the_last_fifty_pull_requests_and_each_tabs_offset()
    {
        var memory = new PullRequestPaneMemory();
        memory.SetTab(1, PullRequestTab.Files);
        memory.SetOffset(1, PullRequestTab.Files, 120);
        memory.SetOffset(1, PullRequestTab.Overview, 40);

        await Assert.That(memory.TabOf(1)).IsEqualTo(PullRequestTab.Files);
        await Assert.That(memory.OffsetOf(1, PullRequestTab.Files)).IsEqualTo(120);
        await Assert.That(memory.OffsetOf(1, PullRequestTab.Overview)).IsEqualTo(40);
        await Assert.That(memory.OffsetOf(1, PullRequestTab.Comments)).IsEqualTo(0);
        await Assert.That(memory.TabOf(2)).IsEqualTo(PullRequestTab.Overview);

        // 1 is looked at again after 2 to 50, so 2 is the oldest when the 51st comes.
        for (var id = 2; id <= PullRequestPaneMemory.Capacity; id++)
        {
            memory.SetTab(id, PullRequestTab.Comments);
        }

        await Assert.That(memory.TabOf(1)).IsEqualTo(PullRequestTab.Files);
        memory.SetTab(51, PullRequestTab.Commits);

        await Assert.That(memory.Count).IsEqualTo(PullRequestPaneMemory.Capacity);
        await Assert.That(memory.TabOf(1)).IsEqualTo(PullRequestTab.Files);
        await Assert.That(memory.TabOf(2)).IsEqualTo(PullRequestTab.Overview);
        await Assert.That(memory.TabOf(51)).IsEqualTo(PullRequestTab.Commits);
    }

    [Test]
    public async Task New_comment_from_another_tab_shows_comments_and_opens_its_dialog()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await panel.Detail.AllLoaded;
        var pipeline = test.Services.Actions;

        await Assert.That(panel.Detail.StartAction("new-comment")).IsTrue();
        var dialog = await pipeline.WhenConfirmingAsync();

        await Assert.That(panel.Detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(dialog.Title).Contains("!4821");
        pipeline.Cancel();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Cancelled);
    }

    [Test]
    public async Task The_files_tab_reads_the_latest_iteration_once_and_counts_unresolved_threads_per_file()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        var before = fixtures.Requests.Count;

        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;

        // The iterations, the latest one's changes, then the threads again tracked to it ($iteration=3), once.
        var asked = fixtures.Requests.Skip(before).ToList();
        await Assert.That(asked.Count).IsEqualTo(3);
        await Assert.That(asked[0]).Contains("/pullRequests/4821/iterations");
        await Assert.That(asked[1]).Contains("/pullRequests/4821/iterations/3/changes");
        await Assert.That(asked[2]).Contains("/pullRequests/4821/threads");
        await Assert.That(asked[2]).Contains("iteration=3");
        await Assert.That(detail.FilesTabCount).IsEqualTo("9");
        await Assert.That(detail.FilesSummaryText).IsEqualTo("9 files · 3 added · 4 edited · 1 deleted · 1 renamed");
        // The tree: one-child folder chains compacted, folders before files.
        var tree = detail.FileTree.Tree;
        await Assert.That(tree.Root.Folders.Select(f => f.Name)).IsEquivalentTo(["deploy", "docs/images", "src/Export", "web/src/export"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var exportFolder = tree.FolderAt("src/Export")!;
        await Assert.That(exportFolder.Folders.Select(f => f.Name)).IsEquivalentTo(["Generated/Contracts/V2", "Options"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(exportFolder.FileCount).IsEqualTo(6);
        var export = detail.FileTree.FileRows.Where(f => exportFolder.Files.Contains(f.File)).ToList();
        await Assert.That(export.Select(f => f.Name)).IsEquivalentTo(["ExportWorker.cs", "RetryBudget.cs", "RetryPolicy.cs", "TenantBudget.cs"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var budget = export.Single(f => f.Name == "RetryBudget.cs");
        await Assert.That(budget.UnresolvedThreads).IsEqualTo(8);
        await Assert.That(budget.KindLetter).IsEqualTo("M");
        await Assert.That(export.Single(f => f.Name == "ExportWorker.cs").HasComments).IsFalse();
        var renamed = detail.FileTree.FileRows.Single(f => f.File.Path.StartsWith("/src/Export/Options/", StringComparison.Ordinal));
        await Assert.That(renamed.KindLetter).IsEqualTo("R");
        await Assert.That(renamed.RenamedFrom).IsEqualTo("from src/Export/RetryOptions.cs");
        var exportRow = detail.FileTree.Rows.OfType<FileFolderRow>().Single(f => f.Folder == exportFolder);
        // The folder sums its files: RetryBudget.cs 8 and TenantBudget.cs 1.
        await Assert.That(exportRow.CommentsText).IsEqualTo("9");
        await Assert.That(detail.FilesMoreText).IsNull();

        // Shown again: nothing is read.
        detail.ShowTab(PullRequestTab.Overview);
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 3);
    }

    [Test]
    public async Task A_files_comment_count_shows_its_threads_until_show_all()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        var budget = detail.FileTree.FileRows.Single(f => f.Name == "RetryBudget.cs");

        detail.ShowFileCommentsCommand.Execute(budget);

        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
        await Assert.That(detail.Comments.ThreadFilterText).IsEqualTo("Threads on src/Export/RetryBudget.cs");
        await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo([1, 8, 9, 11, 12, 13, 14, 17]);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(9);

        detail.Comments.ShowAllThreadsCommand.Execute(null);
        await Assert.That(detail.Comments.IsThreadFilterOn).IsFalse();
        await Assert.That(detail.Comments.UnresolvedThreads.Select(t => t.Id)).IsEquivalentTo([1, 2, 7, 8, 9, 11, 12, 13, 14, 15, 17]);
    }

    [Test]
    public async Task A_refresh_keeps_the_thread_and_comment_rows_and_the_expanded_state()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        detail.ShowTab(PullRequestTab.Comments);
        await detail.AllLoaded;
        detail.Comments.ToggleResolved();
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads[1]);
        var thread = detail.Comments.UnresolvedThreads[0];
        var comment = thread.Items[0];
        var threadsBefore = fixtures.Requests.Count(r => r.Contains("/pullRequests/4821/threads", StringComparison.Ordinal));

        await panel.RefreshAndWaitAsync();

        await Assert.That(fixtures.Requests.Count(r => r.Contains("/pullRequests/4821/threads", StringComparison.Ordinal))).IsGreaterThan(threadsBefore);
        await Assert.That(detail.Comments.UnresolvedThreads[0]).IsSameReferenceAs(thread);
        await Assert.That(detail.Comments.UnresolvedThreads[0].Items[0]).IsSameReferenceAs(comment);
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(14);
        await Assert.That(detail.Comments.IsResolvedExpanded).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Comments);
    }

    [Test]
    public async Task A_reloaded_thread_keeps_unchanged_comment_rows_and_updates_changed_ones()
    {
        var row = NewRow(Thread(1, ThreadStatus.Active, ("Ivo Sample", "First"), ("Alex Example", "Second")));
        var first = (ThreadCommentRow)row.Items[0];
        var second = (ThreadCommentRow)row.Items[1];

        row.Update(Thread(1, ThreadStatus.Fixed, ("Ivo Sample", "First"), ("Alex Example", "Second, edited"), ("Ivo Sample", "Third")), _now);

        await Assert.That(row.Items[0]).IsSameReferenceAs(first);
        await Assert.That(row.Items[1]).IsSameReferenceAs(second);
        await Assert.That(second.Content).IsEqualTo("Second, edited");
        await Assert.That(first.Content).IsEqualTo("First");
        await Assert.That(row.Items.Count).IsEqualTo(3);
        await Assert.That(row.StatusText).IsEqualTo("Resolved");
        await Assert.That(row.IsUnresolved).IsFalse();
    }

    [Test]
    public async Task A_long_thread_shows_the_first_the_earlier_count_and_the_last_two_until_expanded()
    {
        var comments = Enumerable.Range(1, 7).Select(i => ("Ivo Sample", $"Comment {i}")).ToArray();
        var row = NewRow(Thread(4, ThreadStatus.Active, comments));

        await Assert.That(row.IsLong).IsTrue();
        await Assert.That(row.Items.Select(i => i.Key)).IsEquivalentTo([1, 0, 6, 7]);
        await Assert.That(((EarlierRepliesRow)row.Items[1]).Text).IsEqualTo("4 earlier replies");
        var last = row.Items[3];

        row.ToggleExpanded();
        await Assert.That(row.Items.Select(i => i.Key)).IsEquivalentTo([1, 2, 3, 4, 5, 6, 7]);
        await Assert.That(row.Items[6]).IsSameReferenceAs(last);

        // A reload with one more comment keeps it expanded.
        row.Update(Thread(4, ThreadStatus.Active, [.. comments, ("Alex Example", "Comment 8")]), _now);
        await Assert.That(row.IsExpanded).IsTrue();
        await Assert.That(row.Items.Count).IsEqualTo(8);
    }

    [Test]
    public async Task A_thread_of_four_comments_is_not_collapsed()
    {
        var row = NewRow(Thread(2, ThreadStatus.Active, [.. Enumerable.Range(1, ThreadRow.CollapseAbove).Select(i => ("Ivo Sample", $"C{i}"))]));

        await Assert.That(row.IsLong).IsFalse();
        await Assert.That(row.Items.Count).IsEqualTo(ThreadRow.CollapseAbove);
    }

    [Test]
    public async Task Files_are_mapped_sorted_by_folder_and_all_shown()
    {
        var entries = Enumerable.Range(1, 340)
            .Select(i => new GitPullRequestChange(i, i, i % 2 == 0 ? VersionControlChangeType.Add : VersionControlChangeType.Edit, new GitChangeItem($"/z/File{i:D4}.cs", false, null), null))
            .Append(new GitPullRequestChange(9000, 9000, VersionControlChangeType.Edit, new GitChangeItem("/a", true, null), null))
            .Append(new GitPullRequestChange(9001, 9001, VersionControlChangeType.Delete | VersionControlChangeType.Rename, new GitChangeItem("/a/Gone.cs", false, null), "/a/Old.cs"))
            .Append(new GitPullRequestChange(9002, 9002, VersionControlChangeType.Edit, new GitChangeItem("/README.md", false, null), null))
            .ToList();

        var files = LoadPullRequestFiles.Map(new GitPullRequestIterationChanges(entries, 0, 0));

        await Assert.That(files.Read).IsEqualTo(342);
        await Assert.That(files.Shown.Count).IsEqualTo(342);
        await Assert.That(files.Shown[0].Path).IsEqualTo("/README.md");
        await Assert.That(files.Shown[0].Folder).IsEqualTo(string.Empty);
        await Assert.That(files.Shown[1].Kind).IsEqualTo(FileChangeKind.Deleted);
        await Assert.That(files.MoreText).IsNull();
        await Assert.That(files.Deleted).IsEqualTo(1);

        var paged = LoadPullRequestFiles.Map(new GitPullRequestIterationChanges(entries.Take(3).ToList(), 1000, 1000));
        await Assert.That(paged.CountText).IsEqualTo("3+");
        await Assert.That(paged.MoreText).IsEqualTo("More files than the 3 read: open them all in the browser");
    }

    [Test]
    [Arguments("edit", FileChangeKind.Edited)]
    [Arguments("add", FileChangeKind.Added)]
    [Arguments("delete", FileChangeKind.Deleted)]
    [Arguments("edit, rename", FileChangeKind.Renamed)]
    [Arguments("rename", FileChangeKind.Renamed)]
    [Arguments("encoding", FileChangeKind.Edited)]
    [Arguments("17", FileChangeKind.Deleted)]
    public async Task Change_types_read_as_kinds(string text, FileChangeKind kind) =>
        await Assert.That(LoadPullRequestFiles.Kind(ChangeTypeConverter.Parse(text))).IsEqualTo(kind);

    [Test]
    public async Task A_files_link_opens_the_files_view_at_its_path()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        var pr = panel.CreatedByMe.Single(r => r.Id == 4821).Snapshot!;

        var url = LoadPullRequestFiles.FilesUrl(fixtures.Connection, pr, "/src/Export/Retry Budget.cs");

        await Assert.That(url.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files&path=%2Fsrc%2FExport%2FRetry%20Budget.cs");
    }

    private static ThreadRow NewRow(PullRequestThread thread)
    {
        var pipeline = new ActionPipeline();
        var none = new BoundActions<ThreadSubject>(pipeline, () => null);
        var action = none.Add(PullRequestActions.Reply, null, (Func<ThreadSubject, ActionRequest>)(_ => null!));
        return new ThreadRow(thread, _now, new CommentRendering(null, new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })), action, action, action);
    }

    private static PullRequestThread Thread(int id, ThreadStatus status, params (string Author, string Content)[] comments) =>
        new(id, status, null, null, [.. comments.Select((c, i) => new ThreadComment(i + 1, c.Author, c.Content, _now.AddMinutes(-i)))]);
}
