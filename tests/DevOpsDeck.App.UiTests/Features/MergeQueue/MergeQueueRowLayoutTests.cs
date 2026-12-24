using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.MergeQueue;

/// <summary>
/// The merge queue row (<see cref="MergeQueueRow"/>, two lines) laid out in a real (headless) visual tree from 1600 px down
/// to 300 (<see cref="LayoutWidths.Sweep"/>'s widths), with every row of the default fixture's queue page. On each width: no
/// part overlaps another, nothing is drawn outside the row, line 1 trims only its title (the dot, the place, the id and the
/// age stay whole), the badges at the right of line 2 and the queue's activity never go, and line 2 starts under the title.
/// Across the sweep the flag (!4833, flagged by me) gives way first, then the target branch, the repository and the author
/// give way and the title trims.
/// </summary>
public class MergeQueueRowLayoutTests
{
    private const int Narrowest = 300;

    // Inset.UnderTitle's left value.
    private const double UnderTitle = 24;

    [Test]
    public async Task Every_row_of_the_queue_gives_way_without_overlapping()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var all = new Seen();
            foreach (var row in page.Panel.VisibleRows())
            {
                // Mine has drafts too, so the pencil with their number is among the parts.
                row.PullRequest.DraftCount = row.IsMine ? 12 : 0;
                Sweep(row, $"!{row.Id}", all);
            }

            page.OnHidden();
            return all;
        });

        await Assert.That(seen.Rows).IsEqualTo(8);
        await Assert.That(seen.Problems).IsEmpty();
        await Assert.That(seen.TitleTrimmed).IsTrue();
        await Assert.That(seen.TargetGone).IsTrue();
        await Assert.That(seen.AuthorGone).IsTrue();
        await Assert.That(seen.FlagGone).IsTrue();
    }

    private sealed class Seen
    {
        public List<string> Problems { get; } = [];

        public int Rows { get; set; }

        public bool TitleTrimmed { get; set; }

        public bool TargetGone { get; set; }

        public bool AuthorGone { get; set; }

        public bool FlagGone { get; set; }
    }

    private static void Sweep(MergeQueueRowViewModel model, string name, Seen seen)
    {
        seen.Rows++;
        var row = new MergeQueueRow { DataContext = model };
        var window = new Window { Width = 1600, Height = 400, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
        window.Show();
        var lines = row.GetVisualDescendants().OfType<PriorityRowPanel>().ToList();
        var (first, second) = (lines[0], lines[1]);
        var title = first.Children.OfType<TextBlock>().Single(t => PriorityRowPanel.GetGiveWay(t) == 9);
        var author = second.Children.OfType<DockPanel>().Single();
        var activity = second.Children.OfType<TextBlock>().Single(t => PriorityRowPanel.GetGiveWay(t) == 6);
        var target = second.Children.OfType<TextBlock>().Single(t => PriorityRowPanel.GetGiveWay(t) == 2);
        var flag = second.Children.OfType<GlyphIcon>().Single(t => PriorityRowPanel.GetGiveWay(t) == 1);
        var badges = second.Children.OfType<StackPanel>().Single(p => !PriorityRowPanel.GetDrops(p));
        var natural = new Dictionary<Control, double>();
        var widestTitle = 0.0;
        foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
        {
            row.Width = width;
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var at = $"{name} at {width}";

            var shown = lines
                .SelectMany(line => line.Children.Where(c => c.IsVisible).Select(c => (Part: c, Rect: Boxes.Visible(c, row, ownClip: true))))
                .Where(p => p.Rect.Width > 0 && p.Rect.Height > 0)
                .ToList();
            for (var i = 0; i < shown.Count; i++)
            {
                for (var j = i + 1; j < shown.Count; j++)
                {
                    if (shown[i].Rect.Intersects(shown[j].Rect))
                    {
                        seen.Problems.Add($"{at}: {Describe(shown[i].Part)} {shown[i].Rect} overlaps {Describe(shown[j].Part)} {shown[j].Rect}");
                    }
                }

                var rect = shown[i].Rect;
                if (rect.X < -0.5 || rect.Right > width + 0.5 || rect.Y < -0.5 || rect.Bottom > row.Bounds.Height + 0.5)
                {
                    seen.Problems.Add($"{at}: {Describe(shown[i].Part)} {rect} is drawn outside the row ({row.Bounds.Size})");
                }
            }

            foreach (var line in lines)
            {
                foreach (var part in line.Children.Where(c => c.IsVisible))
                {
                    natural[part] = Math.Max(natural.GetValueOrDefault(part), line.WidthOf(part));
                }
            }

            foreach (var part in first.Children.Where(c => c != title && c.IsVisible))
            {
                if (Boxes.Visible(part, row, ownClip: true).Width < natural[part] - 0.5)
                {
                    seen.Problems.Add($"{at}: {Describe(part)} on line 1 is not whole ({Boxes.Visible(part, row, ownClip: true).Width} of {natural[part]})");
                }
            }

            if (badges.Children.Any(c => c.IsVisible) && Boxes.Visible(badges, row, ownClip: true).Width < natural[badges] - 0.5)
            {
                seen.Problems.Add($"{at}: the badges are not whole ({Boxes.Visible(badges, row, ownClip: true).Width} of {natural[badges]})");
            }

            if (Boxes.Visible(activity, row, ownClip: true).Width <= 0)
            {
                seen.Problems.Add($"{at}: the queue's activity is gone");
            }

            var firstX = first.TranslatePoint(default, row)!.Value.X;
            var secondX = second.TranslatePoint(default, row)!.Value.X;
            if (Math.Abs(secondX - firstX - UnderTitle) > 0.5)
            {
                seen.Problems.Add($"{at}: line 2 starts at {secondX}, not under the title ({firstX} + {UnderTitle})");
            }

            // The flag gives way first: nothing else on line 2 gives way while it still shows.
            if (flag.IsVisible && second.WidthOf(flag) > 0)
            {
                seen.Problems.AddRange(second.Children
                    .Where(c => c != flag && c.IsVisible && PriorityRowPanel.GetGiveWay(c) > 1 && second.WidthOf(c) < natural[c] - 0.5)
                    .Select(c => $"{at}: {Describe(c)} gave way while the flag still shows"));
            }

            seen.FlagGone |= flag.IsVisible && second.WidthOf(flag) <= 0;
            seen.TargetGone |= Boxes.Visible(target, row, ownClip: true).Width <= 0;
            seen.AuthorGone |= Boxes.Visible(author, row, ownClip: true).Width <= 0;
            var titleWidth = Boxes.Visible(title, row, ownClip: true).Width;
            widestTitle = Math.Max(widestTitle, titleWidth);
            seen.TitleTrimmed |= titleWidth < widestTitle - 0.5;
        }

        window.Close();
    }

    private static string Describe(Control control) => control switch
    {
        TextBlock text => $"'{text.Text}'",
        _ => control.GetType().Name,
    };
}
