using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// The real window (headless, with the app's styles and Inter) from 1600 to 900 px wide with the default fixtures, at
/// the widths the layout rules name (<see cref="LayoutWidths.NamedOnly"/>) and 1 px either side of the three-column
/// threshold (each width lays out the whole window, so the widths between are not swept): three columns down to the
/// threshold, then the stage (the side pane's strip over the detail pane's place, the
/// selection's tab first). At every width each kind fits, as an item tab and as the list's selection: the strip sits
/// above the detail pane and covers exactly its width, and no action button or section tab leaves its pane or lies over
/// another. The focus never moves while the window is resized.
/// </summary>
public class NarrowLayoutTests
{
    // The four kinds, each an item none of my lists holds (read by id), opened beside.
    private static readonly string[] _items =
    [
        "open-beside:pullrequest:4760",
        "open-beside:workitem:4150",
        "open-beside:pipelinerun:9132",
        "open-beside:approval:5a3c1e00-0000-4000-8000-00000000a132",
    ];

    public static IEnumerable<Func<(string Page, string? Select)>> Selections() =>
    [
        () => (MainWindowViewModel.HomePage, null), // an approval is home's first row
        () => (MainWindowViewModel.HomePage, "select-work-item"),
        () => (MainWindowViewModel.HomePage, "select-failed-run"),
        () => (PullRequestsFeature.PageKey, "select-pull-request:4821"),
    ];

    [Test]
    [MethodDataSource(nameof(Selections))]
    public async Task Every_kind_fits_from_1600_to_900_as_an_item_tab_and_as_the_selection(string pageKey, string? select)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1600, avatars: true);
            window.Show();
            try
            {
                shell.Start(pageKey);
                await shell.WhenIdleAsync();
                if (select is not null && !shell.StartAction(select))
                {
                    found.Add($"{select} did not start");
                }

                await shell.WhenIdleAsync();
                foreach (var item in _items)
                {
                    if (!shell.StartAction(item))
                    {
                        found.Add($"{item} did not start");
                    }

                    await shell.WhenIdleAsync();
                }

                await Layouts.SettleAsync(window);
                foreach (var tab in shell.SidePane.Tabs.ToList())
                {
                    // The item tab shown (the side pane has the focus), then the selection's (the detail pane has it).
                    shell.SidePane.Activate(tab);
                    shell.Panes.Focus(Pane.Side);
                    await shell.WhenIdleAsync();
                    await Sweep(window, shell, Pane.Side, $"{tab.Tab.Ref}", found);
                }

                shell.Panes.Focus(Pane.Detail);
                await Sweep(window, shell, Pane.Detail, $"selection {(shell.CurrentPage as IPanePage)?.SubjectName}", found);
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task Sweep(MainWindow window, MainWindowViewModel shell, Pane focused, string what, List<string> found)
    {
        var wideFrom = LayoutWidths.WindowWideFrom();
        foreach (var width in LayoutWidths.NamedOnly(1600, 900).Union([wideFrom + 1, wideFrom - 1]).OrderDescending())
        {
            window.Width = width;
            await Layouts.SettleAsync(window);
            var at = $"{what} at {width} px";
            if (shell.Panes.Focused != focused)
            {
                found.Add($"{at}: the focus moved to {shell.Panes.Focused}");
            }

            var mode = window.SideLayout.Mode;
            var expected = width >= wideFrom ? PaneMode.Wide : PaneMode.Narrow;
            if (mode != expected)
            {
                found.Add($"{at}: {mode}, expected {expected}");
                continue;
            }

            var detail = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(PaneStage.GetIsDetail);
            var side = window.FindControl<Control>("Side");
            if (detail is null || side is null)
            {
                found.Add($"{at}: no detail pane or side pane");
                continue;
            }

            var detailBox = Boxes.OrEmpty(detail, window);
            var sideBox = Boxes.OrEmpty(side, window);
            if (mode == PaneMode.Narrow)
            {
                // The strip covers the detail pane's place exactly, and the detail pane starts under it.
                if (Math.Abs(sideBox.X - detailBox.X) > 1 || Math.Abs(sideBox.Right - detailBox.Right) > 1)
                {
                    found.Add($"{at}: the stage {sideBox} is not over the detail pane {detailBox}");
                }

                var strip = side.GetVisualDescendants().OfType<ItemTabStrip>().FirstOrDefault();
                if (strip is null || Boxes.OrEmpty(strip, window).Bottom > detailBox.Y + 1)
                {
                    found.Add($"{at}: the strip is not above the detail pane ({detailBox.Y})");
                }

                if (side.GetVisualDescendants().OfType<ItemTab>().FirstOrDefault(t => t.IsVisible) is not { } first
                    || first.IsActive != (focused != Pane.Side))
                {
                    found.Add($"{at}: the selection's tab is not first, or not shown while the detail pane has the focus");
                }
            }

            // The pane the focus is in: the item beside (or over the stage), else the page's detail pane.
            var pane = focused == Pane.Side ? side : detail;
            Fits(pane, Boxes.OrEmpty(pane, window), window, at, found);
        }
    }

    // Each action button and section tab shown lies inside the pane and over no other.
    private static void Fits(Control pane, Rect paneBox, Visual window, string at, List<string> found)
    {
        var parts = pane.GetVisualDescendants().OfType<Control>()
            .Where(c => c is ActionButton or ActionMenuButton or TabBarItem && c.IsEffectivelyVisible && c.Bounds.Width > 0)
            .Select(c => (Control: c, Box: Boxes.OrEmpty(c, window)))
            .ToList();
        if (!parts.Any(p => p.Control is ActionButton or ActionMenuButton))
        {
            found.Add($"{at}: no action button shown, so nothing was checked");
        }

        foreach (var (control, box) in parts)
        {
            if (box.X < paneBox.X - 0.5 || box.Right > paneBox.Right + 0.5)
            {
                found.Add($"{at}: {Name(control)} {box} leaves its pane {paneBox}");
            }
        }

        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                var overlap = parts[i].Box.Intersect(parts[j].Box);
                if (overlap.Width > 0.5 && overlap.Height > 0.5)
                {
                    found.Add($"{at}: {Name(parts[i].Control)} lies over {Name(parts[j].Control)}");
                }
            }
        }
    }

    private static string Name(Control control) => control switch
    {
        ActionButton button => $"button '{button.Content}'",
        TabBarItem tab => $"tab '{tab.Title}'",
        _ => control.GetType().Name,
    };
}
