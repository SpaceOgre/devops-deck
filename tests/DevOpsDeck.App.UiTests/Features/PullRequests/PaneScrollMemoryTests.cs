using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The pull request pane in a real (headless) visual tree: each pull request's tab comes back at the scroll position it
/// was left at, and one not looked at yet starts at the top.
/// </summary>
public class PaneScrollMemoryTests
{
    [Test]
    public async Task Going_back_to_a_pull_request_restores_the_tabs_scroll_position()
    {
        var (scrolled, other, restored) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 900, Height = 500, Content = view };
            window.Show();

            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            detail.ShowTab(PullRequestTab.Comments);
            await detail.AllLoaded;
            Dispatcher.UIThread.RunJobs();
            var comments = view.FindControl<ScrollViewer>("CommentsScroll")!;
            comments.Offset = new Avalonia.Vector(0, 250);
            Dispatcher.UIThread.RunJobs();
            var scrolled = comments.Offset.Y;

            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4809);
            await detail.AllLoaded;
            Dispatcher.UIThread.RunJobs();
            var other = view.FindControl<ScrollViewer>("OverviewScroll")!.Offset.Y;

            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            Dispatcher.UIThread.RunJobs();
            var restored = comments.Offset.Y;
            window.Close();
            return (scrolled, other, restored);
        });

        await Assert.That(scrolled).IsEqualTo(250);
        await Assert.That(other).IsEqualTo(0);
        await Assert.That(restored).IsEqualTo(250);
    }
}
