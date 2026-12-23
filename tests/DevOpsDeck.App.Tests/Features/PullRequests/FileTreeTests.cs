using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>The file tree's model (folders, order, counts, filter, first state), its rows and the column's rule.</summary>
public class FileTreeTests
{
    private static ChangedFile Edited(string path, string blob = "b1") => new(path, FileChangeKind.Edited, null, blob);

    private static FileTree Sample() => FileTree.Build(
    [
        Edited("/api/src/Orders/Features/Orders/OrderController.cs"),
        Edited("/api/src/Orders/Features/Orders/OrderService.cs"),
        Edited("/api/src/Orders/Features/Billing/Invoice.cs"),
        Edited("/api/tests/OrderTests.cs"),
        Edited("/README.md"),
        Edited("/a.txt"),
        Edited("/docs/guide/intro.md"),
    ]);

    [Test]
    public async Task One_child_folder_chains_are_one_folder_and_folders_come_before_files()
    {
        var tree = Sample();

        await Assert.That(tree.Root.Folders.Select(f => f.Name)).IsEquivalentTo(["api", "docs/guide"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tree.Root.Files.Select(f => f.Name)).IsEquivalentTo(["a.txt", "README.md"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var api = tree.FolderAt("api")!;
        await Assert.That(api.Folders.Select(f => f.Name)).IsEquivalentTo(["src/Orders/Features", "tests"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var features = tree.FolderAt("api/src/Orders/Features")!;
        await Assert.That(features.Depth).IsEqualTo(1);
        await Assert.That(features.Parent).IsSameReferenceAs(api);
        await Assert.That(features.Folders.Select(f => f.Name)).IsEquivalentTo(["Billing", "Orders"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tree.FolderAt("api/src")).IsNull();
        await Assert.That(api.FileCount).IsEqualTo(4);
        await Assert.That(tree.Root.FileCount).IsEqualTo(7);

        // The tree's order: folders first, depth first, then each folder's files.
        await Assert.That(tree.Files.Select(f => f.Name)).IsEquivalentTo(
            ["Invoice.cs", "OrderController.cs", "OrderService.cs", "OrderTests.cs", "intro.md", "a.txt", "README.md"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tree.AncestorsOf("/api/src/Orders/Features/Orders/OrderService.cs").Select(f => f.Path))
            .IsEquivalentTo(["api", "api/src/Orders/Features", "api/src/Orders/Features/Orders"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tree.AncestorsOf("/README.md")).IsEmpty();
        await Assert.That(tree.FolderOf("/README.md")).IsSameReferenceAs(tree.Root);
        await Assert.That(tree.FolderOf("/missing.cs")).IsNull();
    }

    [Test]
    public async Task A_path_listed_twice_is_one_file_and_renamed_and_deleted_files_sit_at_their_new_place()
    {
        var tree = FileTree.Build(
        [
            Edited("/src/A.cs", "first"),
            Edited("/src/A.cs", "second"),
            new ChangedFile("/src/New/B.cs", FileChangeKind.Renamed, "/src/Old/B.cs", "b"),
            new ChangedFile("/src/Gone.cs", FileChangeKind.Deleted, null, null, "old"),
        ]);

        await Assert.That(tree.Files.Count).IsEqualTo(3);
        await Assert.That(tree.Files.Single(f => f.Path == "/src/A.cs").ObjectId).IsEqualTo("first");
        await Assert.That(tree.FolderAt("src/New")!.Files.Single().Kind).IsEqualTo(FileChangeKind.Renamed);
        await Assert.That(tree.FolderAt("src/Old")).IsNull();

        // A filter word in the old path finds the renamed file.
        await Assert.That(FileTree.Matches(tree.Files.Single(f => f.Name == "B.cs"), ["old/"])).IsTrue();
    }

    [Test]
    public async Task Visible_rows_skip_collapsed_folders_and_a_filter_keeps_matches_with_their_folders()
    {
        var tree = Sample();
        var collapsed = new HashSet<string>(StringComparer.Ordinal) { "api" };

        var rows = tree.Visible(collapsed);
        await Assert.That(rows.Select(r => r.Key)).IsEquivalentTo(
            ["d:api", "d:docs/guide", "f:/docs/guide/intro.md", "f:/a.txt", "f:/README.md"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(rows[2].Depth).IsEqualTo(1);
        await Assert.That(rows[3].Depth).IsEqualTo(0);

        // Every word anywhere in the path, ignoring case; collapsed folders open while filtering.
        var words = FileTree.Words("  order  SERVICE ");
        var filtered = tree.Visible(collapsed, f => FileTree.Matches(f, words), expandAll: true);
        await Assert.That(filtered.Select(r => r.Key)).IsEquivalentTo(
            ["d:api", "d:api/src/Orders/Features", "d:api/src/Orders/Features/Orders", "f:/api/src/Orders/Features/Orders/OrderService.cs"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(FileTree.Words("   ")).IsEmpty();
    }

    [Test]
    public async Task Totals_count_files_threads_and_viewed_files_under_each_folder()
    {
        var tree = Sample();

        var totals = tree.Totals(f => f.Name.StartsWith("Order", StringComparison.Ordinal) ? 2 : 0, f => f.Name.EndsWith(".md", StringComparison.Ordinal));

        await Assert.That(totals["api"]).IsEqualTo(new FileTreeTotals(4, 6, 0));
        await Assert.That(totals["api/src/Orders/Features/Orders"]).IsEqualTo(new FileTreeTotals(2, 4, 0));
        await Assert.That(totals["docs/guide"]).IsEqualTo(new FileTreeTotals(1, 0, 1));
        await Assert.That(totals[string.Empty]).IsEqualTo(new FileTreeTotals(7, 6, 2));
    }

    [Test]
    public async Task Up_to_the_threshold_everything_starts_expanded_beyond_it_only_the_open_files_folders()
    {
        await Assert.That(Sample().InitialCollapsed(null)).IsEmpty();

        var many = FileTree.Build(Enumerable.Range(0, FileTree.ExpandedUpTo + 1).Select(i => Edited($"/f{i % 5}/sub{i % 3}/File{i:D4}.cs")));
        var first = many.InitialCollapsed(null);
        var opened = many.InitialCollapsed("/f3/sub1/File0013.cs");

        await Assert.That(first).DoesNotContain("f0");
        await Assert.That(first).DoesNotContain("f0/sub0");
        await Assert.That(first).Contains("f1");
        await Assert.That(first).Contains("f0/sub1");
        await Assert.That(opened).DoesNotContain("f3");
        await Assert.That(opened).DoesNotContain("f3/sub1");
        await Assert.That(opened).Contains("f0");
        await Assert.That(opened.Count).IsEqualTo(many.Folders.Count() - 2);
    }

    private sealed class Harness
    {
        public Harness()
        {
            Tree = new FileTreeViewModel(
                f => new FileRow(f, Opened, new RelayCommand<FileRow>(_ => { })),
                (files, viewed) =>
                {
                    Tree!.Viewed.Set(files, viewed, DateTimeOffset.UnixEpoch);
                    Tree.ViewedChanged();
                },
                _ => Task.CompletedTask);
        }

        public FileTreeViewModel Tree { get; }

        public List<string> OpenedPaths { get; } = [];

        private RelayCommand<FileRow> Opened => new(f => OpenedPaths.Add(f!.Path));
    }

    private static readonly ChangedFile[] _files =
    [
        Edited("/api/src/Orders/Features/Orders/OrderController.cs"),
        Edited("/api/src/Orders/Features/Orders/OrderService.cs"),
        Edited("/api/tests/OrderTests.cs"),
        Edited("/README.md"),
    ];

    [Test]
    public async Task Rows_follow_collapse_and_the_set_survives_a_refresh_and_a_new_iteration()
    {
        var harness = new Harness();
        var tree = harness.Tree;
        var collapsed = tree.Show(_files, null);
        await Assert.That(tree.Rows.Count).IsEqualTo(7);
        var orders = tree.Rows.OfType<FileFolderRow>().Single(f => f.Folder.Path == "api/src/Orders/Features/Orders");
        var serviceRow = tree.FileRows.Single(f => f.Name == "OrderService.cs");

        tree.Toggle(orders);
        await Assert.That(collapsed).Contains("api/src/Orders/Features/Orders");
        await Assert.That(tree.Rows.Count).IsEqualTo(5);
        await Assert.That(orders.IsExpanded).IsFalse();

        // A refresh with the same files keeps the rows and the collapsed folder.
        tree.Show(_files, collapsed);
        await Assert.That(tree.Rows.Count).IsEqualTo(5);
        await Assert.That(tree.Rows).Contains(orders);

        // A new iteration (a file added, another changed) keeps the set; a changed file gets a new row.
        var next = _files.Select(f => f.Name == "OrderService.cs" ? f with { ObjectId = "b2" } : f).Append(Edited("/api/tests/More.cs")).ToList();
        tree.Show(next, collapsed);
        await Assert.That(orders.IsExpanded).IsFalse();
        await Assert.That(tree.FileRows.Single(f => f.Name == "OrderService.cs")).IsNotSameReferenceAs(serviceRow);
        await Assert.That(tree.Rows.OfType<FileRow>().Any(f => f.Name == "More.cs")).IsTrue();

        tree.ExpandAll();
        await Assert.That(collapsed).IsEmpty();
        tree.SetOpen("/README.md");
        tree.CollapseAll();
        await Assert.That(tree.Rows.Count).IsEqualTo(2);
        tree.SetOpen("/api/tests/OrderTests.cs");
        await Assert.That(collapsed).DoesNotContain("api");
        await Assert.That(collapsed).DoesNotContain("api/tests");
        await Assert.That(tree.Current).IsSameReferenceAs(tree.FileRows.Single(f => f.Name == "OrderTests.cs"));
        await Assert.That(tree.FileRows.Single(f => f.Name == "OrderTests.cs").IsOpen).IsTrue();
    }

    [Test]
    public async Task Bulk_collapse_keeps_the_open_files_ancestors_and_moves_the_cursor_to_a_visible_folder()
    {
        var tree = new Harness().Tree;
        tree.Show(_files, null);
        tree.ExpandAll();
        tree.SetOpen("/api/tests/OrderTests.cs");
        tree.PutCursor(tree.FileRows.Single(row => row.Name == "OrderService.cs"));

        tree.CollapseAll();
        await Assert.That(tree.Rows.OfType<FileRow>().Select(row => row.Name)).Contains("OrderTests.cs");
        await Assert.That((tree.Current as FileFolderRow)?.Folder.Path).IsEqualTo("api/src/Orders/Features/Orders");
        await Assert.That(tree.Rows.OfType<FileRow>().Select(row => row.Name)).DoesNotContain("OrderService.cs");
    }

    [Test]
    public async Task Keys_walk_rows_fold_folders_and_open_files()
    {
        var harness = new Harness();
        var tree = harness.Tree;
        IPaneLinks links = tree;
        tree.Show(_files, null);

        await Assert.That(links.Move(1)).IsTrue();
        await Assert.That(tree.Current).IsTypeOf<FileFolderRow>();
        var api = (FileFolderRow)tree.Current!;

        // Left on an open folder closes it; again goes nowhere (a top folder); Right opens it, then goes to its first row.
        await Assert.That(links.Fold(-1)).IsTrue();
        await Assert.That(api.IsExpanded).IsFalse();
        await Assert.That(links.Fold(-1)).IsFalse();
        await Assert.That(links.Fold(1)).IsTrue();
        await Assert.That(api.IsExpanded).IsTrue();
        await Assert.That(links.Fold(1)).IsTrue();
        await Assert.That(((FileFolderRow)tree.Current!).Folder.Path).IsEqualTo("api/src/Orders/Features/Orders");

        // Down to a file, Right does nothing, Left goes to its folder, Enter on a file opens it.
        links.Move(1);
        await Assert.That(tree.Current).IsTypeOf<FileRow>();
        await Assert.That(links.Fold(1)).IsFalse();
        await Assert.That(links.Fold(-1)).IsTrue();
        await Assert.That(((FileFolderRow)tree.Current!).Folder.Path).IsEqualTo("api/src/Orders/Features/Orders");
        links.Move(2);
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(harness.OpenedPaths).IsEquivalentTo(["/api/src/Orders/Features/Orders/OrderService.cs"]);

        // Enter on a folder folds it.
        links.Move(-2);
        await Assert.That(links.OpenCurrent()).IsTrue();
        await Assert.That(((FileFolderRow)tree.Current!).IsExpanded).IsFalse();
    }

    [Test]
    public async Task The_filter_shows_matches_with_their_folders_counts_them_and_Esc_clears_it()
    {
        var harness = new Harness();
        var tree = harness.Tree;
        var backFrom = 0;
        tree.Back = () => ++backFrom > 0;
        var collapsed = tree.Show(_files, null);
        tree.Toggle(tree.Rows.OfType<FileFolderRow>().First());

        tree.FilterText = "order cs";
        await Assert.That(tree.MatchText).IsEqualTo("3 of 4 files");
        await Assert.That(tree.Rows.OfType<FileRow>().Count()).IsEqualTo(3);
        await Assert.That(tree.Rows.OfType<FileFolderRow>().All(f => f.IsExpanded)).IsTrue();
        await Assert.That(collapsed).Contains("api");

        tree.FilterText = "nothing-like-this";
        await Assert.That(tree.Rows).IsEmpty();
        await Assert.That(tree.NoMatchText).IsEqualTo("No changed file matches the filter.");

        // Esc (Back) clears the filter first, then goes back; the folder collapsed before is collapsed again.
        await Assert.That(((IPaneLinks)tree).Back()).IsTrue();
        await Assert.That(tree.FilterText).IsNull();
        await Assert.That(backFrom).IsEqualTo(0);
        await Assert.That(tree.Rows.Count).IsEqualTo(2);
        await Assert.That(((IPaneLinks)tree).Back()).IsTrue();
        await Assert.That(backFrom).IsEqualTo(1);
    }

    [Test]
    public async Task Viewed_marks_count_per_folder_a_folder_marks_what_it_shows_and_Hide_viewed_hides_them()
    {
        var harness = new Harness();
        var tree = harness.Tree;
        tree.Show(_files, null);
        var orders = tree.Rows.OfType<FileFolderRow>().Single(f => f.Folder.Path == "api/src/Orders/Features/Orders");
        var api = tree.Rows.OfType<FileFolderRow>().Single(f => f.Folder.Path == "api");

        await Assert.That(tree.ToggleViewed(tree.FileRows.Single(f => f.Name == "OrderService.cs"))).IsTrue();
        await Assert.That(orders.CountText).IsEqualTo("1/2");
        await Assert.That(orders.ViewedState).IsNull();
        await Assert.That(api.CountText).IsEqualTo("1/3");
        await Assert.That(tree.ViewedCount).IsEqualTo(1);

        // The folder's box marks every file under it, then (all viewed) clears them.
        orders.ToggleViewedCommand.Execute(null);
        await Assert.That(orders.ViewedState == true).IsTrue();
        await Assert.That(tree.ViewedCount).IsEqualTo(2);
        orders.ToggleViewedCommand.Execute(null);
        await Assert.That(tree.ViewedCount).IsEqualTo(0);

        // With a filter it marks only the files it shows.
        tree.FilterText = "controller";
        api.ToggleViewedCommand.Execute(null);
        tree.FilterText = null;
        await Assert.That(tree.ViewedCount).IsEqualTo(1);
        await Assert.That(tree.FileRows.Single(f => f.Name == "OrderController.cs").IsViewed).IsTrue();

        // The next file not viewed, round from the end; Hide viewed takes viewed files and emptied folders away.
        await Assert.That(tree.NextNotViewed("/README.md")!.Name).IsEqualTo("OrderService.cs");
        await Assert.That(tree.NextNotViewed(null)!.Name).IsEqualTo("OrderService.cs");
        tree.HideViewed = true;
        await Assert.That(tree.Rows.OfType<FileRow>().Any(f => f.IsViewed)).IsFalse();
        await Assert.That(tree.MatchText).IsEqualTo("3 of 4 files");
        foreach (var file in tree.FileRows.Where(f => !f.IsViewed).ToList())
        {
            tree.ToggleViewed(file);
        }

        await Assert.That(tree.Rows).IsEmpty();
        await Assert.That(tree.NoMatchText).IsEqualTo("Every file is viewed.");
        await Assert.That(tree.NextNotViewed("/README.md")).IsNull();
    }

    [Test]
    public async Task A_mark_counts_only_while_the_file_is_what_was_marked()
    {
        var marks = new FileViewedMarks();
        var file = Edited("/src/A.cs", "blob-1");
        var deleted = new ChangedFile("/src/Gone.cs", FileChangeKind.Deleted, null, null, "old-1");

        var (set, cleared) = marks.Set([file, deleted], viewed: true, DateTimeOffset.UnixEpoch);
        await Assert.That(set.Select(m => m.Blob)).IsEquivalentTo(["blob-1", "deleted:old-1"]);
        await Assert.That(cleared).IsEmpty();
        await Assert.That(marks.StateOf(file)).IsEqualTo(FileViewedState.Viewed);
        await Assert.That(marks.StateOf(deleted)).IsEqualTo(FileViewedState.Viewed);

        // Pushed again: the blob differs, so the file is changed since viewed, which counts as not viewed.
        var pushed = file with { ObjectId = "blob-2" };
        await Assert.That(marks.StateOf(pushed)).IsEqualTo(FileViewedState.ChangedSinceViewed);
        await Assert.That(marks.IsViewed(pushed)).IsFalse();
        await Assert.That(marks.StateOf(Edited("/src/B.cs"))).IsEqualTo(FileViewedState.NotViewed);

        var (_, gone) = marks.Set([file], viewed: false, DateTimeOffset.UnixEpoch);
        await Assert.That(gone).IsEquivalentTo(["/src/A.cs"]);
        await Assert.That(marks.StateOf(file)).IsEqualTo(FileViewedState.NotViewed);
    }

    private static readonly FileTreeLimits _limits = FileTreeLimits.Standard;

    [Test]
    public async Task The_column_shows_while_the_diff_keeps_its_minimum_beside_it()
    {
        // At the pane's minimum: tree 180, divider 4, diff 480.
        var atMin = FileTreeLayout.Compute(_limits.PaneMin, null, FileTreeChoice.Shown, sideBySideChosen: false, _limits);
        await Assert.That(atMin.Shown).IsTrue();
        await Assert.That(atMin.Width).IsEqualTo(_limits.Min);

        var below = FileTreeLayout.Compute(_limits.PaneMin - 1, null, FileTreeChoice.Shown, sideBySideChosen: false, _limits);
        await Assert.That(below.Shown).IsFalse();
        await Assert.That(below.CanToggle).IsFalse();
        await Assert.That(below.ToolTip).Contains("needs a pane of at least 664 px");

        var wide = FileTreeLayout.Compute(1200, 300, FileTreeChoice.Shown, sideBySideChosen: false, _limits);
        await Assert.That(wide.Width).IsEqualTo(300);
        var tooWide = FileTreeLayout.Compute(900, 600, FileTreeChoice.Shown, sideBySideChosen: false, _limits);
        await Assert.That(tooWide.Width).IsEqualTo(900 - _limits.Splitter - _limits.DiffMin);

        var hidden = FileTreeLayout.Compute(1200, null, FileTreeChoice.Hidden, sideBySideChosen: false, _limits);
        await Assert.That(hidden.Shown).IsFalse();
        await Assert.That(hidden.CanToggle).IsTrue();
        await Assert.That(FileTreeLayout.Toggle(FileTreeChoice.Hidden, hidden)).IsEqualTo(FileTreeChoice.Shown);
        await Assert.That(FileTreeLayout.Toggle(FileTreeChoice.Shown, wide)).IsEqualTo(FileTreeChoice.Hidden);
    }

    [Test]
    public async Task With_side_by_side_the_tree_narrows_then_gives_way_unless_pinned()
    {
        // Room for side by side (760) and the tree at its minimum (180): the tree narrows.
        var narrowed = FileTreeLayout.Compute(1000, null, FileTreeChoice.Shown, sideBySideChosen: true, _limits);
        await Assert.That(narrowed.Shown).IsTrue();
        await Assert.That(narrowed.Width).IsEqualTo(1000 - _limits.Splitter - _limits.SideBySideMin);

        // Not enough: the tree gives way so the diff stays side by side, and B pins it.
        var gaveWay = FileTreeLayout.Compute(900, null, FileTreeChoice.Shown, sideBySideChosen: true, _limits);
        await Assert.That(gaveWay.Shown).IsFalse();
        await Assert.That(gaveWay.GaveWay).IsTrue();
        await Assert.That(gaveWay.CanToggle).IsTrue();
        await Assert.That(FileTreeLayout.Toggle(FileTreeChoice.Shown, gaveWay)).IsEqualTo(FileTreeChoice.Pinned);

        var pinned = FileTreeLayout.Compute(900, null, FileTreeChoice.Pinned, sideBySideChosen: true, _limits);
        await Assert.That(pinned.Shown).IsTrue();
        await Assert.That(FileTreeLayout.Toggle(FileTreeChoice.Pinned, pinned)).IsEqualTo(FileTreeChoice.Hidden);

        // A pane too narrow for side by side anyway: the tree stays (the diff is unified there whatever).
        var narrowPane = FileTreeLayout.Compute(700, null, FileTreeChoice.Shown, sideBySideChosen: true, _limits);
        await Assert.That(narrowPane.Shown).IsTrue();
    }
}
