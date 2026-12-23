using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The Coverage tab's rows: the folder tree of a report's source files (<see cref="CoverageTreeRules"/>: the common folder
/// cut, folders summed, chains of single folders joined, every level sorted by not covered), the flat list of modules, and
/// the rows shown (<see cref="CoverageTreeViewModel"/>: open folders per run, the filter, Right and Left, j/k, Ctrl+C).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class CoverageTreeTests
{
    private static CoverageNumber File(string path, long covered, long total, string? flavour = null) =>
        new(path, covered, total) { Kind = path, Flavour = flavour };

    private static CoverageNode Find(IEnumerable<CoverageNode> rows, string name) => rows.Single(r => r.Name == name);

    [Test]
    public async Task Bulk_coverage_folds_publish_once_keep_rows_and_preserve_unfiltered_open_state()
    {
        var tree = CoverageTreeRules.Build(
        [
            File("/s/Api/Controllers/Search.cs", 1, 10),
            File("/s/Api/Program.cs", 9, 10),
            File("/s/Core/Search.cs", 5, 10),
        ]);
        var view = new CoverageTreeViewModel();
        var open = new HashSet<string>(StringComparer.Ordinal);
        view.Show(tree, open);
        var api = view.Rows.Single(row => row.Name == "Api");
        var changes = 0;
        view.RowsChanged += (_, _) => changes++;
        view.ExpandAll();
        await Assert.That(changes).IsEqualTo(1);
        await Assert.That(view.Rows.Count(row => !row.IsFolder)).IsEqualTo(3);
        await Assert.That(open.SetEquals(tree.FolderKeys)).IsTrue();

        view.Filter = "Search.cs";
        view.CollapseAll();
        await Assert.That(view.Rows.All(row => row.IsClosedFolder)).IsTrue();
        view.ExpandAll();
        await Assert.That(view.Rows.Count(row => !row.IsFolder)).IsEqualTo(2);
        view.Filter = string.Empty;
        await Assert.That(view.Rows.Count(row => !row.IsFolder)).IsEqualTo(3);

        view.CollapseAll();
        await Assert.That(open).IsEmpty();
        await Assert.That(view.Rows.Single(row => row.Name == "Api")).IsSameReferenceAs(api);
    }

    [Test]
    public async Task The_agents_common_folder_is_cut_and_folders_sum_their_files()
    {
        var tree = CoverageTreeRules.Build(
        [
            File("/agent/_work/1/s/src/Api/Program.cs", 9, 10),
            File("/agent/_work/1/s/src/Api/Controllers/Search.cs", 50, 100),
            File("/agent/_work/1/s/src/Core/Index.cs", 300, 400),
        ]);

        await Assert.That(tree.IsPaths).IsTrue();
        await Assert.That(tree.Roots.Select(r => r.Name)).IsEquivalentTo(["Core", "Api"], CollectionOrdering.Matching);
        var api = Find(tree.Roots, "Api");
        await Assert.That((api.Covered, api.Total, api.NotCovered, api.Files)).IsEqualTo((59L, 110L, 51L, 2));
        await Assert.That(api.PercentText).IsEqualTo("53.6 %");
        await Assert.That(api.CountText).IsEqualTo("59 / 110");
        await Assert.That(Find(api.Children, "Controllers").Children.Single().Path).IsEqualTo("Api/Controllers/Search.cs");
        await Assert.That(tree.Header).IsEqualTo("Files by lines not covered, most first · 3 files");
    }

    [Test]
    public async Task Backslashes_one_file_and_paths_with_nothing_in_common_are_cut_as_far_as_they_share()
    {
        // A Windows agent's paths.
        var windows = CoverageTreeRules.Build([File(@"D:\a\_work\1\s\src\A\x.cs", 1, 2), File(@"D:\a\_work\1\s\src\B\y.cs", 1, 4)]);
        await Assert.That(windows.Roots.Select(r => r.Path)).IsEquivalentTo(["B", "A"], CollectionOrdering.Matching);
        await Assert.That(windows.Roots[0].Children.Single().Path).IsEqualTo("B/y.cs");

        // One file: every folder is cut, the file is the only row.
        var one = CoverageTreeRules.Build([File("/agent/_work/1/s/src/Only.cs", 3, 4)]);
        await Assert.That(one.Roots.Single().Name).IsEqualTo("Only.cs");
        await Assert.That(one.Roots.Single().IsFolder).IsFalse();
        await Assert.That(one.Header).IsEqualTo("Files by lines not covered, most first · 1 file");

        // Nothing in common: nothing cut.
        var apart = CoverageTreeRules.Build([File("/x/a.cs", 1, 2), File(@"C:\y\b.cs", 1, 2)]);
        await Assert.That(apart.Roots.Select(r => r.Name)).IsEquivalentTo(["C:/y", "x"], CollectionOrdering.Matching);

        // Folders only are cut: a file's own name never is, even when every path ends the same.
        await Assert.That(CoverageTreeRules.CommonFolders([["a", "b", "F.cs"], ["a", "b", "F.cs"]])).IsEqualTo(2);
        await Assert.That(CoverageTreeRules.CommonFolders([["a", "F.cs"], ["a", "b", "G.cs"]])).IsEqualTo(1);
        await Assert.That(CoverageTreeRules.CommonFolders([])).IsEqualTo(0);
    }

    [Test]
    public async Task A_chain_of_single_folders_is_one_row()
    {
        var tree = CoverageTreeRules.Build(
        [
            File("/s/Shared/Text/Folding/Unicode/Accent.cs", 1, 10),
            File("/s/Shared/Text/Folding/Unicode/Case.cs", 9, 10),
            File("/s/Shared/Text/Normaliser.cs", 5, 10),
            File("/s/Other/Deep/Er/Still/File.cs", 1, 2),
        ]);

        // Other/Deep/Er/Still holds one file: one row. Text holds a file and a folder: its own row, then Folding/Unicode.
        await Assert.That(tree.Roots.Select(r => r.Name)).IsEquivalentTo(["Shared/Text", "Other/Deep/Er/Still"], CollectionOrdering.Matching);
        var text = tree.Roots[0];
        await Assert.That(text.Children.Select(c => c.Name)).IsEquivalentTo(["Folding/Unicode", "Normaliser.cs"], CollectionOrdering.Matching);
        await Assert.That(text.Children[0].Path).IsEqualTo("Shared/Text/Folding/Unicode");
        await Assert.That(text.Children[0].Children[0].Path).IsEqualTo("Shared/Text/Folding/Unicode/Accent.cs");
    }

    [Test]
    public async Task Every_level_is_sorted_by_not_covered_most_first_then_by_name()
    {
        var tree = CoverageTreeRules.Build(
        [
            File("/s/A/small.cs", 1, 3),      // 2 not covered
            File("/s/A/big.cs", 10, 100),     // 90
            File("/s/A/Tie.cs", 8, 10),       // 2
            File("/s/B/b.cs", 1, 200),        // 199
            File("/s/C.cs", 0, 50),           // 50
        ]);

        await Assert.That(tree.Roots.Select(r => (r.Name, r.NotCovered))).IsEquivalentTo([("B", 199L), ("A", 94L), ("C.cs", 50L)], CollectionOrdering.Matching);
        await Assert.That(Find(tree.Roots, "A").Children.Select(c => c.Name)).IsEquivalentTo(["big.cs", "small.cs", "Tie.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Modules_that_are_not_paths_are_the_same_rows_flat()
    {
        var tree = CoverageTreeRules.Build([File("Sample.Api.dll", 90, 100), File("Sample.Core.dll", 10, 100), File("Sample.Data.dll", 50, 100)]);

        await Assert.That(tree.IsPaths).IsFalse();
        await Assert.That(tree.Roots.All(r => !r.IsFolder)).IsTrue();
        await Assert.That(tree.Roots.Select(r => r.Name)).IsEquivalentTo(["Sample.Core.dll", "Sample.Data.dll", "Sample.Api.dll"], CollectionOrdering.Matching);
        await Assert.That(tree.Header).IsEqualTo("Modules by lines not covered, most first · 3 modules");

        // One path among three modules: not a tree, and its name is shown whole.
        var mostlyModules = CoverageTreeRules.Build([File("Sample.Api.dll", 1, 2), File("Sample.Core.dll", 1, 2), File("Sample.Data.dll", 1, 2), File("/s/x.cs", 1, 2)]);
        await Assert.That(mostlyModules.IsPaths).IsFalse();
        await Assert.That(mostlyModules.Roots.Select(r => r.Name)).Contains("/s/x.cs");

        // Modules that gave blocks only say so; a mix says "not covered".
        var blocks = CoverageTreeRules.Build([new CoverageNumber("A.dll", 1, 2) { Kind = "A.dll", Measure = "blocks" }]);
        await Assert.That(blocks.Header).IsEqualTo("Modules by blocks not covered, most first · 1 module");
        var mixed = CoverageTreeRules.Build([new CoverageNumber("A.dll", 1, 2) { Kind = "A.dll", Measure = "blocks" }, File("B.dll", 1, 2)]);
        await Assert.That(mixed.Header).StartsWith("Modules by not covered");
    }

    [Test]
    public async Task Past_the_cap_the_entries_with_the_most_not_covered_are_kept_and_the_header_says_so()
    {
        var entries = Enumerable.Range(0, CoverageTreeRules.MaxEntries + 5).Select(i => File($"/s/F{i}.cs", i % 7, 10)).ToList();

        var tree = CoverageTreeRules.Build(entries);

        await Assert.That(tree.Entries).IsEqualTo(CoverageTreeRules.MaxEntries);
        await Assert.That(tree.Header).EndsWith("· 20,000 files (from the 20,000 entries with the most not covered, of 20,005)");
        await Assert.That(tree.Roots.Min(r => r.NotCovered)).IsGreaterThanOrEqualTo(4L);
    }

    [Test]
    public async Task Two_thousand_files_build_and_open_in_work_that_grows_with_the_files()
    {
        var entries = Enumerable.Range(0, 2000).Select(i => File($"/agent/_work/1/s/src/P{i % 5}/F{i % 40}/G{i % 3}/File{i}.cs", i % 50, 60)).ToList();
        var quarter = entries[..(entries.Count / Growth.Factor)];

        var (tree, rows) = BuildOpenAndFilter(entries);
        await Assert.That(tree.Entries).IsEqualTo(2000);
        await Assert.That(rows.Rows.Count).IsGreaterThan(100);

        // Against a quarter of the files in the same run, not a wall-clock limit (it fails on a busy machine).
        var (allocated, time) = Growth.Ratios(count => BuildOpenAndFilter(count == quarter.Count ? quarter : entries), quarter.Count);
        Console.WriteLine($"{allocated:F2} times the bytes, {time:F2} times the time");
        await Assert.That(allocated).IsLessThan(Growth.AllocatedLimit);
        await Assert.That(time).IsLessThan(Growth.TimeLimit);

        static (CoverageTree Tree, CoverageTreeViewModel Rows) BuildOpenAndFilter(List<CoverageNumber> files)
        {
            var tree = CoverageTreeRules.Build(files);
            var rows = new CoverageTreeViewModel();
            rows.Show(tree, new HashSet<string>(StringComparer.Ordinal));
            foreach (var top in rows.Rows.ToList())
            {
                rows.Toggle(top);
            }

            rows.Filter = "File1";
            return (tree, rows);
        }
    }

    [Test]
    public async Task Top_folders_start_closed_and_open_and_close_with_only_their_rows()
    {
        var rows = new CoverageTreeViewModel();
        var open = new HashSet<string>(StringComparer.Ordinal);
        rows.Show(CoverageTreeRules.Build([File("/s/A/x.cs", 1, 4), File("/s/A/B/y.cs", 1, 2), File("/s/C/z.cs", 1, 2)]), open);
        var changed = 0;
        rows.RowsChanged += (_, _) => changed++;

        await Assert.That(rows.Rows.Select(r => (r.Name, r.IsExpanded))).IsEquivalentTo([("A", false), ("C", false)], CollectionOrdering.Matching);

        var a = rows.Rows[0];
        rows.Toggle(a);
        await Assert.That(rows.Rows.Select(r => (r.Name, r.Depth))).IsEquivalentTo([("A", 0), ("x.cs", 1), ("B", 1), ("C", 0)], CollectionOrdering.Matching);
        await Assert.That(open).Contains("d:s/A/");
        await Assert.That(changed).IsEqualTo(1);

        // A file row toggles nothing.
        rows.Toggle(rows.Rows[1]);
        await Assert.That(rows.Rows.Count).IsEqualTo(4);

        rows.Toggle(a);
        await Assert.That(rows.Rows.Select(r => r.Name)).IsEquivalentTo(["A", "C"], CollectionOrdering.Matching);
        await Assert.That(open).IsEmpty();
    }

    [Test]
    public async Task Right_opens_then_goes_in_and_Left_closes_then_goes_out()
    {
        var rows = new CoverageTreeViewModel();
        rows.Show(CoverageTreeRules.Build([File("/s/A/x.cs", 1, 4), File("/s/C/z.cs", 1, 2)]), new HashSet<string>(StringComparer.Ordinal));
        var a = rows.Rows[0];

        await Assert.That(rows.Fold(a, 1)).IsSameReferenceAs(a);
        await Assert.That(a.IsExpanded).IsTrue();
        var x = rows.Fold(a, 1);
        await Assert.That(x!.Name).IsEqualTo("x.cs");
        await Assert.That(rows.Fold(x, 1)).IsNull();
        await Assert.That(rows.Fold(x, -1)).IsSameReferenceAs(a);
        await Assert.That(rows.Fold(a, -1)).IsSameReferenceAs(a);
        await Assert.That(a.IsExpanded).IsFalse();
        await Assert.That(rows.Fold(a, -1)).IsNull();
    }

    [Test]
    public async Task The_filter_opens_folders_down_to_the_matches_and_clearing_it_brings_back_what_was_open()
    {
        var rows = new CoverageTreeViewModel();
        var open = new HashSet<string>(StringComparer.Ordinal) { "d:s/C/" };
        rows.Show(CoverageTreeRules.Build(
        [
            File("/s/A/Segments/SegmentMerger.cs", 1, 4), File("/s/A/Other.cs", 1, 2), File("/s/C/z.cs", 1, 2), File("/s/D/segment.cs", 1, 9),
        ]), open);

        rows.Filter = "segment";
        await Assert.That(rows.Rows.Select(r => r.Name)).IsEquivalentTo(["D", "segment.cs", "A", "Segments", "SegmentMerger.cs"], CollectionOrdering.Matching);
        await Assert.That(rows.NoMatchText).IsNull();

        // A folder can be closed while filtering; it opens again with the next filter.
        rows.Toggle(rows.Rows[0]);
        await Assert.That(rows.Rows.Select(r => r.Name)).IsEquivalentTo(["D", "A", "Segments", "SegmentMerger.cs"], CollectionOrdering.Matching);
        await Assert.That(open).IsEquivalentTo(["d:s/C/"]);

        rows.Filter = "zzz";
        await Assert.That(rows.Rows).IsEmpty();
        await Assert.That(rows.NoMatchText).IsEqualTo("No file matches \"zzz\".");

        rows.Filter = string.Empty;
        await Assert.That(rows.Rows.Select(r => (r.Name, r.IsExpanded))).IsEquivalentTo([("D", false), ("A", false), ("C", true), ("z.cs", false)], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_runs_file_tree_from_the_fixture_keeps_its_open_folders_for_the_session_and_reads_nothing_more()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9111);
        var detail = page.Panel.Detail;
        var tree = detail.Tests.CoverageTree;

        // 38 files under three top folders, the agent's folder cut; 72.3 % lines in all.
        await Assert.That(tree.Tree.IsPaths).IsTrue();
        await Assert.That(tree.Tree.Entries).IsEqualTo(38);
        await Assert.That(tree.Rows.Select(r => r.Name)).IsEquivalentTo(["Sample.Indexer", "Sample.Search.Api", "Sample.Shared"], CollectionOrdering.Matching);
        await Assert.That(tree.Rows.Sum(r => r.Node.Covered) * 1000 / tree.Rows.Sum(r => r.Node.Total)).IsEqualTo(723L);
        await Assert.That(detail.Tests.CoverageTab.Count).IsEqualTo("72.3 %");

        // Open a folder, look at another run, come back: it is still open; the filter is not kept.
        var before = fixtures.Requests.Count(DefaultFixtures.IsTestsRead);
        tree.Toggle(tree.Rows.Single(r => r.Name == "Sample.Shared"));
        tree.Filter = "Retry";
        await Assert.That(fixtures.Requests.Count(DefaultFixtures.IsTestsRead)).IsEqualTo(before);
        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(tree.Tree.IsPaths).IsFalse();
        await Assert.That(page.StartAction("select-run:9111")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(tree.Filter).IsEqualTo(string.Empty);
        await Assert.That(tree.Rows.Single(r => r.Name == "Sample.Shared").IsExpanded).IsTrue();
        await Assert.That(tree.Rows.Select(r => r.Name)).Contains("Text");
    }

    [Test]
    public async Task J_and_k_walk_the_rows_shown_Right_and_Left_fold_and_Ctrl_C_copies_the_relative_path()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var panes = new PaneFocus();
        using var tab = new PipelineRunItemTab(9111, fixtures.Connection, test.Services, panes: panes);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.Tests.Loaded;
        var detail = tab.Detail;
        detail.ShowTab(RunPaneTab.Coverage);
        CoverageRow[] Walked() => [.. detail.Jobs.Items.Select(i => i.Value).OfType<CoverageRow>()];

        await Assert.That(Walked().Select(r => r.Name)).IsEquivalentTo(detail.Tests.CoverageTree.Rows.Select(r => r.Name), CollectionOrdering.Matching);
        detail.Jobs.MoveTo(v => v is CoverageRow { Name: "Sample.Shared" });

        // Right opens the folder (the cursor stays), Right again goes to its first row, Left goes back out and closes it.
        await Assert.That(detail.Links.Fold(1)).IsTrue();
        await Assert.That(Walked().Length).IsGreaterThan(3);
        await Assert.That(detail.Links.Fold(1)).IsTrue();
        var first = (CoverageRow)detail.Jobs.Current!.Value;
        await Assert.That(first.Parent!.Name).IsEqualTo("Sample.Shared");

        // Ctrl+C with the keyboard beside: the row's path, relative to the agent's folder.
        detail.Jobs.MoveTo(v => v is CoverageRow { IsFolder: false });

        var file = (CoverageRow)detail.Jobs.Current!.Value;
        panes.Focus(Pane.Side);
        await Assert.That(tab.StartAction("copy-id")).IsTrue();
        await test.Services.Actions.LastRun;
        await Assert.That(test.Clipboard.Copied.Last()).IsEqualTo(file.Path);
        await Assert.That(file.Path).StartsWith("Sample.Shared/");
        await Assert.That(file.Path).DoesNotContain("_work");

        // Enter on a folder toggles it; Left from a file goes to its folder, Left there closes it.
        await Assert.That(detail.Links.Fold(-1)).IsTrue();
        await Assert.That(detail.Jobs.Current!.Value is CoverageRow { IsFolder: true }).IsTrue();
        for (var i = 0; i < 10 && detail.Jobs.Current?.Value is not CoverageRow { Name: "Sample.Shared" }; i++)
        {
            await Assert.That(detail.Links.Fold(-1)).IsTrue();
        }

        await Assert.That(detail.Jobs.Current?.Value is CoverageRow { Name: "Sample.Shared" }).IsTrue();

        await Assert.That(detail.Links.Fold(-1)).IsTrue();
        await Assert.That(Walked().Select(r => r.Name)).IsEquivalentTo(["Sample.Indexer", "Sample.Search.Api", "Sample.Shared"], CollectionOrdering.Matching);
        await Assert.That(detail.Jobs.OpenCurrent()).IsTrue();
        await Assert.That(detail.Tests.CoverageTree.Rows.Single(r => r.Name == "Sample.Shared").IsExpanded).IsTrue();

        // On the other tabs the keys are left alone.
        detail.ShowTab(RunPaneTab.Stages);
        await Assert.That(detail.Links.Fold(1)).IsFalse();
    }

    [Test]
    public async Task The_coverage_actions_open_a_folder_and_filter_on_the_coverage_tab()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9111);
        var detail = page.Panel.Detail;
        var tree = detail.Tests.CoverageTree;

        await Assert.That(detail.StartAction("coverage-open:sample.shared")).IsTrue();
        await Assert.That(detail.Tab).IsEqualTo(RunPaneTab.Coverage);
        await Assert.That(tree.Rows.Single(r => r.Name == "Sample.Shared").IsExpanded).IsTrue();

        // Open already, or not shown: nothing to open.
        await Assert.That(detail.StartAction("coverage-open:Sample.Shared")).IsFalse();
        await Assert.That(detail.StartAction("coverage-open:Nowhere")).IsFalse();

        await Assert.That(detail.StartAction("coverage-filter:ranking")).IsTrue();
        await Assert.That(tree.Filter).IsEqualTo("ranking");
        await Assert.That(tree.Rows.Where(r => !r.IsFolder).All(r => r.Path.Contains("Ranking", StringComparison.OrdinalIgnoreCase))).IsTrue();
    }

    // 1. Names kept whole: long paths, runs of spaces; a name past MaxModuleName cut at its start, its file name kept.
    [Test]
    public async Task Long_paths_are_kept_whole_and_two_that_share_a_long_start_stay_two_files()
    {
        var folder = "/agent/_work/1/s/src/" + string.Join('/', Enumerable.Repeat("VeryLongFolderNameForTheTest", 8));
        var builds = new[]
        {
            new BuildCoverage(
            [
                new ModuleCoverage(folder + "/Search  Index\u0007Writer.cs", new CoverageStatistics(null, null, 1, 1, 0)),
                new ModuleCoverage(folder + "/Search  IndexReader.cs", new CoverageStatistics(null, null, 3, 1, 0)),
                new ModuleCoverage("/s/" + new string('x', 5000) + "/End.cs", new CoverageStatistics(null, null, 1, 1, 0)),
            ], null),
        };

        var modules = RunTestRules.Coverage(null, builds).Modules;
        await Assert.That(folder.Length).IsGreaterThan(200);
        await Assert.That(modules.Select(m => m.Kind).Take(2)).IsEquivalentTo([folder + "/Search  IndexWriter.cs", folder + "/Search  IndexReader.cs"], CollectionOrdering.Matching);
        await Assert.That(modules[2].Kind.Length).IsEqualTo(RunTestRules.MaxModuleName);
        await Assert.That(modules[2].Kind).StartsWith("…");
        await Assert.That(modules[2].Kind).EndsWith("/End.cs");

        var rows = new CoverageTreeViewModel();
        rows.Show(CoverageTreeRules.Build(modules), new HashSet<string>(StringComparer.Ordinal));
        var files = new List<CoverageNode>();
        void Collect(IEnumerable<CoverageNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.IsFolder)
                {
                    Collect(node.Children);
                }
                else
                {
                    files.Add(node);
                }
            }
        }

        Collect(rows.Tree.Roots);
        await Assert.That(files.Select(f => f.Name)).Contains("Search  IndexWriter.cs");
        await Assert.That(files.Select(f => f.Name)).Contains("Search  IndexReader.cs");
        await Assert.That(files.Single(f => f.Name == "Search  IndexWriter.cs").Path).EndsWith("VeryLongFolderNameForTheTest/Search  IndexWriter.cs");
        await Assert.That(rows.Tree.Entries).IsEqualTo(3);
    }

    // 2. One file listed twice (also with the other separator or a doubled one) is one row with both summed; the header
    // counts the rows; a name of separators only is a row of its own at the top.
    [Test]
    public async Task Entries_for_the_same_file_are_summed_into_one_row_and_the_header_counts_rows()
    {
        var tree = CoverageTreeRules.Build(
        [
            File("/s/A/b.cs", 1, 10), File(@"\s\A\b.cs", 2, 10), File("/s/A//b.cs", 3, 10),
            File("/s/A/c.cs", 4, 10), File("/s/D/e.cs", 1, 1), File("/", 1, 2),
        ]);

        var a = Find(tree.Roots, "A");
        await Assert.That(Find(a.Children, "b.cs").CountText).IsEqualTo("6 / 30");
        await Assert.That((a.Covered, a.Total)).IsEqualTo((10L, 40L));
        await Assert.That(tree.Roots.Sum(r => r.Total)).IsEqualTo(43L);
        await Assert.That(Find(tree.Roots, "/").IsFolder).IsFalse();
        await Assert.That(tree.Entries).IsEqualTo(4);
        await Assert.That(tree.Header).EndsWith("· 4 files");

        // Modules too: one listed twice is one row, summed.
        var modules = CoverageTreeRules.Build([File("A.dll", 1, 2), File("A.dll", 1, 2), File("B.dll", 1, 2)]);
        await Assert.That(Find(modules.Roots, "A.dll").CountText).IsEqualTo("2 / 4");
        await Assert.That(modules.Header).EndsWith("· 2 modules");
    }

    // 8. A tree when most names are source paths; a bare name sits at the top uncut; module files with a folder stay flat.
    [Test]
    public async Task Most_names_decide_tree_or_flat_and_names_that_are_no_source_paths_are_never_cut()
    {
        var mixed = CoverageTreeRules.Build([File("/s/src/A/x.cs", 1, 2), File("/s/src/A/y.cs", 1, 2), File("/s/src/B/z.cs", 1, 2), File("Generated.cs", 0, 5)]);
        await Assert.That(mixed.IsPaths).IsTrue();
        await Assert.That(mixed.Roots.Select(r => r.Name)).IsEquivalentTo(["Generated.cs", "A", "B"], CollectionOrdering.Matching);

        var modules = CoverageTreeRules.Build([File("Company/Module.dll", 1, 2), File("Company/Other.dll", 1, 4)]);
        await Assert.That(modules.IsPaths).IsFalse();
        await Assert.That(modules.Roots.Select(r => r.Name)).IsEquivalentTo(["Company/Other.dll", "Company/Module.dll"], CollectionOrdering.Matching);
        await Assert.That(CoverageTreeRules.IsSourcePath(@"lib\Native.so")).IsFalse();
        await Assert.That(CoverageTreeRules.IsSourcePath("/")).IsFalse();
    }

    // 7. Open folders are kept by their whole path: a chain that splits and a common prefix that changes keep them open;
    // keys of folders the tree no longer has are dropped.
    [Test]
    public async Task Open_folders_survive_a_chain_split_and_a_new_common_prefix_and_stale_ones_are_dropped()
    {
        var rows = new CoverageTreeViewModel();
        var open = new HashSet<string>(StringComparer.Ordinal) { "d:gone/" };
        var accent = File("/w/src/Text/Folding/Unicode/Accent.cs", 1, 10);
        var normaliser = File("/w/src/Text/Normaliser.cs", 5, 10);
        rows.Show(CoverageTreeRules.Build([accent, normaliser, File("/w/src/Other/O.cs", 1, 2)]), open);
        await Assert.That(open).IsEmpty();
        rows.Toggle(rows.Rows.Single(r => r.Name == "Text"));
        rows.Toggle(rows.Rows.Single(r => r.Name == "Folding/Unicode"));

        // A refresh in which Folding gets a second folder: the chain splits, and both its folders stay open.
        var narrow = File("/w/src/Text/Folding/Width/Narrow.cs", 1, 2);
        rows.Show(CoverageTreeRules.Build([accent, narrow, normaliser, File("/w/src/Other/O.cs", 1, 2)]), open);
        await Assert.That(rows.Rows.Select(r => (r.Name, r.IsExpanded))).IsEquivalentTo(
            [("Text", true), ("Folding", true), ("Unicode", true), ("Accent.cs", false), ("Width", false), ("Normaliser.cs", false), ("Other", false)],
            CollectionOrdering.Matching);

        // Another in which Other is gone: the common prefix is now w/src/Text, and what was open under it stays open.
        rows.Show(CoverageTreeRules.Build([accent, narrow, normaliser]), open);
        await Assert.That(rows.Rows.Select(r => (r.Name, r.IsExpanded))).IsEquivalentTo(
            [("Folding", true), ("Unicode", true), ("Accent.cs", false), ("Width", false), ("Normaliser.cs", false)],
            CollectionOrdering.Matching);

        // Keys of folders the tree no longer shows are dropped (Text is now part of the cut prefix): only Folding's remain.
        await Assert.That(open.All(k => k.StartsWith("d:w/src/Text/Folding", StringComparison.Ordinal))).IsTrue();
    }

    // 10. A flavour named like the label for none is its own row; lines and blocks are never summed; c: and C: are one.
    [Test]
    public async Task Flavours_measures_and_drive_letters_are_kept_apart_or_together_as_they_are()
    {
        var flavours = CoverageTreeRules.Build([File("A.dll", 1, 2, flavour: CoverageTreeRules.NoFlavour), File("A.dll", 1, 4, flavour: null)]);
        await Assert.That(flavours.Roots.Count).IsEqualTo(2);
        await Assert.That(flavours.Roots.Select(r => r.Key).Distinct().Count()).IsEqualTo(2);
        await Assert.That(flavours.Roots.Select(r => r.Children.Single().CountText)).IsEquivalentTo(["1 / 4", "1 / 2"], CollectionOrdering.Matching);

        var measures = CoverageTreeRules.Build([File("/s/a/x.cs", 1, 2), new CoverageNumber("/s/a/y.cs", 5, 50) { Kind = "/s/a/y.cs", Measure = "blocks" }]);
        await Assert.That(measures.Roots.Select(r => (r.Name, r.Total))).IsEquivalentTo([("Blocks", 50L), ("Lines", 2L)], CollectionOrdering.Matching);
        await Assert.That(measures.Header).StartsWith("Files by not covered");

        var drives = CoverageTreeRules.Build([File(@"c:\a\src\X\x.cs", 1, 2), File(@"C:\a\src\Y\y.cs", 1, 2)]);
        await Assert.That(drives.Roots.Select(r => r.Name)).IsEquivalentTo(["X", "Y"], CollectionOrdering.Matching);
    }

    // 5. Opening and closing a folder of 5,000 files is one change of the rows each.
    [Test]
    public async Task A_folder_of_five_thousand_files_opens_and_closes_in_one_change_each()
    {
        static CoverageTreeViewModel WithFiles(int count)
        {
            var shown = new CoverageTreeViewModel();
            shown.Show(CoverageTreeRules.Build([.. Enumerable.Range(0, count).Select(i => File($"/s/Big/F{i}.cs", i % 9, 10)), File("/s/Small/x.cs", 1, 2)]), new HashSet<string>(StringComparer.Ordinal));
            return shown;
        }

        var rows = WithFiles(5000);
        var list = rows.Rows;
        var events = 0;
        list.CollectionChanged += (_, _) => events++;
        var big = rows.Rows.Single(r => r.Name == "Big");

        rows.Toggle(big);
        await Assert.That(events).IsEqualTo(1);
        await Assert.That(rows.Rows.Count).IsEqualTo(5002);
        await Assert.That(rows.Rows[1].Parent).IsSameReferenceAs(big);

        rows.Toggle(big);
        await Assert.That(events).IsEqualTo(2);
        await Assert.That(rows.Rows.Select(r => r.Name)).IsEquivalentTo(["Big", "Small"], CollectionOrdering.Matching);

        // Opening and closing grows with the folder's files, against a quarter of them in the same run (no clock limit).
        var quarter = WithFiles(5000 / Growth.Factor);
        var (allocated, time) = Growth.Ratios(
            count =>
            {
                var tree = count == 5000 ? rows : quarter;
                var folder = tree.Rows.Single(r => r.Name == "Big");
                tree.Toggle(folder);
                tree.Toggle(folder);
            },
            5000 / Growth.Factor);
        Console.WriteLine($"{allocated:F2} times the bytes, {time:F2} times the time");
        await Assert.That(allocated).IsLessThan(Growth.AllocatedLimit);
        await Assert.That(time).IsLessThan(Growth.TimeLimit);
    }

    // 9. The open folders are kept for the runs used last, and only for a run whose coverage has entries.
    [Test]
    public async Task The_open_folders_are_kept_for_the_runs_used_last_and_only_with_coverage()
    {
        var store = new CoverageOpenStore(2);
        store.For(1).Add("d:a/");
        store.For(2);
        store.For(1);
        store.For(3);
        await Assert.That(store.Holds(1)).IsTrue();
        await Assert.That(store.Holds(2)).IsFalse();
        await Assert.That(store.For(1)).Contains("d:a/");

        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9111);
        var tests = page.Panel.Detail.Tests;
        await Assert.That(tests.CoverageOpen.Holds(9111)).IsTrue();
        var kept = tests.CoverageOpen.Count;

        // 9116 published no coverage: no entry for it.
        await Assert.That(page.StartAction("select-run:9116")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(tests.CoverageOpen.Holds(9116)).IsFalse();
        await Assert.That(tests.CoverageOpen.Count).IsEqualTo(kept);
    }

    // 5. Another run lays the rows out once for its tree (and once for the empty tree meanwhile), never again for the
    // filter it clears.
    [Test]
    public async Task Another_run_clears_the_filter_without_laying_out_the_old_tree_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await PageAsync(test, 9111);
        var tree = page.Panel.Detail.Tests.CoverageTree;
        tree.Filter = "rank";
        var before = tree.Rebuilds;

        await Assert.That(page.StartAction("select-run:9117")).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(tree.Filter).IsEqualTo(string.Empty);
        await Assert.That(tree.Tree.Entries).IsEqualTo(8);
        await Assert.That(tree.Rebuilds - before).IsEqualTo(2);
    }

    private static async Task<PipelinesViewModel> PageAsync(TestServices test, int runId)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.StartAction($"select-run:{runId}")).IsTrue();
        await page.WhenLoadedAsync();
        return page;
    }
}
