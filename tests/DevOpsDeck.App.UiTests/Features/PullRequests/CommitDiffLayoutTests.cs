using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// One commit's changes in a real (headless) pull request pane (!4821's merge commit e9d71f5e), at the named widths from
/// 1440 px down to 400 (a side pane's narrowest): the commit's header and its files, then a file's diff, stay inside the
/// pane; the tree shows beside the diff exactly as it does beside a Files tab diff (only with room for both), and never
/// over it; the merge note and the comments-off line show.
/// </summary>
public class CommitDiffLayoutTests
{
    private const int Narrowest = 400;

    [Test]
    public async Task The_commit_header_files_and_diff_stay_inside_the_pane_and_the_tree_beside_follows_the_files_rule()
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
            detail.StartAction("open-commit:e9d71f5e");
            await detail.AllLoaded;
            detail.FileDiff.SetMode(DiffMode.Unified);
            var found = new List<string>();
            Sweep(window, view, detail, opened: false, found);
            detail.StartAction("open-file:/deploy/export-worker.yaml");
            await detail.AllLoaded;
            detail.CommitDiff.FileDiff.SetMode(DiffMode.Unified);
            Sweep(window, view, detail, opened: true, found);
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static void Sweep(Window window, PullRequestDetailView view, PullRequestDetailViewModel detail, bool opened, List<string> problems)
    {
        var limits = LayoutWidths.TreeLimits();
        var header = view.FindControl<StackPanel>("CommitHeader")!;
        var files = view.FindControl<FileTreeView>("CommitTree")!;
        var tree = view.FindControl<Border>("TreeColumnHost")!;
        var diff = view.FindControl<FileDiffView>("DiffPane")!;
        foreach (var width in LayoutWidths.NamedOnly(1440, Narrowest))
        {
            window.Width = width;
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            var at = $"{(opened ? "diff" : "files")} at {width}";
            var pane = view.Bounds.Width;
            if (!header.IsEffectivelyVisible || !Inside(header, view, pane))
            {
                problems.Add($"{at}: the commit's header is not shown inside the {pane:F0} px pane ({Boxes.OrEmpty(header, view)})");
            }

            if (!detail.IsCommitOpen || detail.IsTabsShown)
            {
                problems.Add($"{at}: the commit is not open, or the tabs show over it");
            }

            if (!opened)
            {
                if (!files.IsEffectivelyVisible || !Inside(files, view, pane) || diff.IsEffectivelyVisible)
                {
                    problems.Add($"{at}: the commit's files are not shown inside the pane, or a diff shows ({Boxes.OrEmpty(files, view)})");
                }

                continue;
            }

            if (files.IsEffectivelyVisible || !diff.IsEffectivelyVisible || !Inside(diff, view, pane))
            {
                problems.Add($"{at}: the diff is not shown inside the pane ({Boxes.OrEmpty(diff, view)}), or the files show beside it as a list");
            }

            if (diff.DataContext != detail.CommitDiff.FileDiff)
            {
                problems.Add($"{at}: the diff shown is not the commit's");
            }

            var expected = pane >= limits.PaneMin;
            if (detail.IsFileTreeBeside != expected || tree.IsEffectivelyVisible != expected)
            {
                problems.Add($"{at}: tree beside {detail.IsFileTreeBeside} (drawn {tree.IsEffectivelyVisible}), expected {expected} in a {pane:F0} px pane");
            }

            if (expected && Boxes.OrEmpty(tree, view).Right > Boxes.OrEmpty(diff, view).X + 0.5)
            {
                problems.Add($"{at}: the tree ({Boxes.OrEmpty(tree, view)}) lies over the diff ({Boxes.OrEmpty(diff, view)})");
            }
        }

        if (opened && detail.CommitDiff.FileDiff.CommentsOffReason is null)
        {
            problems.Add("the comments-off line is missing");
        }

        if (detail.CommitDiff.MergeText is null)
        {
            problems.Add("the merge note is missing");
        }
    }

    private static bool Inside(Visual visual, Visual pane, double width)
    {
        var box = Boxes.OrEmpty(visual, pane);
        return box.Width > 0 && box.X >= -0.5 && box.Right <= width + 0.5;
    }
}
