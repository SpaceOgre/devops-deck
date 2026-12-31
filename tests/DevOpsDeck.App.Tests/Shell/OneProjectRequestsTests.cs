using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// What Pull requests and Pipelines ask for with one project connected, request by request: that some pages can show all
/// projects costs it nothing. The numbers were the same before they could
/// (Pipelines since one more at the start: the selected run's YAML, for which stage waits for which).
/// </summary>
public class OneProjectRequestsTests
{
    [Test]
    [Arguments("pullrequests", "", 26, 24, 213)]
    [Arguments("pullrequests", "view:all", 37, 6, 260)]
    [Arguments("pipelines", "", 22, 10, 140)]
    [Arguments("pipelines", "view:pipelines", 24, 2, 20)]
    [Arguments("pipelines", "view:library", 24, 2, 2)]
    public Task A_page_asks_for_as_much_as_it_did(string page, string action, int opened, int refreshed, int tenMinutes) => OneThread.RunAsync(async () =>
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);

        // The reviews before my own, always: a row selected in the list that comes first is read, and the first row of all after it.
        var reviews = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("searchCriteria.creatorId=", StringComparison.Ordinal) ? reviews.Task : Task.CompletedTask;
        shell.Start(page);
        if (shell.CurrentPage is PullRequestsViewModel pulls)
        {
            await pulls.Panel.Lists.ReviewingSource.FirstLoad;
        }

        reviews.SetResult();
        await SettleAsync();
        if (action.Length > 0)
        {
            await Assert.That(shell.StartAction(action)).IsTrue();
            await SettleAsync();
        }

        var atFirst = fixtures.Requests.Count;
        shell.Refresh();
        await SettleAsync();
        var afterRefresh = fixtures.Requests.Count;
        for (var i = 0; i < 40; i++)
        {
            test.Time.Advance(TimeSpan.FromSeconds(15));
            await SettleAsync();
        }

        await Assert.That((atFirst, afterRefresh - atFirst, fixtures.Requests.Count - afterRefresh)).IsEqualTo((opened, refreshed, tenMinutes));

        async Task SettleAsync()
        {
            await Task.Yield();
            await test.Sync.WhenSettledAsync();
            await shell.WhenIdleAsync();
        }
    });
}
