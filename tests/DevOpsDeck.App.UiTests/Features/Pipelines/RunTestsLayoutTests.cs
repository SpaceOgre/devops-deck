using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The run pane's tabs in a real (headless) <see cref="PipelineRunDetailView"/>: fixture run 9117 read as a side pane tab
/// (its stages, four test runs, six failed tests, line and block coverage, eight modules), one failed test's stack open,
/// from 1600 px down to the side pane's minimum, each tab shown in turn. The tab row stays inside the pane with no tab's
/// title or count cut; each tab's section (Stages, Tests, Coverage) is the one shown, stays inside the pane and within
/// the readable width, every text in it stays inside it, and the failed tests' texts can be selected. Each test run's name
/// is shown whole (the room goes to it first) and its numbers are never cut: on one line beside the name when both fit,
/// else on their own line under it, wrapping, so the earlier attempt's "not counted" can always be read.
/// </summary>
public class RunTestsLayoutTests
{
    [Test]
    public async Task Each_tab_stays_inside_the_pane_and_the_readable_width_at_every_width()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9117, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            tab.Detail.Tests.FailedTests[1].IsStackOpen = true;
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1600, Height = 900, Content = view };
            window.Show();
            Layouts.Settle(window);
            var found = new List<string>();
            var readable = LayoutWidths.Token("Size.PaneContent.Max");
            foreach (var width in LayoutWidths.Sweep(1600, (int)LayoutWidths.Token("Size.SidePane.Min"), LayoutWidths.PaneContentFull()))
            {
                window.Width = width;
                foreach (var (shown, section) in _sections)
                {
                    tab.Detail.ShowTab(shown);
                    Layouts.Settle(window);
                    found.AddRange(CheckTabs(view, width));
                    found.AddRange(Check(view, section, width, readable));
                    // A tab not shown yet has not laid out its scroll viewer, so its section is not in the tree at all.
                    found.AddRange(_sections.Where(s => s.Section != section && view.FindControl<Control>(s.Section) is { } other
                            && other.IsAttachedToVisualTree() && other.IsEffectivelyVisible)
                        .Select(s => $"{width}: {s.Section} shows on the {shown} tab"));
                    if (shown == RunPaneTab.Tests)
                    {
                        found.AddRange(CheckTestRuns(view, width, tab.Detail.Tests.TestRuns));
                        if (!tab.Detail.Tests.TestRuns.Any(r => r.IsEarlierAttempt))
                        {
                            found.Add($"{width}: 9117's earlier attempt is missing");
                        }
                        found.AddRange(CheckOrder(view, width));
                    }
                }
            }

            tab.Detail.ShowTab(RunPaneTab.Tests);
            Layouts.Settle(window);
            var selectable = view.FindControl<Control>("TestsSection")!.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Count(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 });
            if (selectable < 6 * 2)
            {
                found.Add($"only {selectable} selectable texts in the failed tests");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Named_test_runs_and_the_coverage_tree_stay_inside_the_pane_with_their_numbers_whole_at_every_width()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9111, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            var tree = tab.Detail.Tests.CoverageTree;

            // Two levels open: a top folder and the folder inside it with a chain (Text, then Folding/Unicode).
            tree.Toggle(tree.Rows.Single(r => r.Name == "Sample.Shared"));
            tree.Toggle(tree.Rows.Single(r => r.Name == "Text"));
            tree.Toggle(tree.Rows.Single(r => r.Name == "Folding/Unicode"));
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1600, Height = 900, Content = view };
            window.Show();
            Layouts.Settle(window);
            var found = new List<string>();
            var readable = LayoutWidths.Token("Size.PaneContent.Max");
            foreach (var width in LayoutWidths.Sweep(1600, (int)LayoutWidths.Token("Size.SidePane.Min"), LayoutWidths.PaneContentFull()))
            {
                window.Width = width;
                tab.Detail.ShowTab(RunPaneTab.Tests);
                Layouts.Settle(window);
                found.AddRange(Check(view, "TestsSection", width, readable));
                found.AddRange(CheckTestRuns(view, width, tab.Detail.Tests.TestRuns, expected: 3));
                tab.Detail.ShowTab(RunPaneTab.Coverage);
                Layouts.Settle(window);
                found.AddRange(Check(view, "CoverageSection", width, readable));
                found.AddRange(CheckCoverageRows(view, width, tree.Rows.Count));
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Two_thousand_files_all_open_lay_out_in_the_coverage_tab()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9111, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            tab.Detail.ShowTab(RunPaneTab.Coverage);
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            Layouts.Settle(window);

            // 2,000 files in 5 × 40 × 3 folders, every folder open: 2,000 file rows and 805 folder rows at once.
            var entries = Enumerable.Range(0, 2000)
                .Select(i => new CoverageNumber($"/agent/_work/1/s/src/P{i % 5}/F{i % 40}/G{i % 3}/File{i}.cs", i % 50, 60) { Kind = $"/agent/_work/1/s/src/P{i % 5}/F{i % 40}/G{i % 3}/File{i}.cs" })
                .ToList();
            var built = CoverageTreeRules.Build(entries);
            var open = new HashSet<string>(StringComparer.Ordinal);
            void Collect(IEnumerable<CoverageNode> nodes)
            {
                foreach (var node in nodes.Where(n => n.IsFolder))
                {
                    open.UnionWith(node.FolderKeys);
                    Collect(node.Children);
                }
            }

            Collect(built.Roots);
            tab.Detail.Tests.CoverageTree.Show(built, open);
            Layouts.Settle(window);
            var found = new List<string>();
            var list = view.FindControl<ItemsControl>("CoverageList")!;
            var all = tab.Detail.Tests.CoverageTree.Rows;
            int Drawn() => list.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is CoverageRow && b.IsEffectivelyVisible);

            // Virtualised inside the tab's scroll viewer: only the rows in view (and a few beside) are made, as containers too.
            var made = list.GetRealizedContainers().Count();
            Console.WriteLine($"{made} row containers made of {all.Count}");
            if (all.Count != 2165 || Drawn() == 0 || Drawn() > 100 || made > 100)
            {
                found.Add($"{Drawn()} rows drawn and {made} made of {all.Count}");
            }

            // The cursor on the last row (as j/k would put it) makes it and scrolls it into view.
            tab.Detail.Jobs.MoveTo(all[^1]);
            Layouts.Settle(window);
            if (list.ContainerFromItem(all[^1]) is not Control last || !last.IsEffectivelyVisible)
            {
                found.Add("the last row is not made when the cursor is on it");
            }
            else if (Boxes.Of(last, view).Bottom > Boxes.Of(view.FindControl<ScrollViewer>("CoverageScroll")!, view).Bottom + 0.5)
            {
                found.Add($"the last row ({Boxes.Of(last, view).Bottom:0}) is below the view");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_folder_of_five_thousand_files_opens_and_closes_in_the_coverage_tab_in_one_change()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var tab = new PipelineRunItemTab(9111, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await tab.Detail.Tests.Loaded;
            tab.Detail.ShowTab(RunPaneTab.Coverage);
            var view = new PipelineRunDetailView { DataContext = tab.Detail };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            var tree = tab.Detail.Tests.CoverageTree;
            tree.Show(CoverageTreeRules.Build(
                [.. Enumerable.Range(0, 5000).Select(i => new CoverageNumber($"/s/Big/File{i}.cs", i % 9, 10) { Kind = $"/s/Big/File{i}.cs" }),
                 new CoverageNumber("/s/Small/x.cs", 1, 2) { Kind = "/s/Small/x.cs" }]),
                new HashSet<string>(StringComparer.Ordinal));
            Layouts.Settle(window);
            var found = new List<string>();
            var changes = 0;
            tree.Rows.CollectionChanged += (_, _) => changes++;
            var big = tree.Rows.Single(r => r.Name == "Big");

            tree.Toggle(big);
            Layouts.Settle(window);
            var list = view.FindControl<ItemsControl>("CoverageList")!;
            if (tree.Rows.Count != 5002 || changes != 1 || list.GetRealizedContainers().Count() > 100)
            {
                found.Add($"opened: {tree.Rows.Count} rows, {changes} changes, {list.GetRealizedContainers().Count()} made");
            }

            tree.Toggle(big);
            Layouts.Settle(window);
            if (tree.Rows.Count != 2 || changes != 2)
            {
                found.Add($"closed: {tree.Rows.Count} rows, {changes} changes");
            }

            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // Each coverage row: inside the list; its three numbers whole (never trimmed, never clipped), each column's right edge
    // where the column header's is (the columns line up); a name may trim from the left, never past the row's start.
    private static IEnumerable<string> CheckCoverageRows(PipelineRunDetailView view, int width, int expected)
    {
        var list = view.FindControl<ItemsControl>("CoverageList")!;
        var box = Boxes.Of(list, view);
        var rows = list.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is CoverageRow && b.IsEffectivelyVisible).ToList();
        if (rows.Count != expected)
        {
            yield return $"{width}: {rows.Count} coverage rows drawn, {expected} expected";
        }

        var header = view.FindControl<Grid>("CoverageColumns")!.Children.OfType<TextBlock>().ToList();
        var headerRights = header.Skip(1).Select(t => Boxes.Of(t, view).Right).ToList();
        foreach (var row in rows)
        {
            var r = Boxes.Of(row, view);
            if (r.Left < box.Left - 0.5 || r.Right > box.Right + 0.5)
            {
                yield return $"{width}: the row {((CoverageRow)row.DataContext!).Name} ({r.Left:0}-{r.Right:0}) leaves the list ({box.Left:0}-{box.Right:0})";
            }

            var texts = row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
            var numbers = texts.Skip(1).ToList();
            foreach (var text in numbers)
            {
                if (text.TextLayout.TextLines.Any(l => l.HasCollapsed) || text.Bounds.Width + text.Margin.Left + text.Margin.Right + 0.5 < text.DesiredSize.Width)
                {
                    yield return $"{width}: \"{text.Text}\" in the row {((CoverageRow)row.DataContext!).Name} is cut";
                }
            }

            var rights = numbers.Select(t => Boxes.Of(t, view).Right).ToList();
            if (rights.Count != headerRights.Count || rights.Zip(headerRights).Any(p => Math.Abs(p.First - p.Second) > 2.5))
            {
                yield return $"{width}: the row {((CoverageRow)row.DataContext!).Name}'s columns ({string.Join(", ", rights.Select(x => x.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))}) are not under the header's ({string.Join(", ", headerRights.Select(x => x.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))})";
            }

            var name = Boxes.Of(texts[0], view);
            if (name.Left < r.Left - 0.5 || name.Right > Boxes.Of(numbers[0], view).Left + 0.5)
            {
                yield return $"{width}: the name {texts[0].Text} ({name.Left:0}-{name.Right:0}) overlaps";
            }
        }
    }

    private static readonly (RunPaneTab Tab, string Section)[] _sections =
        [(RunPaneTab.Stages, "StagesSection"), (RunPaneTab.Tests, "TestsSection"), (RunPaneTab.Coverage, "CoverageSection")];

    // The tab row: inside the pane, each tab whole (its title and count never trimmed or clipped by the pane's edge).
    private static IEnumerable<string> CheckTabs(PipelineRunDetailView view, int width)
    {
        var pane = Boxes.Of(view, view);
        var tabs = view.FindControl<TabBar>("Tabs")!.GetVisualDescendants().OfType<TabBarItem>().ToList();
        if (tabs.Count != 3)
        {
            yield return $"{width}: {tabs.Count} tabs";
        }

        foreach (var item in tabs)
        {
            var box = Boxes.Of(item, view);
            if (box.Left < pane.Left - 0.5 || box.Right > pane.Right + 0.5)
            {
                yield return $"{width}: the {item.Title} tab ({box.Left:0}-{box.Right:0}) leaves the pane ({pane.Width:0})";
            }

            foreach (var text in item.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 }))
            {
                if (text.TextLayout.TextLines.Any(l => l.HasCollapsed) || text.Bounds.Width + 0.5 < text.DesiredSize.Width)
                {
                    yield return $"{width}: \"{text.Text}\" in the {item.Title} tab is cut";
                }
            }
        }
    }

    private static IEnumerable<string> Check(PipelineRunDetailView view, string name, int width, double readable)
    {
        var pane = Boxes.Of(view, view);
        var section = view.FindControl<Control>(name)!;
        if (!section.IsEffectivelyVisible)
        {
            yield return $"{width}: {name} is not shown";
            yield break;
        }

        var box = Boxes.Of(section, view);
        if (box.Left < pane.Left - 0.5 || box.Right > pane.Right + 0.5)
        {
            yield return $"{width}: {name} ({box.Left:0}-{box.Right:0}) leaves the pane ({pane.Width:0})";
        }

        if (box.Width > readable + 0.5)
        {
            yield return $"{width}: {name} is {box.Width:0} px wide, over the readable width {readable:0}";
        }

        foreach (var text in section.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
        {
            var inner = Boxes.Of(text, view);
            if (inner.Left < box.Left - 0.5 || inner.Right > box.Right + 0.5)
            {
                yield return $"{width}: \"{text.Text}\" in {name} ({inner.Left:0}-{inner.Right:0}) leaves it ({box.Left:0}-{box.Right:0})";
            }
        }
    }

    // The Tests tab reads totals, then the failed tests, then the test runs: the last failed test ends
    // above the "Test runs" title, which is above the first test run.
    private static IEnumerable<string> CheckOrder(PipelineRunDetailView view, int width)
    {
        var section = view.FindControl<Control>("TestsSection")!;
        double TopOf(Visual v) => v.TranslatePoint(default, section)!.Value.Y;
        var texts = section.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Height > 0).ToList();
        var totals = texts.First(t => t.Text is { } s && s.Contains("1,102 tests", StringComparison.Ordinal));
        var failedTitle = texts.First(t => t.Text == "Failed tests");
        var runsTitle = texts.FirstOrDefault(t => t.Text == "Test runs");
        var lastFailed = texts.Last(t => t.DataContext is FailedTestRow);
        var firstRun = texts.First(t => t.DataContext is TestRunNumbers);
        if (runsTitle is null)
        {
            yield return $"{width}: no \"Test runs\" title after the failed tests";
            yield break;
        }

        if (!(TopOf(totals) < TopOf(failedTitle) && TopOf(lastFailed) < TopOf(runsTitle) && TopOf(runsTitle) < TopOf(firstRun)))
        {
            yield return $"{width}: the Tests tab is not totals, failed tests, test runs ({TopOf(totals):0}, {TopOf(failedTitle):0}, {TopOf(lastFailed):0}, {TopOf(runsTitle):0}, {TopOf(firstRun):0})";
        }
    }

    // Each test run's title (its assembly, else its name), its name after an assembly, and its numbers line, in the form
    // shown: present, not cut short by an ellipsis.
    private static IEnumerable<string> CheckTestRuns(PipelineRunDetailView view, int width, IReadOnlyList<TestRunNumbers> runs, int expected = 5)
    {
        var shown = view.FindControl<Control>("TestsSection")!.GetVisualDescendants().OfType<SelectableTextBlock>()
            .Where(t => t.DataContext is TestRunNumbers && t.IsEffectivelyVisible && t.Bounds.Width > 0 && t.Bounds.Height > 0)
            .ToList();
        if (runs.Count != expected)
        {
            yield return $"{width}: expected {expected} test runs, found {runs.Count}";
            yield break;
        }

        foreach (var run in runs)
        {
            var parts = new List<(string Text, string What)> { (run.Title, "title"), (run.Line, "numbers") };
            if (run.Subtitle is { } name)
            {
                parts.Add((name, "name"));
            }

            foreach (var (text, what) in parts)
            {
                var block = shown.FirstOrDefault(t => ReferenceEquals(t.DataContext, run) && t.Text == text);
                if (block is null)
                {
                    yield return $"{width}: test run {run.Id}'s {what} is not shown";
                }
                else if (block.TextLayout.TextLines.Any(l => l.HasCollapsed))
                {
                    yield return $"{width}: test run {run.Id}'s {what} \"{text}\" is cut short ({block.Bounds.Width:0} px)";
                }
            }
        }
    }
}
