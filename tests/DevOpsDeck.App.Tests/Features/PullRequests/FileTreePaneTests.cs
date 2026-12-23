using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The file tree in the pull request pane (!4821 in the fixtures): on the Files tab, beside a diff, its keys and actions,
/// the viewed marks kept in the store, what is kept across selections, and the requests (none of its own).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class FileTreePaneTests
{
    private const string Budget = "/src/Export/RetryBudget.cs";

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

    private static FileRow File(PullRequestDetailViewModel detail, string path) => detail.FileTree.FileRows.Single(f => f.Path == path);

    [Test]
    public async Task The_Files_tab_shows_the_tree_and_the_tree_stays_beside_an_open_diff_with_no_request_of_its_own()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        detail.PaneWidth = 1000;

        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileTree);
        await Assert.That(detail.FileTree.Rows.OfType<FileFolderRow>().Count()).IsEqualTo(6);
        await Assert.That(detail.FileTree.Rows.OfType<FileRow>().Count()).IsEqualTo(9);

        var before = fixtures.Requests.Count;
        await detail.OpenDiff(File(detail, Budget));
        await detail.AllLoaded;

        // Opening an edited file still reads its two blobs and nothing more.
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before + 2);
        await Assert.That(detail.IsFileTreeBeside).IsTrue();
        await Assert.That(detail.TreeColumn.Width).IsEqualTo(FileTreeLimits.Standard.Width);
        await Assert.That(File(detail, Budget).IsOpen).IsTrue();
        await Assert.That(detail.FileTree.Current).IsSameReferenceAs(File(detail, Budget));
        await Assert.That(detail.FileDiff.IsTreeShown).IsTrue();

        // A pane too narrow for both: the diff takes it, and the toggle says why it is off.
        detail.PaneWidth = 440;
        await Assert.That(detail.IsFileTreeBeside).IsFalse();
        await Assert.That(detail.FileDiff.CanToggleTree).IsFalse();
        await Assert.That(detail.FileDiff.TreeToggleToolTip).Contains("440 px");
        await Assert.That(detail.StartAction(PullRequestActions.ToggleFileTree.Name)).IsFalse();

        // B hides it (saved), B shows it again.
        detail.PaneWidth = 1000;
        await Assert.That(detail.StartAction(PullRequestActions.ToggleFileTree.Name)).IsTrue();
        await Assert.That(detail.IsFileTreeBeside).IsFalse();
        await Assert.That(test.Services.Settings.Current.DiffOptions.FileTree).IsEqualTo(FileTreeChoice.Hidden);
        await Assert.That(detail.StartAction(PullRequestActions.ToggleFileTree.Name)).IsTrue();
        await Assert.That(detail.IsFileTreeBeside).IsTrue();
        detail.SaveTreeWidth(300.4);
        await Assert.That(test.Services.Settings.Current.DiffOptions.FileTreeWidth).IsEqualTo(300);
        await Assert.That(detail.TreeColumn.Width).IsEqualTo(300);
    }

    [Test]
    public async Task F_moves_the_keys_into_the_tree_where_j_k_Left_Right_and_Enter_act_on_rows_and_Esc_goes_back_to_the_diff()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        detail.PaneWidth = 1000;
        await detail.OpenDiff(File(detail, Budget));
        await detail.AllLoaded;
        var page = new Page(detail);
        page.Panes.Focus(Pane.Detail);
        var map = new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]);
        bool Press(Key key, KeyModifiers modifiers = KeyModifiers.None) => PaneKeys.Apply(PaneKeys.Route(Pane.Detail, key, modifiers, map), page, out _);

        // Left and Right belong to the diff (it scrolls sideways): the router leaves them.
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileDiff);
        await Assert.That(Press(Key.Left)).IsFalse();

        await Assert.That(Press(Key.F)).IsTrue();
        await Assert.That(detail.IsFileTreeFocused).IsTrue();
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileTree);

        // From the open file: Left goes to its folder, Left again collapses it, Right opens it.
        await Assert.That(Press(Key.Left)).IsTrue();
        var folder = (FileFolderRow)detail.FileTree.Current!;
        await Assert.That(folder.Folder.Path).IsEqualTo("src/Export");
        await Assert.That(Press(Key.Left)).IsTrue();
        await Assert.That(folder.IsExpanded).IsFalse();
        await Assert.That(Press(Key.Right)).IsTrue();
        await Assert.That(folder.IsExpanded).IsTrue();

        // j to a file and Enter opens its diff in place: the tree stays, with the keys.
        Press(Key.J);
        Press(Key.J);
        var next = (FileRow)detail.FileTree.Current!;
        await Assert.That(Press(Key.Enter)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.File).IsSameReferenceAs(next.File);
        await Assert.That(detail.IsFileTreeFocused).IsTrue();

        // Esc in the tree gives the keys back to the diff; Esc in the diff goes back to the Files tab.
        await Assert.That(Press(Key.Escape)).IsTrue();
        await Assert.That(detail.IsFileTreeFocused).IsFalse();
        await Assert.That(detail.IsDiffOpen).IsTrue();
        await Assert.That(Press(Key.Escape)).IsTrue();
        await Assert.That(detail.IsDiffOpen).IsFalse();
        await Assert.That(detail.PaneLinks).IsSameReferenceAs(detail.FileTree);
    }

    [Test]
    public async Task Viewed_marks_are_kept_per_pull_request_and_a_new_push_shows_the_file_changed()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;
        await detail.OpenDiff(File(detail, Budget));
        await detail.AllLoaded;
        var before = fixtures.Requests.Count;

        await Assert.That(detail.StartAction(PullRequestActions.ToggleViewed.Name)).IsTrue();
        await detail.ViewedWrites;
        await Assert.That(detail.FileDiff.IsViewed).IsTrue();
        await Assert.That(File(detail, Budget).IsViewed).IsTrue();
        await Assert.That(detail.FilesSummaryText).EndsWith(" · 1 of 9 viewed");

        // The next file not viewed: after RetryBudget.cs in the tree's order.
        await Assert.That(detail.StartAction(PullRequestActions.NextUnviewedFile.Name)).IsTrue();
        await detail.AllLoaded;
        await Assert.That(detail.FileDiff.File!.Path).IsEqualTo("/src/Export/RetryPolicy.cs");

        // Stored on this machine: nothing sent to Azure DevOps, only the files' contents read.
        var marks = await test.Snapshots.GetViewedFilesAsync(fixtures.Connection.CacheKey, $"{detail.Selected!.Snapshot!.RepositoryId}/4821");
        await Assert.That(marks.Select(m => (m.Path, m.Blob))).IsEquivalentTo([(Budget, File(detail, Budget).File.ObjectId!)]);
        var others = fixtures.Requests.Skip(before).Where(r => !r.Contains("/blobs/", StringComparison.Ordinal) && !r.Contains("/items?", StringComparison.Ordinal)).ToList();
        await Assert.That(others).IsEmpty();

        // Another pull request and back: the marks are read again from the store.
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4817);
        await detail.AllLoaded;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(File(detail, Budget).IsViewed).IsTrue();

        // A mark of another blob (the file pushed since) is "changed since viewed", which counts as not viewed.
        await test.Snapshots.SetViewedFilesAsync(fixtures.Connection.CacheKey, $"{detail.Selected!.Snapshot!.RepositoryId}/4821",
            [new(Budget, "0000000000000000000000000000000000000000", test.Time.GetUtcNow())], test.Time.GetUtcNow());
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4817);
        await detail.AllLoaded;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(File(detail, Budget).IsChangedSinceViewed).IsTrue();
        await Assert.That(detail.FileTree.ViewedCount).IsEqualTo(0);
    }

    [Test]
    public async Task Collapsed_folders_and_the_filter_actions_survive_a_refresh_and_another_selection()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var ownedFixtures = fixtures;
        using var ownedTest = test;
        using var ownedPanel = panel;
        var detail = panel.Detail;

        await Assert.That(detail.StartAction(PullRequestActions.CollapseAllFiles.Name)).IsTrue();
        await Assert.That(detail.FileTree.Rows.Count).IsEqualTo(4);

        await panel.RefreshAndWaitAsync();
        await detail.AllLoaded;
        await Assert.That(detail.FileTree.Rows.Count).IsEqualTo(4);

        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4817);
        await detail.AllLoaded;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Files);
        await detail.AllLoaded;
        await Assert.That(detail.FileTree.Rows.Count).IsEqualTo(4);

        // files-filter: from another tab shows the Files tab, filtered (folders open while filtering).
        detail.ShowTab(PullRequestTab.Overview);
        await Assert.That(detail.StartAction(PullRequestActions.FilesFilterPrefix + "retry")).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(PullRequestTab.Files);
        await Assert.That(detail.FileTree.MatchText).IsEqualTo("6 of 9 files");
        await Assert.That(detail.StartAction(PullRequestActions.FilesFilterPrefix)).IsTrue();
        await Assert.That(detail.FileTree.Rows.Count).IsEqualTo(4);

        await Assert.That(detail.StartAction(PullRequestActions.HideViewedPrefix + "on")).IsTrue();
        await Assert.That(detail.FileTree.HideViewed).IsTrue();
        await Assert.That(detail.StartAction(PullRequestActions.HideViewedPrefix + "maybe")).IsFalse();
        await Assert.That(detail.StartAction(PullRequestActions.ExpandAllFiles.Name)).IsTrue();
        await Assert.That(detail.FileTree.Rows.Count).IsEqualTo(15);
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
