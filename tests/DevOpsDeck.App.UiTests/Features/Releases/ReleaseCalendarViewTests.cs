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
/// The head of the Releases page laid out in a real (headless, Skia with Inter) visual tree from 1600 px down to 360
/// (<see cref="LayoutWidths.Sweep"/>'s widths), over the default fixtures: no word of the calendar lies on another word, a
/// diamond or outside the calendar, the rows' labels stay beside it and line up with its rows, and nothing but the fold
/// button takes the focus.
/// </summary>
public class ReleaseCalendarViewTests
{
    private const int Narrowest = 360;

    [Test]
    public async Task The_calendar_gives_way_without_overlapping()
    {
        var (problems, words) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var view = new ReleaseHeadView { DataContext = page.Board.Head };
            var found = Sweep(view);
            page.OnHidden();
            return found;
        });

        await Assert.That(problems).IsEmpty();
        // At the widest every phase, version and date is written.
        await Assert.That(words).Contains("Development");
        await Assert.That(words).Contains("freeze");
        await Assert.That(words).Contains("v2.7.1");
        await Assert.That(words).Contains("v2.8.0 waits");
    }

    private static (List<string> Problems, List<string> Words) Sweep(ReleaseHeadView view)
    {
        var window = new Window { Width = 1600, Height = 900, Content = new Border { Child = view, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var panel = view.GetVisualDescendants().OfType<ReleaseCalendarPanel>().Single();
        var row = (double)Application.Current!.FindResource("Size.Calendar.Row")!;
        var problems = new List<string>();
        var widest = new List<string>();
        var focusable = view.GetVisualDescendants().OfType<Control>().Where(c => c.Focusable && c.IsTabStop).Select(c => c.Name).ToList();
        if (focusable is not ["FoldButton"])
        {
            problems.Add($"takes the focus: {string.Join(", ", focusable)}");
        }

        foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var drawn = panel.Drawn.Where(d => d.Piece is CalendarPiece.Text or CalendarPiece.Diamond or CalendarPiece.Icon).ToList();
            var words = drawn.Where(d => d.Piece == CalendarPiece.Text).ToList();
            if (width == 1600)
            {
                widest.AddRange(words.Select(w => w.Text!));
            }

            foreach (var word in words)
            {
                if (word.Rect.X < -0.5 || word.Rect.Right > panel.Bounds.Width + 0.5)
                {
                    problems.Add($"{width}: \"{word.Text}\" leaves the calendar ({word.Rect} of {panel.Bounds.Width})");
                }

                foreach (var other in drawn.Where(o => !ReferenceEquals(o, word) && o.Rect.Intersects(word.Rect)))
                {
                    problems.Add($"{width}: \"{word.Text}\" lies on {other.Piece} {other.Text} ({word.Rect}, {other.Rect})");
                }
            }

            var calendar = Boxes.Visible(panel, view);
            if (calendar.Right > width + 0.5)
            {
                problems.Add($"{width}: the calendar leaves the head ({calendar})");
            }

            foreach (var badge in view.GetVisualDescendants().OfType<Badge>().Where(b => b.IsEffectivelyVisible))
            {
                var label = Boxes.Visible(badge, view);
                if (label.Right > calendar.X + 0.5)
                {
                    problems.Add($"{width}: the label {badge.Text} reaches into the calendar ({label}, {calendar})");
                }
            }

            var expected = (double)Application.Current!.FindResource("Size.Calendar.Axis")! + (double)Application.Current!.FindResource("Size.Calendar.Gap")!
                + (row * (panel.Calendar!.Sprints.Count + panel.Calendar.Environments.Count));
            if (Math.Abs(panel.Bounds.Height - expected) > 0.5)
            {
                problems.Add($"{width}: the calendar is {panel.Bounds.Height} high, not {expected}");
            }
        }

        window.Close();
        return (problems, widest);
    }
}
