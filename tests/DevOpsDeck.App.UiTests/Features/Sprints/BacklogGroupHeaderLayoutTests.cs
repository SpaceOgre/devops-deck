using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>
/// The Backlog view's group headers (<see cref="BacklogGroupHeader"/>) over the fixtures' groups (the backlog, two current
/// sprints with long titles, a coming one, closed), laid out from 1600 px down to 300 (<see cref="LayoutWidths.Sweep"/>):
/// on each width the chevron is whole at the left, the title starts after it, and nothing is drawn outside the header.
/// </summary>
public class BacklogGroupHeaderLayoutTests
{
    [Test]
    public async Task Each_group_header_keeps_its_chevron_whole_and_draws_nothing_outside_it()
    {
        var (problems, groups) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new SprintsViewModel(test.Services.Connection.Primary!, test.Services);
            page.OnShown();
            _ = page.StartAction("view:backlog");
            await page.WhenLoadedAsync();
            var problems = new List<string>();
            foreach (var group in page.Backlog.Groups)
            {
                var header = new BacklogGroupHeader { DataContext = group };
                var window = new Window { Width = 1600, Height = 200, Content = new Border { Child = header, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
                window.Show();
                foreach (var width in LayoutWidths.Sweep(1600, 300))
                {
                    header.Width = width;
                    window.Width = width;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var chevron = header.GetVisualDescendants().OfType<GlyphIcon>().Single(i => i.IsVisible);
                    var title = header.GetVisualDescendants().OfType<SectionHeader>().Single();
                    var chevronBox = chevron.Bounds.WithX(chevron.TranslatePoint(default, header)!.Value.X);
                    var titleLeft = title.TranslatePoint(default, header)!.Value.X;
                    var titleRight = titleLeft + title.Bounds.Width;
                    if (chevronBox.Width < chevron.DesiredSize.Width - 0.5 || chevronBox.X < 0)
                    {
                        problems.Add($"{group.Title} at {width}: the chevron is cut");
                    }

                    if (titleLeft < chevronBox.Right - 0.5)
                    {
                        problems.Add($"{group.Title} at {width}: the title overlaps the chevron");
                    }

                    if (titleRight > width + 0.5 || header.Bounds.Width > width + 0.5)
                    {
                        problems.Add($"{group.Title} at {width}: drawn past the header ({titleRight:0.#} > {width})");
                    }
                }

                window.Close();
            }

            page.OnHidden();
            return (problems, page.Backlog.Groups.Count);
        });

        await Assert.That(groups).IsEqualTo(4);
        await Assert.That(problems).IsEmpty();
    }
}
