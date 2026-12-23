using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The threads of !4821's RetryBudget.cs drawn in a real (headless) pull request pane at a side pane's width (440), a
/// narrow window's stage (900, side by side falls back to unified there) and a wide one (1440), in both modes: each
/// thread lies in the band under its own row (the file's and earlier ones above the first row), inside the diff's width,
/// over no other thread and no row.
/// </summary>
public class DiffThreadsLayoutTests
{
    [Test]
    [Arguments(440, DiffMode.Unified)]
    [Arguments(440, DiffMode.SideBySide)]
    [Arguments(900, DiffMode.Unified)]
    [Arguments(900, DiffMode.SideBySide)]
    [Arguments(1440, DiffMode.Unified)]
    [Arguments(1440, DiffMode.SideBySide)]
    public async Task Each_thread_sits_in_its_rows_band_and_over_nothing_else(int width, DiffMode mode)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = width, Height = 900, Content = view };
            window.Show();
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            detail.StartAction("open-file:/src/Export/RetryBudget.cs");
            await detail.AllLoaded;
            detail.FileDiff.SetMode(mode);
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            var found = Check(detail.FileDiff, view.GetVisualDescendants().OfType<DiffView>().Single(), $"{mode} at {width}");
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    private static List<string> Check(FileDiffViewModel diff, DiffView control, string at)
    {
        var problems = new List<string>();
        var rowOf = diff.Annotations!.ToDictionary(a => a.Content, a => a.Row, ReferenceEqualityComparer.Instance);
        var boxes = new List<(string Name, Rect Box, int Row)>();
        foreach (var child in control.AnnotationControls)
        {
            var content = (child as ContentControl)?.Content!;
            var name = content is DiffThreadItem item ? $"thread {item.Thread.Id}" : content.GetType().Name;
            var box = child.Bounds;
            var row = rowOf[content];
            boxes.Add((name, box, row));
            if (box.Height < 1)
            {
                problems.Add($"{at}: {name} has no height");
            }

            if (box.X < -0.5 || box.Right > control.Bounds.Width + 0.5)
            {
                problems.Add($"{at}: {name} leaves the diff ({box.X:F0}..{box.Right:F0} of {control.Bounds.Width:F0})");
            }

            var top = row < 0 ? 0 : control.RowTop(row) + control.RowHeight;
            var bottom = control.RowTop(row + 1);
            if (box.Y < top - 0.5 || box.Bottom > bottom + 0.5)
            {
                problems.Add($"{at}: {name} at {box.Y:F0}..{box.Bottom:F0} is outside its band {top:F0}..{bottom:F0}");
            }
        }

        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                if (boxes[i].Box.Intersect(boxes[j].Box) is { Width: > 0.5, Height: > 0.5 })
                {
                    problems.Add($"{at}: {boxes[i].Name} lies over {boxes[j].Name}");
                }
            }
        }

        if (boxes.Count < 8)
        {
            problems.Add($"{at}: only {boxes.Count} annotations are drawn");
        }

        return problems;
    }
}
