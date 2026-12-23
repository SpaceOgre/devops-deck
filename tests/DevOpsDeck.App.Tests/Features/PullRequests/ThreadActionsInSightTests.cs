using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Resolve and Reactivate are sent at once, so they act only on a thread the user sees (the review of #93): from a tab
/// that does not show the selected thread, E and Shift+E only show the Comments tab; the palette's entries name the thread
/// they act on. The fixtures' !4821, thread 2 (Noor Sample's, pending).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ThreadActionsInSightTests
{
    private static async Task<PullRequestPanel> OnOverviewWithThread2Async(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var detail = panel.Detail;
        detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
        await detail.AllLoaded;
        detail.ShowTab(PullRequestTab.Comments);
        detail.Comments.SelectThread(detail.Comments.UnresolvedThreads.Single(t => t.Id == 2));
        detail.ShowTab(PullRequestTab.Overview);
        return panel;
    }

    private static List<string> Patches(DefaultFixtures fixtures) =>
        [.. fixtures.Requests.Where(r => r.StartsWith("PATCH ", StringComparison.Ordinal))];

    [Test]
    [Arguments(PullRequestTab.Overview)]
    [Arguments(PullRequestTab.Files)]
    [Arguments(PullRequestTab.Commits)]
    public async Task From_a_tab_without_the_thread_the_key_only_shows_the_comments_tab(PullRequestTab tab)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OnOverviewWithThread2Async(fixtures, test);
        var detail = panel.Detail;
        detail.ShowTab(tab);

        await Assert.That(detail.StartAction(PullRequestActions.ResolveThread.Name)).IsTrue();

        await Assert.That(detail.IsCommentsTab).IsTrue();
        await Assert.That(detail.Comments.SelectedThread!.Id).IsEqualTo(2);
        await Assert.That(Patches(fixtures)).IsEmpty();
        await Assert.That(test.Services.Actions.HasResult).IsFalse();

        // In view now: the next press sends it.
        await Assert.That(detail.StartAction(PullRequestActions.ResolveThread.Name)).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Patches(fixtures)).Count().IsEqualTo(1);
    }

    [Test]
    public async Task The_palette_entry_names_the_thread_and_acts_on_it_from_any_tab()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OnOverviewWithThread2Async(fixtures, test);
        var detail = panel.Detail;
        var context = new FeatureContext(test.Services, new RecordingNavigator());

        var commands = PullRequestsFeature.SubjectCommands(context, detail).ToList();

        await Assert.That(commands.Select(c => c.Title)).DoesNotContain(PullRequestActions.ResolveThread.Title);
        await Assert.That(commands.Select(c => c.Title)).DoesNotContain(PullRequestActions.ReactivateThread.Title);
        await Assert.That(commands.Select(c => c.Title)).DoesNotContain(t => t.StartsWith("Pull request: reactivate", StringComparison.Ordinal));
        var resolve = commands.Single(c => c.Title == "Pull request: resolve Noor Sample's thread (!4821)");

        resolve.Run();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Resolved Noor Sample's thread (!4821).");
        await Assert.That(Patches(fixtures).Single()).Contains("/pullRequests/4821/threads/2?");
    }

    [Test]
    public async Task The_palette_entry_does_nothing_when_its_thread_is_gone()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OnOverviewWithThread2Async(fixtures, test);

        await Assert.That(panel.Detail.Comments.StartNamedThreadAction(PullRequestActions.ResolveThread.Name, 999)).IsFalse();
        await Assert.That(Patches(fixtures)).IsEmpty();
    }
}
