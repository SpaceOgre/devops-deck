using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

[TestExecutor<DedicatedThreadExecutor>]
public class DetailFreshnessTests
{
    [Test]
    public async Task A_listed_item_tab_shows_the_source_fetch_time()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = ApprovalLists.Acquire(fixtures.Connection, test.Sync);
        var lists = lease.Value;
        await lists.WhenLoadedAsync();
        var approval = lists.Value!.Approvals[0];
        var fetchedAt = lists.Source.LastUpdated;
        await Assert.That(fetchedAt).IsNotNull();
        var before = fixtures.Requests.Count;
        test.Time.Advance(TimeSpan.FromSeconds(10));

        using var tab = new ApprovalItemTab(approval.Id, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.LoadedAt).IsEqualTo(test.Time.GetUtcNow());
        await Assert.That(tab.Detail.Selected!.FetchedAt).IsEqualTo(fetchedAt);
        await Assert.That(tab.Detail.Selected.UpdatedText).StartsWith("Updated ");

        // The approval is the list's; only the deploy targets, which no page has read here, are read for its warning.
        await Assert.That(fixtures.Requests.Skip(before).Where(r => r.Contains(approval.Id.ToString("D"), StringComparison.OrdinalIgnoreCase))).IsEmpty();
    }

    [Test]
    public async Task A_failed_tab_refresh_keeps_the_time_of_the_data_still_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4760, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var before = test.Time.GetUtcNow();
        await Assert.That(tab.Detail.Selected!.FetchedAt).IsEqualTo(before);

        test.Time.Advance(TimeSpan.FromMinutes(1));
        fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests/4760?", StringComparison.Ordinal)
            ? HttpStatusCode.InternalServerError : null;
        tab.Reload();
        await tab.WhenIdleAsync();
        await Assert.That(tab.ErrorText).IsNotNull();
        await Assert.That(tab.Detail.Selected.FetchedAt).IsEqualTo(before);

        fixtures.Capture.Status = null;
        tab.Reload();
        await tab.WhenIdleAsync();
        await Assert.That(tab.Detail.Selected.FetchedAt).IsEqualTo(test.Time.GetUtcNow());
    }

    [Test]
    public async Task A_detail_pane_updates_its_time_when_fresh_data_arrives()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var row = panel.CreatedByMe.Single(r => r.Id == 4821);
        panel.Detail.Selected = row;
        await panel.Detail.AllLoaded;
        await Assert.That(row.FetchedAt).IsEqualTo(test.Time.GetUtcNow());
        test.Time.Advance(TimeSpan.FromSeconds(10));

        await panel.RefreshAndWaitAsync();
        await Assert.That(row.FetchedAt).IsEqualTo(test.Time.GetUtcNow());
    }
}
