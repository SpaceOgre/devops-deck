using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

using static DevOpsDeck.App.Tests.Features.PullRequests.AbandonedPullRequestsTests;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The selected row's "Updated" time in All active and among the abandoned ones: a list's refresh keeps the row's checks
/// and comments from the earlier read, so until they are read again the time stays that read's.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OutdatedStampTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_refresh_that_keeps_old_checks_keeps_their_time(bool abandoned)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction(abandoned ? "filter:abandoned=yes" : "view:All active");
        await page.WhenLoadedAsync();
        var row = abandoned ? page.Panel.Abandoned[0] : page.Panel.AllActive[0];
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(row);
        await page.Panel.Detail.AllLoaded;
        var readAt = row.FetchedAt;
        await Assert.That(readAt).IsNotNull();

        // The row's own reads are held from here: after the list's refresh its checks are still the earlier ones.
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains($"/pullRequests/{row.Id}/", StringComparison.OrdinalIgnoreCase)
            || uri.Contains($"%2F{row.Id}", StringComparison.OrdinalIgnoreCase)
            ? held.Task
            : Task.CompletedTask;
        test.Time.Advance(TimeSpan.FromSeconds(30));
        var source = abandoned ? page.Panel.AbandonedLists!.Source : page.Panel.AllLists!.Source;
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed.WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(source.LastUpdated).IsNotEqualTo(readAt);
        await Assert.That(row.DetailsOutdated).IsTrue();
        await Assert.That(row.FetchedAt).IsEqualTo(readAt);
        held.TrySetResult();
    }
}
