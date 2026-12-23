using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// What F5 reads for each kind of item, on the shell the window has and through the call its key makes: the page, the tab
/// beside and the pane are read again, each request once, and the second answer is shown. That the key gets there from
/// whatever has the keyboard focus is <c>RefreshKeyTests</c>, in the window.
/// </summary>
public class RefreshReadsTests
{
    public enum Shown
    {
        WorkItemOnSprints,
        StoryOnBacklog,
        VersionOnReleases,
        MergeQueueRow,
        PullRequestBesideById,
        ListedPullRequestBeside,
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    [Arguments(Shown.WorkItemOnSprints)]
    [Arguments(Shown.StoryOnBacklog)]
    [Arguments(Shown.VersionOnReleases)]
    [Arguments(Shown.MergeQueueRow)]
    [Arguments(Shown.PullRequestBesideById)]
    [Arguments(Shown.ListedPullRequestBeside)]
    public async Task F5_reads_the_page_the_tab_and_the_pane_again_once_and_shows_the_answer(Shown shown)
    {
        (string Page, string[] Actions) setup = shown switch
        {
            Shown.WorkItemOnSprints => ("sprints", ["select-work-item:4131", "focus:detail"]),
            Shown.StoryOnBacklog => ("sprints", ["view:backlog", "select-work-item:4110", "focus:detail"]),
            Shown.VersionOnReleases => ("releases", ["select-version:v2.8.0", "focus:detail"]),
            Shown.MergeQueueRow => ("mergequeue", ["select-pull-request:4851", "focus:detail"]),
            Shown.PullRequestBesideById => ("sprints", ["open-beside:pullrequest:4760"]),
            Shown.ListedPullRequestBeside => ("pullrequests", ["select-pull-request:4821", "open-beside:pullrequest:4833"]),
            _ => throw new ArgumentOutOfRangeException(nameof(shown)),
        };
        var beside = shown is Shown.PullRequestBesideById or Shown.ListedPullRequestBeside;

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        var check = new RefreshCheck(fixtures, test, shell, async () => await Task.Yield());
        shell.Start(MainWindowViewModel.HomePage);
        await check.WaitAsync("the start");
        shell.NavigateTo(setup.Page);
        await check.WaitAsync("the page");
        foreach (var action in setup.Actions)
        {
            await Assert.That(shell.StartAction(action)).IsTrue();
            await check.WaitAsync($"after {action}");
        }

        await Assert.That(shell.CurrentPageKey).IsEqualTo(setup.Page);
        await Assert.That(shell.ShowsSidePane && shell.SidePane.ActiveTab is not null).IsEqualTo(beside);

        var found = new List<string>();
        await check.CheckRefreshAsync(() => shell.RefreshKey(), paneReads: !beside, showsText: !beside, job: false, found);
        await Assert.That(found).IsEmpty();
    }
}
