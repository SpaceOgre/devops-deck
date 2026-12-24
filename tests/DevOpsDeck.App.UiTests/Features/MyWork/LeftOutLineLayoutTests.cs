using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.MyWork;

/// <summary>Home for a person who may not see everything, in the real window: the line on it, and what is left out going and coming back.</summary>
public class LeftOutLineLayoutTests
{
    [Test]
    public async Task The_line_fits_and_wraps_and_the_blocks_go_and_come_back_in_place()
    {
        var found = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            var view = window.GetVisualDescendants().OfType<MyWorkView>().Single();
            var line = view.FindControl<Grid>("LeftOutRow")!;
            if (line.IsEffectivelyVisible)
            {
                found.Add("the line shows with full access");
            }

            test.Services.Settings.Update(s => s with
            {
                Access = AccessSettings.Of(s).WithRefused([AccessArea.PullRequests, AccessArea.Runs, AccessArea.Approvals], test.Time.GetUtcNow()),
            });
            foreach (var width in LayoutWidths.NamedOnly(MainWindowMinWidth, 1440))
            {
                window.Width = width;
                await Layouts.SettleAsync(window);
                if (!line.IsEffectivelyVisible)
                {
                    found.Add($"{width}: no line");
                    continue;
                }

                var right = line.GetVisualChildren().OfType<Control>().Max(c => c.Bounds.Right);
                if (right > line.Bounds.Width + 0.5)
                {
                    found.Add($"{width}: the line is cut at {right:0} of {line.Bounds.Width:0}");
                }
            }

            if (Shown(view) is not ["WorkItemsBlock"])
            {
                found.Add($"left out: {string.Join(", ", Shown(view))}");
            }

            if (view.GetVisualDescendants().OfType<ErrorBanner>().Any(b => b.IsEffectivelyVisible))
            {
                found.Add("an error shows for something left out");
            }

            // Everything refused and the line closed: one text, whole, in place of the blocks.
            var empty = view.FindControl<TextBlock>("AllLeftOutText")!;
            if (empty.IsEffectivelyVisible)
            {
                found.Add("the text shows beside a block");
            }

            test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused(AccessArea.All, test.Time.GetUtcNow()) });
            ((MyWorkViewModel)view.DataContext!).LeftOut!.Close();
            window.Width = MainWindowMinWidth;
            await Layouts.SettleAsync(window);
            if (line.IsEffectivelyVisible || !empty.IsEffectivelyVisible || empty.Bounds.Height <= 0 || Shown(view).Count > 0)
            {
                found.Add($"all refused: line {line.IsEffectivelyVisible}, text {empty.IsEffectivelyVisible}, {string.Join(", ", Shown(view))}");
            }

            await test.Services.Access.CheckAsync();
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (line.IsEffectivelyVisible || Shown(view).Count != 4)
            {
                found.Add($"back: {string.Join(", ", Shown(view))}");
            }
        });

        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task The_line_under_the_name_stays_inside_and_its_tooltip_says_it_whole()
    {
        var found = await ShellWindow.RunAsync(async (window, _, _, found) =>
        {
            var row = window.GetVisualDescendants().OfType<MyWorkView>().Single().FindControl<PriorityRowPanel>("ConnectionRow")!;
            var parts = row.Children.OfType<TextBlock>().ToList();
            foreach (var width in new[] { MainWindowMinWidth, 1440 })
            {
                window.Width = width;
                await Layouts.SettleAsync(window);
                if (parts.Max(p => p.Bounds.Right) > row.Bounds.Width + 0.5 || Boxes.Of(row, window).Right > width)
                {
                    found.Add($"{width}: the line ends at {parts.Max(p => p.Bounds.Right):0} of {row.Bounds.Width:0}");
                }
            }

            // Far too narrow for the three: the team ends in an ellipsis first.
            row.Width = 200;
            await Layouts.SettleAsync(window);
            if (parts.Max(p => p.Bounds.Right) > 200.5 || !parts[^1].TextLayout.TextLines[0].HasCollapsed || parts[0].TextLayout.TextLines[0].HasCollapsed)
            {
                found.Add($"at 200 the line ends at {parts.Max(p => p.Bounds.Right):0}, or not in the team's ellipsis");
            }

            if (ToolTip.GetTip(row) as string != "fabrikam-sample / Sample Project · Sample Project Team")
            {
                found.Add($"tooltip: {ToolTip.GetTip(row)}");
            }
        });

        await Assert.That(found).IsEmpty();
    }

    private const int MainWindowMinWidth = 900;

    private static List<string> Shown(MyWorkView view) =>
        [.. view.FindControl<StackPanel>("Blocks")!.Children.Where(c => c.Name?.EndsWith("Block", StringComparison.Ordinal) == true && c.IsEffectivelyVisible).Select(c => c.Name!)];
}
