using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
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
/// The file tree beside a diff in a real (headless) pull request pane (!4821's RetryBudget.cs), swept from 1440 px down to
/// 400 (a side pane's narrowest) in both modes: the column shows exactly while the diff keeps its minimum beside it (and,
/// with side by side chosen, gives way before side by side falls back), never overlaps the diff, and both stay inside
/// the pane. Then the keys through a window, as a keyboard sends them: F into the tree, Left and Right on its rows,
/// Ctrl+F to its filter box, Esc back, and Left and Right still the tab bar's on the Files tab.
/// And the names in a column from its default width down to its minimum: cut at the start, the full path in the tooltip.
/// </summary>
public class FileTreeLayoutTests
{
    private const int Narrowest = 400;

    [Test]
    [Arguments(DiffMode.Unified)]
    [Arguments(DiffMode.SideBySide)]
    public async Task The_column_shows_while_the_diff_keeps_its_minimum_and_never_overlaps_it(DiffMode mode)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            detail.StartAction("open-file:/src/Export/RetryBudget.cs");
            await detail.AllLoaded;
            detail.FileDiff.SetMode(mode);
            var found = Sweep(window, view, detail, mode);
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static List<string> Sweep(Window window, PullRequestDetailView view, PullRequestDetailViewModel detail, DiffMode mode)
    {
        var problems = new List<string>();
        var limits = LayoutWidths.TreeLimits();
        // The column: the tree and the 1 px rule at its right edge.
        var tree = view.FindControl<Border>("TreeColumnHost")!;
        var diff = view.FindControl<FileDiffView>("DiffPane")!;
        foreach (var width in LayoutWidths.Sweep(1440, Narrowest))
        {
            window.Width = width;
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            var at = $"{mode} at {width}";
            var pane = view.Bounds.Width;
            var sideBySideRoom = pane >= limits.SideBySideMin + limits.Splitter + limits.Min;
            var expected = pane >= limits.PaneMin && (mode == DiffMode.Unified || sideBySideRoom || pane < limits.SideBySideMin);
            if (detail.IsFileTreeBeside != expected || tree.IsEffectivelyVisible != expected)
            {
                problems.Add($"{at}: tree beside {detail.IsFileTreeBeside} (drawn {tree.IsEffectivelyVisible}), expected {expected} in a {pane:F0} px pane");
            }

            var diffBox = Boxes.OrEmpty(diff, view);
            if (diffBox.X < -0.5 || diffBox.Right > pane + 0.5)
            {
                problems.Add($"{at}: the diff leaves the pane ({diffBox.X:F0}..{diffBox.Right:F0} of {pane:F0})");
            }

            if (expected)
            {
                var treeBox = Boxes.OrEmpty(tree, view);
                if (treeBox.X < -0.5 || treeBox.Right > diffBox.X + 0.5)
                {
                    problems.Add($"{at}: the tree ({treeBox.X:F0}..{treeBox.Right:F0}) lies over the diff (from {diffBox.X:F0})");
                }

                if (treeBox.Width < limits.Min - 0.5)
                {
                    problems.Add($"{at}: the tree is {treeBox.Width:F0} px, under its minimum {limits.Min}");
                }

                if (diffBox.Width < limits.DiffMin - 0.5)
                {
                    problems.Add($"{at}: the diff is {diffBox.Width:F0} px beside the tree, under its minimum {limits.DiffMin} ");
                }
            }

            var drawn = mode == DiffMode.SideBySide && diffBox.Width >= FileDiffViewModel.SideBySideMinWidth ? DiffMode.SideBySide : DiffMode.Unified;
            if (detail.FileDiff.Layout?.Mode != drawn)
            {
                problems.Add($"{at}: drawn {detail.FileDiff.Layout?.Mode}, expected {drawn} in a {diffBox.Width:F0} px diff");
            }
        }

        return problems;
    }

    [Test]
    public async Task A_name_too_long_for_the_column_keeps_its_end_and_the_row_tells_the_full_path()
    {
        // !4821's tree on its own, at the column's default width down to its minimum (Size.FileTree to Size.FileTree.Min,
        // the widths it has beside a diff): a name that does not fit is cut at its start, so a file keeps its extension
        // and a folder its deepest part, it stays inside the column, and the row's tooltip is its full path. Below the
        // default the browser button goes (at 180 px it left the open file's name two characters: "…cs").
        var (problems, trimmedAtMinimum) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            detail.StartAction("open-file:/src/Export/RetryBudget.cs");
            await detail.AllLoaded;

            var limits = LayoutWidths.TreeLimits();
            var tree = new FileTreeView { DataContext = detail.FileTree };
            var column = new Border { Child = tree, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Width = 1440, Height = 900, Content = column };
            window.Show();
            var found = new List<string>();
            var trimmed = new List<string>();
            foreach (var width in LayoutWidths.Sweep((int)limits.Width, (int)limits.Min))
            {
                column.Width = width;
                Layouts.Settle(window);
                var rows = tree.GetVisualDescendants().OfType<ContentPresenter>()
                    .Where(p => p.DataContext is FileRow or FileFolderRow && p.GetVisualParent() is VirtualizingStackPanel)
                    .ToList();
                if (rows.Count != detail.FileTree.Rows.Count)
                {
                    found.Add($"at {width}: {rows.Count} rows drawn of {detail.FileTree.Rows.Count}");
                }

                foreach (var row in rows)
                {
                    var (name, path, tip) = row.DataContext switch
                    {
                        FileRow file => (file.Name, file.File.Path.TrimStart('/'), file.ToolTip),
                        FileFolderRow folder => (folder.Name, folder.Folder.Path, folder.ToolTip),
                        _ => throw new InvalidOperationException(),
                    };
                    var at = $"at {width}, {path}";
                    var text = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == name);
                    var shown = Shown(text);
                    if (shown != name)
                    {
                        if (width == (int)limits.Min)
                        {
                            trimmed.Add(name);
                        }

                        var kept = shown.TrimStart(Ellipsis);
                        if (!shown.StartsWith(Ellipsis) || kept.Length == 0 || !name.EndsWith(kept, StringComparison.Ordinal))
                        {
                            found.Add($"{at}: shows \"{shown}\", not the end of \"{name}\" after an ellipsis");
                        }

                        if (row.DataContext is FileRow && Path.GetExtension(name) is { Length: > 0 } extension && !kept.EndsWith(extension, StringComparison.Ordinal))
                        {
                            found.Add($"{at}: \"{shown}\" lost the extension {extension}");
                        }
                    }

                    // Narrower than its default, the browser button goes so the name keeps room for its end.
                    if (row.DataContext is FileRow
                        && row.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("browser")).IsEffectivelyVisible != width >= (int)limits.Width)
                    {
                        found.Add($"{at}: the browser button is {(width >= (int)limits.Width ? "gone" : "shown")} in a {width} px column");
                    }

                    var box = Boxes.OrEmpty(text, column);
                    if (box.X < -0.5 || box.Right > column.Bounds.Width + 0.5)
                    {
                        found.Add($"{at}: the name ({box.X:F0}..{box.Right:F0}) leaves the {column.Bounds.Width:F0} px column");
                    }

                    // The tooltip a pointer on the name finds: the nearest one up from it.
                    var host = text.GetSelfAndVisualAncestors().FirstOrDefault(v => v is Control c && ToolTip.GetTip(c) is not null) as Control;
                    if (host is null || ToolTip.GetTip(host) as string != tip || !tip.Contains(path, StringComparison.Ordinal))
                    {
                        found.Add($"{at}: the name's tooltip is \"{(host is null ? null : ToolTip.GetTip(host))}\", not the full path");
                    }
                }
            }

            window.Close();
            return (found, trimmed);
        });

        await Assert.That(problems).IsEmpty();
        // The case this guards: at the column's minimum some of !4821's names do not fit (RetryBudget.cs among them).
        await Assert.That(trimmedAtMinimum).Contains("RetryBudget.cs");
    }

    private const char Ellipsis = '\u2026';

    // What a text block draws: its laid out line's runs, an ellipsis run included once it is cut.
    private static string Shown(TextBlock text) =>
        string.Concat(text.TextLayout.TextLines.SelectMany(l => l.TextRuns).Select(r => r.Text.ToString()));

    [Test]
    public async Task F_Left_Right_Ctrl_F_and_Esc_reach_the_tree_through_a_window()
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

            // On the Files tab, Left and Right on the tab bar still move the focus between the tabs.
            detail.ShowTab(PullRequestTab.Files);
            await detail.AllLoaded;
            Layouts.Settle(window);
            var tabs = view.GetVisualDescendants().OfType<TabBarItem>().First(t => t.IsSelected);
            tabs.Focus();
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            var tabAfterRight = (window.FocusManager?.GetFocusedElement() as TabBarItem)?.Title;

            detail.StartAction("open-file:/src/Export/RetryBudget.cs");
            await detail.AllLoaded;
            Layouts.Settle(window);
            view.GetVisualDescendants().OfType<DiffView>().Single().Focus();
            var current = detail.FileTree.Current;

            // Right in the diff stays the diff's (it scrolls sideways); F moves the keys into the tree.
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            var unchangedByRight = ReferenceEquals(detail.FileTree.Current, current);
            window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
            Layouts.Settle(window);
            var tree = view.FindControl<FileTreeView>("BesideTree")!;
            var focusInTree = IsIn(window, tree);
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            var folder = (detail.FileTree.Current as FileFolderRow)?.Folder.Path;

            // Ctrl+F in the tree goes to its filter box; typing filters; Esc clears, then gives the keys back to the rows.
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            var inBox = window.FocusManager?.GetFocusedElement() is TextBox { Name: "FilterBox" };
            window.KeyTextInput("policy");
            Layouts.Settle(window);
            var match = detail.FileTree.MatchText;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            var cleared = detail.FileTree.FilterText is null;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var backInRows = IsIn(window, tree) && window.FocusManager?.GetFocusedElement() is not TextBox;

            // Esc in the rows gives the keys back to the diff; the diff stays open.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var result = (tabAfterRight, unchangedByRight, focusInTree, folder, inBox, match, cleared, backInRows, detail.IsFileTreeFocused, detail.IsDiffOpen);
            window.Close();
            return result;
        });

        await Assert.That(seen.tabAfterRight).IsEqualTo("Commits");
        await Assert.That(seen.unchangedByRight).IsTrue();
        await Assert.That(seen.focusInTree).IsTrue();
        await Assert.That(seen.folder).IsEqualTo("src/Export");
        await Assert.That(seen.inBox).IsTrue();
        await Assert.That(seen.match).IsEqualTo("1 of 9 files");
        await Assert.That(seen.cleared).IsTrue();
        await Assert.That(seen.backInRows).IsTrue();
        await Assert.That(seen.IsFileTreeFocused).IsFalse();
        await Assert.That(seen.IsDiffOpen).IsTrue();
    }

    private static bool IsIn(Window window, Visual container) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, container) || focused.GetVisualAncestors().Contains(container));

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
