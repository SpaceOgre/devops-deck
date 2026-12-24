using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The Releases page's version row laid out in a real (headless, Skia with Inter) visual tree from 1600 px down to 300
/// (<see cref="LayoutWidths.Sweep"/>'s widths): a tagged version with three environment cells, and a next version without
/// cells. No part overlaps another or leaves the row, the cells keep their width (each as wide as its column header) at
/// the row's right end, the version's name stays whole, and the tag date gives way (trims, then goes).
/// </summary>
public class ReleaseRowLayoutTests
{
    private const int Narrowest = 300;

    [Test]
    [Arguments("v2.7.1")] // tagged, deployed on Test and Prod, failed on Demo
    [Arguments("v2.8.0")] // tagged, waiting on Test, a dash on Prod and Demo
    [Arguments("v2.7.2")] // the next patch on release/2.7: no cells, the longest metadata
    public async Task A_version_row_gives_way_without_overlapping(string name)
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var row = page.Board.VisibleRows().First(r => r.Name == name);
            var cells = row.Cells.Count;
            var found = Sweep(new ReleaseRow { DataContext = row }, cells);
            page.OnHidden();
            return (found.Problems, found.MetadataTrimmed, found.MetadataDropped, Cells: cells);
        });

        await Assert.That(seen.Problems).IsEmpty();
        await Assert.That(seen.MetadataTrimmed).IsTrue();

        // With cells the date goes at the narrowest; without, it only trims.
        await Assert.That(seen.MetadataDropped).IsEqualTo(seen.Cells > 0);
    }

    private static (List<string> Problems, bool MetadataTrimmed, bool MetadataDropped) Sweep(Control row, int cells)
    {
        var window = new Window { Width = 1600, Height = 600, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
        window.Show();
        var panel = row.GetVisualDescendants().OfType<TitleFirstRowPanel>().First();
        var cellWidth = (double)Application.Current!.FindResource("Size.ReleaseCell")!;
        var problems = new List<string>();
        var widestMetadata = 0.0;
        bool metadataTrimmed = false, metadataDropped = false;
        foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var parts = panel.Children
                .Where(c => TitleFirstRowPanel.GetRole(c) != RowRole.None)
                .Select(c => (Role: TitleFirstRowPanel.GetRole(c), Control: c, Rect: Boxes.Visible(c, row)))
                .Where(p => !IsEmpty(p.Rect))
                .ToList();
            for (var i = 0; i < parts.Count; i++)
            {
                for (var j = i + 1; j < parts.Count; j++)
                {
                    if (parts[i].Rect.Intersects(parts[j].Rect))
                    {
                        problems.Add($"{width}: {parts[i].Role} {parts[i].Rect} overlaps {parts[j].Role} {parts[j].Rect}");
                    }
                }

                if (parts[i].Rect.Right > width + 0.5)
                {
                    problems.Add($"{width}: {parts[i].Role} leaves the row ({parts[i].Rect})");
                }
            }

            var title = parts.FirstOrDefault(p => p.Role == RowRole.Title);
            if (title.Control is null || title.Rect.Width < title.Control.DesiredSize.Width - 0.5)
            {
                problems.Add($"{width}: the version's name is not whole ({title.Rect})");
            }

            if (cells > 0)
            {
                var badges = parts.FirstOrDefault(p => p.Role == RowRole.Badges);
                if (badges.Control is null || badges.Rect.Width < (cells * cellWidth) - 0.5)
                {
                    problems.Add($"{width}: the cells are not whole ({badges.Rect}, {cells} of {cellWidth})");
                }
                else if (badges.Rect.Right < width - 0.5 - 16)
                {
                    problems.Add($"{width}: the cells are not at the row's end ({badges.Rect})");
                }
            }

            var metadata = parts.FirstOrDefault(p => p.Role == RowRole.Metadata);
            metadataDropped |= metadata.Control is null;
            if (metadata.Control is not null)
            {
                widestMetadata = Math.Max(widestMetadata, metadata.Rect.Width);
                metadataTrimmed |= metadata.Rect.Width < widestMetadata - 0.5;
            }
        }

        window.Close();
        return (problems, metadataTrimmed, metadataDropped);
    }

    private static bool IsEmpty(Rect rect) => rect.Width <= 0 || rect.Height <= 0;
}
