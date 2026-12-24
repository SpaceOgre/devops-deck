using System.Globalization;
using System.Net;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// What a refresh of my pull requests reads of each row (<see cref="PullRequestDetailReads"/>), and what a write from a pull
/// request opened beside reads (<see cref="WrittenPullRequests"/>). In the fixtures !4821 has a check that runs, !4817 is in
/// the merge queue, !4809 and !4802 have nothing that moves; !4830, !4826 and !4833 wait for my review.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestReadsTests
{
    private const string CreatedList = "searchCriteria.creatorId";
    private const string ReviewingList = "searchCriteria.reviewerId";

    [Test]
    public async Task A_poll_reads_the_details_of_my_own_only_when_they_can_have_changed_and_all_within_five_minutes()
    {
        using var open = await Open.WithListsAsync();
        List<int> polls = [];
        List<string> second = [];
        for (var i = 0; i < 7; i++)
        {
            var sent = await open.PollAsync();
            polls.Add(sent.Count);
            second = i == 1 ? sent : second;
        }

        // The two lists (2), everything of the three that wait for me (9), what a running check changes of !4821 (2) and the
        // merge queue's statuses of !4817 (1): 14. At four and a half minutes everything: 23, what every poll took before.
        await Assert.That(string.Join(' ', polls)).IsEqualTo("14 14 14 14 14 23 14");
        foreach (var (id, parts) in new[] { (4830, 3), (4826, 3), (4833, 3), (4821, 2), (4817, 1), (4809, 0), (4802, 0) })
        {
            await Assert.That(DetailsOf(second, id)).IsEqualTo(parts).Because($"!{id}");
        }

        await Assert.That(DetailsOf(second, 4821, "/threads")).IsEqualTo(0);
        await Assert.That(DetailsOf(second, 4817, "/statuses")).IsEqualTo(1);
    }

    [Test]
    public async Task A_row_the_list_says_has_changed_is_read_and_so_is_one_whose_run_was_seen_to_finish()
    {
        using var open = await Open.WithListsAsync();
        open.Fixtures.Capture.MapBody = (uri, body) => uri.Contains(CreatedList, StringComparison.Ordinal)
            ? body.Replace("Bump the HTTP client to the next major version", "Bump the HTTP client", StringComparison.Ordinal) : body;
        var renamed = await open.PollAsync();
        await Assert.That(DetailsOf(renamed, 4809)).IsEqualTo(3);
        await Assert.That(DetailsOf(renamed, 4802)).IsEqualTo(0);
        await Assert.That(DetailsOf(await open.PollAsync(), 4809)).IsEqualTo(0);

        ListSightings.For(open.Connection).ReportRuns([new SeenRun(9990, 4802, 41, "Running/None", false, open.Test.Time.GetUtcNow())], open.Test.Time.GetUtcNow());
        var seen = await open.PollAsync();
        await Assert.That(DetailsOf(seen, 4802)).IsEqualTo(3);
        await Assert.That(DetailsOf(seen, 4809)).IsEqualTo(0);
    }

    [Test]
    public async Task F5_reads_everything_and_a_pull_request_a_pane_shows_is_read_at_every_poll()
    {
        using var open = await Open.WithListsAsync();
        await open.PollAsync();
        using var panel = new PullRequestPanel(open.Connection, open.Test.Services, showOther: false) { AutoSelect = false, IsPageVisible = true };
        await panel.WhenLoadedAsync();

        var before = open.Fixtures.Requests.Count;
        await open.Test.Sync.RefreshedAsync(panel.Refresh);
        await panel.Detail.AllLoaded;

        // The lists' own 23; the selected row's work items besides.
        await Assert.That(open.Since(before).Count(r => !r.Contains("workitems", StringComparison.Ordinal))).IsEqualTo(23);

        // Selected after a poll that kept its details: the pane reads its own, never the kept ones.
        await open.PollAsync();
        before = open.Fixtures.Requests.Count;
        var row = panel.CreatedByMe.Single(r => r.Id == 4809);
        await Assert.That(row.NeedsDetails).IsTrue();
        panel.Detail.Selected = row;
        await panel.Detail.AllLoaded;
        await Assert.That(DetailsOf(open.Since(before), 4809)).IsEqualTo(3);
        await Assert.That(row.NeedsDetails).IsFalse();

        var polled = await open.PollAsync();
        await panel.Detail.AllLoaded;
        await Assert.That(DetailsOf(polled, 4809)).IsEqualTo(3);
        await Assert.That(DetailsOf(polled, 4802)).IsEqualTo(0);

        // Left again: the first poll after may use what was read for it.
        panel.Detail.Selected = panel.NeedsMyReview.First();
        await panel.Detail.AllLoaded;
        await Assert.That(DetailsOf(await open.PollAsync(), 4809)).IsEqualTo(0);
    }

    [Test]
    public async Task A_row_with_kept_details_says_when_they_were_read_and_the_list_when_it_was()
    {
        using var open = await Open.WithListsAsync();
        var first = open.Lists.CreatedSource.LastUpdated;
        await open.PollAsync();
        await open.PollAsync();
        var now = open.Test.Time.GetUtcNow();
        await Assert.That(open.Lists.CreatedSource.LastUpdated).IsEqualTo(now);
        await Assert.That(open.Row(4809).FetchedAt).IsEqualTo(first);
        await Assert.That(open.Row(4821).FetchedAt).IsEqualTo(first);
        await Assert.That(open.Row(4830).FetchedAt).IsEqualTo(now);
    }

    [Test]
    public async Task A_failed_read_is_said_and_not_kept()
    {
        using var open = await Open.WithListsAsync();
        open.Fixtures.Capture.Status = (_, uri) => uri.Contains("/pullRequests/4809/threads", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        await open.Test.Sync.RefreshedAsync(open.Lists.RefreshAll);
        await Assert.That(open.Lists.CreatedSource.LastError).IsNotNull();

        open.Fixtures.Capture.Status = null;
        await Assert.That(DetailsOf(await open.PollAsync(), 4809)).IsEqualTo(3);
        await Assert.That(open.Lists.CreatedSource.LastError).IsNull();
    }

    [Test]
    public async Task A_vote_from_a_pull_request_beside_moves_its_row_and_reads_no_list()
    {
        using var open = await Open.WithListsAsync();
        using var tab = await open.TabAsync(4830);
        await Assert.That(open.Lists.NeedsMyReview.Any(r => r.Id == 4830)).IsTrue();
        var others = open.Lists.NeedsMyReview.Where(r => r.Id != 4830).Select(r => (r, r.Snapshot)).ToList();
        var updated = open.Lists.ReviewingSource.LastUpdated;
        open.Test.Time.Advance(TimeSpan.FromSeconds(5));
        open.ById(4830, body => new System.Text.RegularExpressions.Regex("\"vote\": 0").Replace(body, "\"vote\": 10", 1));

        var sent = await open.WriteAsync(tab);

        // By id with its details (4) and the pane's work item links (1, and 1 for the items when it has any).
        await Assert.That(Lists(sent)).IsEqualTo(0);
        await Assert.That(DetailsOf(sent, 4830)).IsEqualTo(3);
        await Assert.That(sent.Count).IsLessThanOrEqualTo(6);
        await Assert.That(open.Lists.NeedsMyReview.Any(r => r.Id == 4830)).IsFalse();
        await Assert.That(open.Lists.Other.Single(r => r.Id == 4830).Snapshot!.MyVote).IsEqualTo(10);

        // The other rows and the list's own time are as they were.
        await Assert.That(others.All(o => ReferenceEquals(o.r.Snapshot, o.Snapshot))).IsTrue();
        await Assert.That(open.Lists.ReviewingSource.LastUpdated).IsEqualTo(updated);
    }

    [Test]
    public async Task A_completed_one_leaves_the_lists_and_all_active_shows_a_write_too()
    {
        using var open = await Open.WithListsAsync();
        using var all = AllPullRequestLists.Acquire(open.Connection, open.Test.Services.Sync);
        await all.Value.WhenLoadedAsync();
        using var tab = await open.TabAsync(4809);
        open.ById(4809, body => body.Replace("Bump the HTTP client to the next major version", "Bump the HTTP client", StringComparison.Ordinal));
        await Assert.That(Lists(await open.WriteAsync(tab))).IsEqualTo(0);
        await Assert.That(open.Row(4809).Title).IsEqualTo("Bump the HTTP client");
        await Assert.That(all.Value.Rows.Single(r => r.Id == 4809).Title).IsEqualTo("Bump the HTTP client");
        await Assert.That(all.Value.Rows.Single(r => r.Id == 4809).Group).IsEqualTo(PullRequestGroup.AllActive);

        open.ById(4809, body => body.Replace("\"status\": \"active\"", "\"status\": \"completed\"", StringComparison.Ordinal));
        await open.WriteAsync(tab);
        await Assert.That(open.Lists.CreatedByMe.Any(r => r.Id == 4809)).IsFalse();
        await Assert.That(all.Value.Rows.Any(r => r.Id == 4809)).IsFalse();
    }

    [Test]
    public async Task A_write_makes_the_next_poll_read_the_details_again_also_when_the_tab_was_closed()
    {
        using var open = await Open.WithListsAsync();
        var tab = await open.TabAsync(4802);
        open.Test.Time.Advance(TimeSpan.FromSeconds(5));
        tab.RefreshFor(tab.Detail.Selected!);
        tab.Dispose();
        await open.Test.Sync.WhenSettledAsync();
        await Wait.UntilAsync(() => open.Row(4802).FetchedAt == open.Test.Time.GetUtcNow(), "the row shows the read after the write");
        await Assert.That(DetailsOf(await open.PollAsync(), 4802)).IsEqualTo(3);
    }

    [Test]
    public async Task A_refresh_on_its_way_during_the_write_is_followed_by_another()
    {
        using var open = await Open.WithListsAsync();
        using var tab = await open.TabAsync(4830);
        var gate = new TaskCompletionSource();
        var held = 0;
        open.Fixtures.Capture.Hold = uri => uri.Contains(ReviewingList, StringComparison.Ordinal) && Interlocked.Increment(ref held) == 1 ? gate.Task : Task.CompletedTask;
        open.Lists.ReviewingSource.RefreshNow();
        await Wait.UntilAsync(() => Volatile.Read(ref held) == 1, "the list's refresh is on its way");
        var before = open.Fixtures.Requests.Count;
        tab.RefreshFor(tab.Detail.Selected!);
        await tab.WhenIdleAsync();
        gate.SetResult();
        await Wait.UntilAsync(() => Volatile.Read(ref held) == 2, "the list is read again after it");
        await open.Test.Sync.WhenSettledAsync();
        await Assert.That(open.Since(before).Count(r => r.Contains(CreatedList, StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    public async Task A_write_whose_read_fails_reads_the_lists()
    {
        using var open = await Open.WithListsAsync();
        using var tab = await open.TabAsync(4830);
        open.Fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests/4830?", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null;
        var sent = await open.WriteAsync(tab);

        // The one list that holds it, whole, as after a write from the page.
        await Assert.That(Lists(sent)).IsEqualTo(1);
        await Assert.That(DetailsOf(sent, 4826)).IsEqualTo(3);
        await Assert.That(tab.ErrorText).IsNotNull();
    }

    [Test]
    [Arguments(4821, 1)]
    [Arguments(4809, 0)]
    public async Task The_merge_queue_is_read_again_only_for_a_pull_request_in_it(int id, int reads)
    {
        using var open = await Open.WithListsAsync();
        using var queue = MergeQueueLists.Acquire(open.Connection, open.Test.Services.Sync);
        await queue.Value.WhenLoadedAsync();
        using var tab = await open.TabAsync(id);
        var sent = await open.WriteAsync(tab);

        // The queue's own list has neither a creator nor a reviewer; my lists are not read for either.
        await Assert.That(sent.Count(r => r.Contains("pullrequests?", StringComparison.Ordinal))).IsEqualTo(reads);
        await Assert.That(Lists(sent)).IsEqualTo(0);
    }

    private static int Lists(IEnumerable<string> sent) =>
        sent.Count(r => r.Contains(CreatedList, StringComparison.Ordinal) || r.Contains(ReviewingList, StringComparison.Ordinal));

    // The threads, statuses and evaluations read of one pull request (or one of them).
    private static int DetailsOf(IEnumerable<string> sent, int id, string? part = null)
    {
        var key = id.ToString(CultureInfo.InvariantCulture);
        string[] parts = [$"/pullRequests/{key}/threads", $"/pullRequests/{key}/statuses", $"%2F{key}&"];
        return sent.Count(r => parts.Any(p => r.Contains(p, StringComparison.Ordinal)) && (part is null || r.Contains(part, StringComparison.Ordinal)));
    }

    private sealed class Open(DefaultFixtures fixtures, TestServices test, ConnectionShared<PullRequestLists>.Lease lease) : IDisposable
    {
        public DefaultFixtures Fixtures { get; } = fixtures;

        public TestServices Test { get; } = test;

        public PullRequestLists Lists { get; } = lease.Value;

        public ActiveConnection Connection => Test.Services.Connection.Current!;

        public static async Task<Open> WithListsAsync()
        {
            var fixtures = new DefaultFixtures();
            var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            var lease = PullRequestLists.Acquire(test.Services.Connection.Current!, test.Services.Sync);
            lease.IsPageVisible = true;
            await lease.Value.WhenLoadedAsync();
            await test.Sync.WhenSettledAsync();
            return new Open(fixtures, test, lease);
        }

        public PullRequestRowViewModel Row(int id) => Lists.CreatedByMe.Concat(Lists.NeedsMyReview).Concat(Lists.Other).Single(r => r.Id == id);

        public List<string> Since(int before) => [.. Fixtures.Requests.Skip(before)];

        // Rewrites what the pull request read by id answers.
        public void ById(int id, Func<string, string> change) => Fixtures.Capture.MapBody = (uri, body) =>
            uri.Contains($"/pullrequests/{id.ToString(CultureInfo.InvariantCulture)}?", StringComparison.Ordinal) ? change(body) : body;

        public async Task<PullRequestItemTab> TabAsync(int id)
        {
            var tab = new PullRequestItemTab(id, Connection, Test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            await Test.Sync.WhenSettledAsync();
            return tab;
        }

        // What every write from the tab does once it is sent.
        public async Task<List<string>> WriteAsync(PullRequestItemTab tab)
        {
            var before = Fixtures.Requests.Count;
            tab.RefreshFor(tab.Detail.Selected!);
            await tab.WhenIdleAsync();
            await Test.Sync.WhenSettledAsync();
            await tab.WhenIdleAsync();
            return Since(before);
        }

        public async Task<List<string>> PollAsync()
        {
            var before = Fixtures.Requests.Count;
            var parks = Lists.Sources.Cast<ISyncSourceControl>().Select(s => s.NextParkAsync()).ToList();
            Test.Time.Advance(TimeSpan.FromSeconds(45));
            await Task.WhenAll(parks);
            await Test.Sync.WhenSettledAsync();
            return Since(before);
        }

        public void Dispose()
        {
            lease.Dispose();
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
