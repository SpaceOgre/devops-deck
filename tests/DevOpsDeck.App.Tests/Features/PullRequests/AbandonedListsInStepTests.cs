using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

using static DevOpsDeck.App.Tests.Features.PullRequests.AbandonedPullRequestsTests;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The "Abandoned" group against the active lists when the two are out of step: the selection's wait for a read made
/// after the ask (also one already in flight, a failed one, and one asked while the page is hidden), one row per pull
/// request, the 30-day cut on a cached list, a row's own refresh, and an earlier write's Undo once the pull request is
/// abandoned.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AbandonedListsInStepTests
{
    private static bool IsCreatorRead(string uri) => IsAbandonedRead(uri) && uri.Contains("creatorId", StringComparison.Ordinal);

    [Test]
    public async Task A_read_already_in_flight_does_not_end_the_selections_wait()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.CreatedByMe.Single(r => r.Id == 4802));
        var abandoned = page.Panel.AbandonedLists!;

        // An abandoned read is on its way (it read before !4802 was abandoned); then my active list drops !4802.
        var creatorReads = 0;
        var inFlight = new TaskCompletionSource();
        var entered = new TaskCompletionSource();
        fixtures.Capture.Hold = uri =>
        {
            if (IsCreatorRead(uri) && ++creatorReads == 1)
            {
                entered.TrySetResult();
                return inFlight.Task;
            }

            return Task.CompletedTask;
        };
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802)
            : IsCreatorRead(uri) && creatorReads > 1 ? WithAbandoned(body, 4802)
            : uri.Contains("/_apis/git/pullrequests/4802?", StringComparison.Ordinal) ? Abandon(body) : body;
        abandoned.RefreshNow();
        await entered.Task;
        var stale = Values(abandoned.Source, 1);
        var fresh = Values(abandoned.Source, 2);
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4802);

        // The older answer comes without !4802: the selection keeps waiting for the read asked after.
        inFlight.SetResult();
        await stale;
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4802);

        await fresh;
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Group == PullRequestGroup.Abandoned);
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4802);
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).Contains(4802);
    }

    [Test]
    public async Task The_wait_ends_on_its_own_reads_outcome_an_older_error_does_not_end_it_a_failed_read_does()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        var abandoned = page.Panel.AbandonedLists!;

        // An earlier read failed: its error is still the list's when the wait starts.
        fixtures.Capture.Status = (_, uri) => IsAbandonedRead(uri) ? System.Net.HttpStatusCode.InternalServerError : null;
        await Failed(abandoned);
        fixtures.Capture.Status = null;
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.CreatedByMe.Single(r => r.Id == 4802));
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => IsAbandonedRead(uri) ? held.Task : Task.CompletedTask;
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802) : IsCreatorRead(uri) ? WithAbandoned(body, 4802) : body;
        var next = Values(abandoned.Source, 1);
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4802);
        held.SetResult();
        await next;
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Group == PullRequestGroup.Abandoned);
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4802);

        // The awaited read fails: the wait ends, and what is read stays in its place, read by id.
        fixtures.Capture.Hold = null;
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.CreatedByMe.Single(r => r.Id == 4809));
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(Without(body, 4802), 4809) : IsCreatorRead(uri) ? WithAbandoned(body, 4802) : body;
        fixtures.Capture.Status = (_, uri) => IsAbandonedRead(uri) ? System.Net.HttpStatusCode.InternalServerError : null;
        var failed = Failed(abandoned, start: false);
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);
        await failed;
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Snapshot?.Group == PullRequestGroup.Other);
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4809);
        await Assert.That(page.Panel.CreatedByMe.Single(r => r.IsKept).Id).IsEqualTo(4809);
    }

    [Test]
    public async Task Abandoned_while_the_page_is_hidden_the_selection_waits_for_the_page_to_be_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.CreatedByMe.Single(r => r.Id == 4802));

        page.OnHidden();
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802)
            : IsCreatorRead(uri) ? WithAbandoned(body, 4802)
            : uri.Contains("/_apis/git/pullrequests/4802?", StringComparison.Ordinal) ? Abandon(body) : body;
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);
        await Assert.That(page.Panel.Detail.Selected?.Id).IsEqualTo(4802);
        await Assert.That(page.Panel.AbandonedLists).IsNull();

        page.OnShown();
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Group == PullRequestGroup.Abandoned);
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4802);
    }

    [Test]
    public async Task A_pull_request_in_an_active_list_and_the_abandoned_one_shows_once_in_the_active_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        var abandoned = page.Panel.AbandonedLists!;

        fixtures.Capture.MapBody = (uri, body) => IsCreatorRead(uri) ? WithAbandoned(body, 4802) : body;
        await NextValue(abandoned.Source, abandoned.RefreshNow);
        await Assert.That(abandoned.Rows.Select(r => r.Id)).Contains(4802);
        await Assert.That(page.Panel.CreatedByMe.Select(r => r.Id)).Contains(4802);
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).DoesNotContain(4802);
        var ids = page.Panel.VisibleRows().Select(r => r.Id).ToList();
        await Assert.That(ids.Distinct().Count()).IsEqualTo(ids.Count);

        // Once my active list drops it, it shows in Abandoned.
        fixtures.Capture.MapBody = (uri, body) => Mine(uri) ? Without(body, 4802) : IsCreatorRead(uri) ? WithAbandoned(body, 4802) : body;
        await NextValue(page.Panel.Lists.CreatedSource, page.Panel.Lists.RefreshNow);
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).Contains(4802);
        await Assert.That(page.Panel.CreatedByMe.Select(r => r.Id)).DoesNotContain(4802);
    }

    [Test]
    public async Task A_cached_list_is_cut_at_30_days_when_shown_before_it_is_read_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783, 4779]);
        page.StartAction("filter:abandoned=no");

        // 27 days later !4779 (abandoned 10 December) is past the window and !4783 (12 December) is not; the read is held,
        // so what shows is the cached list.
        test.Time.Advance(TimeSpan.FromDays(27));
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => IsAbandonedRead(uri) ? held.Task : Task.CompletedTask;
        page.StartAction("filter:abandoned=yes");
        var cached = Values(page.Panel.AbandonedLists!.Source, 1);
        await cached;
        await Assert.That(page.Panel.AbandonedLists!.Source.Value).IsNotNull();
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).IsEquivalentTo([4783]);
        held.SetResult();
    }

    [Test]
    public async Task Refreshing_for_an_abandoned_row_reads_the_abandoned_list_not_an_active_one()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        var row = page.Panel.Abandoned[0];
        var before = fixtures.Requests.Count;

        await NextValue(page.Panel.AbandonedLists!.Source, () => page.Panel.Lists.RefreshFor(row)).WaitAsync(TimeSpan.FromSeconds(10));
        var sent = fixtures.Requests.Skip(before).ToList();
        await Assert.That(sent.Count(IsAbandonedRead)).IsEqualTo(2);
        await Assert.That(sent.Where(r => r.Contains("searchCriteria.status=active", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    public async Task Undo_of_an_earlier_write_is_refused_once_the_pull_request_is_abandoned()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        page.Panel.IsOtherExpanded = true;
        ((IRowSelection)page.Panel.Detail.Selection).SelectRow(page.Panel.NeedsMyReview.Concat(page.Panel.Other).Single(r => r.Id == 4824));
        await Assert.That(page.Panel.Detail.StartAction("flag")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        var undo = test.Services.Actions.PendingUndo!;

        // !4824 is abandoned meanwhile: the abandoned list reads it so.
        var abandoned = page.Panel.AbandonedLists!;
        fixtures.Capture.MapBody = (uri, body) => IsAbandonedRead(uri) && uri.Contains("reviewerId", StringComparison.Ordinal)
            ? WithAbandoned(body, 4824, "reviewing.json") : body;
        await NextValue(abandoned.Source, abandoned.RefreshNow);
        var writes = fixtures.Requests.Count(r => r.StartsWith("PATCH", StringComparison.Ordinal));

        undo.Run();
        await Assert.That(test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(test.Services.Actions.LastResult.Message).IsEqualTo($"Undo is not sent: {PullRequestRules.AbandonedReason}");
        await Assert.That(fixtures.Requests.Count(r => r.StartsWith("PATCH", StringComparison.Ordinal))).IsEqualTo(writes);
    }

    // Completes once source has applied n more values from now.
    private static Task Values(SyncSource<PullRequestList> source, int n)
    {
        var done = new TaskCompletionSource();
        var seen = 0;
        void OnValue(object? sender, PullRequestList value)
        {
            if (++seen == n)
            {
                source.ValueChanged -= OnValue;
                done.TrySetResult();
            }
        }

        source.ValueChanged += OnValue;
        return done.Task;
    }

    // Completes once the list's error is set (after asking a refresh when start).
    private static Task Failed(AbandonedPullRequestLists lists, bool start = true)
    {
        var failed = new TaskCompletionSource();
        lists.PropertyChanged += (_, _) =>
        {
            if (lists.Error is not null && !lists.IsRefreshing)
            {
                failed.TrySetResult();
            }
        };
        if (start)
        {
            lists.RefreshNow();
        }

        return failed.Task;
    }
}
