using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// The real window (headless, with the app's styles) on the Pull requests page with !4821 selected and Task 4150 beside,
/// at 1440 and 900 px: hiding the list, the side pane or both gives their width to the panes left, nothing lies over
/// anything (the footer included), and showing them again gives back the same controls and view models, with nothing read.
/// </summary>
public class HidePanesWindowTests
{
    private static readonly string[] _setup = ["select-pull-request:4821", "open-beside:workitem:4150"];
    private static readonly string[] _pages = [MainWindowViewModel.HomePage, PullRequestsFeature.PageKey, MergeQueueFeature.PageKey, "sprints", "releases", "pipelines", "deployments", "wiki"];
    private static readonly int[] _widths = [900, 1440];

    [Test]
    [Arguments(1440)]
    [Arguments(900)]
    public async Task Hiding_and_showing_the_list_and_the_side_pane_moves_nothing_over_anything_and_keeps_every_object(int width)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, width, avatars: true);
            window.Show();
            try
            {
                shell.Start(PullRequestsFeature.PageKey);
                await shell.WhenIdleAsync();
                foreach (var action in _setup)
                {
                    if (!shell.StartAction(action))
                    {
                        found.Add($"{action} did not start");
                    }

                    await shell.WhenIdleAsync();
                }

                shell.Panes.Focus(Pane.Detail);
                await Layouts.SettleAsync(window);

                // The pictures of the people shown load in the background; under a loaded test run one could still be
                // in flight here and be counted below as read while hiding.
                if (test.Services.Avatars is AvatarSource pictures)
                {
                    await pictures.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                }

                var before = Snapshot(window, shell);
                var requests = fixtures.Requests.Count;

                foreach (var (list, side) in new[] { (true, false), (false, true), (true, true), (false, false) })
                {
                    shell.SetListHidden(list);
                    shell.SetSideHidden(side);
                    await Layouts.SettleAsync(window);
                    Check(window, shell, list, side, $"{width} px, list {(list ? "hidden" : "shown")}, side {(side ? "hidden" : "shown")}", found);
                }

                var after = Snapshot(window, shell);
                for (var i = 0; i < before.Length; i++)
                {
                    if (!ReferenceEquals(before[i], after[i]))
                    {
                        found.Add($"{width} px: object {i} ({before[i]?.GetType().Name}) is not the same after hiding and showing");
                    }
                }

                if (fixtures.Requests.Count != requests)
                {
                    found.Add($"{width} px: {fixtures.Requests.Count - requests} requests while hiding and showing: {string.Join(", ", fixtures.Requests.Skip(requests))}");
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    public static IEnumerable<string> FooterPages() => _pages;

    // Both widths in one window, the narrow one first (a window opened at each is the test above's).
    [Test]
    [MethodDataSource(nameof(FooterPages))]
    public async Task Every_pane_page_has_the_one_footer_and_its_hints_never_overlap(string pageKey)
    {
        var tried = 0;
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, _widths[0], avatars: true);
            window.Show();
            try
            {
                shell.Start(pageKey);
                await shell.WhenIdleAsync();
                shell.StartAction("open-beside:workitem:4150");
                await shell.WhenIdleAsync();
                foreach (var (width, pane, listHidden) in _widths.SelectMany(width => new[] { (width, Pane.List, false), (width, Pane.Detail, false), (width, Pane.Side, false), (width, Pane.Detail, true) }))
                {
                    tried++;
                    window.Width = width;
                    shell.SetListHidden(listHidden);
                    shell.Panes.Focus(pane);
                    await Layouts.SettleAsync(window);
                    var at = $"{pageKey} at {width} px, {pane}{(listHidden ? ", list hidden" : string.Empty)}";
                    var footers = window.GetVisualDescendants().OfType<PaneFooter>().Where(f => f.IsEffectivelyVisible).ToList();
                    if (footers.Count != 1)
                    {
                        found.Add($"{at}: {footers.Count} footers");
                        continue;
                    }

                    var footerBox = Boxes.OrEmpty(footers[0], window);
                    var hints = footers[0].GetVisualDescendants().OfType<PriorityRowPanel>().First(p => p.Name == "PART_Hints");
                    var parts = hints.Children.Where(c => c.IsVisible && c.Bounds.Width > 0.5).Select(c => (Control: c, Box: Boxes.OrEmpty(c, window))).ToList();
                    if (!parts.Any(p => p.Control is PaneChip))
                    {
                        found.Add($"{at}: no pane chip");
                    }

                    foreach (var (control, box) in parts)
                    {
                        if (box.X < footerBox.X - 0.5 || box.Right > footerBox.Right + 0.5)
                        {
                            found.Add($"{at}: {control.GetType().Name} {box} leaves the footer {footerBox}");
                        }
                    }

                    for (var i = 0; i < parts.Count; i++)
                    {
                        for (var j = i + 1; j < parts.Count; j++)
                        {
                            if (Overlaps(parts[i].Box, parts[j].Box))
                            {
                                found.Add($"{at}: footer part {i} lies over part {j}");
                            }
                        }
                    }

                    var side = window.FindControl<Control>("Side");
                    if (side is { IsVisible: true } && Overlaps(Boxes.OrEmpty(side, window), footerBox))
                    {
                        found.Add($"{at}: the side pane lies over the footer");
                    }
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(tried).IsEqualTo(8); // 2 widths, each with 4 pane states
    }

    // The page, its list box and selection, the detail pane's view model, the side pane's tab and its content.
    private static object?[] Snapshot(Window window, MainWindowViewModel shell)
    {
        var listBox = window.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.ItemCount > 0);
        var detail = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(PaneStage.GetIsDetail);
        return [shell.CurrentPage, listBox, listBox?.SelectedItem, detail?.DataContext, shell.SidePane.ActiveTab, shell.SidePane.Content];
    }

    private static void Check(MainWindow window, MainWindowViewModel shell, bool listHidden, bool sideHidden, string at, List<string> found)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().ToList();
        var listFrame = controls.OfType<PaneFrame>().FirstOrDefault(f => f.Name == "ListFrame");
        var detail = controls.FirstOrDefault(PaneStage.GetIsDetail);
        var footer = controls.OfType<PaneFooter>().FirstOrDefault();
        var side = window.FindControl<Control>("Side");
        var host = window.FindControl<Control>("PageHost");
        if (listFrame is null || detail is null || footer is null || side is null || host is null)
        {
            found.Add($"{at}: a pane, the footer or the page host is missing");
            return;
        }

        var listShown = listFrame.IsEffectivelyVisible && listFrame.Bounds.Width > 0;
        if (listShown == listHidden)
        {
            found.Add($"{at}: the list is {(listShown ? "shown" : "hidden")}");
        }

        if (side.IsVisible == sideHidden)
        {
            found.Add($"{at}: the side pane is {(side.IsVisible ? "shown" : "hidden")}");
        }

        if ((shell.Panes.Focused == Pane.List && listHidden) || (shell.Panes.Focused == Pane.Side && sideHidden))
        {
            found.Add($"{at}: the focus is on the hidden {shell.Panes.Focused}");
        }

        var hostBox = Boxes.OrEmpty(host, window);
        var detailBox = Boxes.OrEmpty(detail, window);
        var footerBox = Boxes.OrEmpty(footer, window);
        if (listHidden && Math.Abs(detailBox.X - hostBox.X) > 1)
        {
            found.Add($"{at}: the detail pane {detailBox} does not start at the page's left {hostBox.X}");
        }

        // The frame is 2 px narrower than its column (as before this change), so the minimum is checked within that.
        if (detailBox.Width < PaneLimits.Default.DetailMin - 2.5)
        {
            found.Add($"{at}: the detail pane is {detailBox.Width} px wide (page {hostBox.Width}, list {listFrame.Bounds.Width}, layout {window.SideLayout})");
        }

        if (Overlaps(detailBox, footerBox))
        {
            found.Add($"{at}: the detail pane {detailBox} lies over the footer {footerBox}");
        }

        if (listShown && Overlaps(Boxes.OrEmpty(listFrame, window), detailBox))
        {
            found.Add($"{at}: the list lies over the detail pane");
        }

        if (side.IsVisible)
        {
            var sideBox = Boxes.OrEmpty(side, window);
            if (Overlaps(sideBox, footerBox))
            {
                found.Add($"{at}: the side pane {sideBox} lies over the footer {footerBox}");
            }

            if (window.SideLayout.Mode == PaneMode.Wide && Overlaps(sideBox, detailBox))
            {
                found.Add($"{at}: the side pane {sideBox} lies over the detail pane {detailBox}");
            }

            if (listShown && Overlaps(sideBox, Boxes.OrEmpty(listFrame, window)))
            {
                found.Add($"{at}: the side pane lies over the list");
            }
        }
    }

    private static bool Overlaps(Rect a, Rect b)
    {
        var overlap = a.Intersect(b);
        return overlap.Width > 0.5 && overlap.Height > 0.5;
    }
}
