using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>What is kept of the pull requests' statuses for Settings › Team profile: the latest per check, limited, for one connection.</summary>
public class PostedStatusesTests
{
    [Test]
    public async Task The_latest_status_of_each_check_is_kept_and_only_a_change_is_told()
    {
        using var fixtures = new DefaultFixtures();
        var posted = PostedStatuses.For(fixtures.Connection);
        var changes = 0;
        posted.Changed += (_, _) => changes++;

        posted.Keep(7, [Status(1, "Car 3"), Status(3, "Car 1"), Status(2, "Car 2"), Status(4, "Passed", "gate")]);
        posted.Keep(7, [Status(3, "Car 1"), Status(4, "Passed", "gate")]);
        posted.Keep(9, []);
        await Assert.That(changes).IsEqualTo(2);
        await Assert.That(posted.All.Select(p => p.PullRequest)).IsEquivalentTo([9, 7], CollectionOrdering.Matching);
        await Assert.That(posted.All[1].Latest.Select(s => s.Description!)).IsEquivalentTo(["Car 1", "Passed"]);

        posted.Forget(7);
        posted.Forget(7);
        await Assert.That(changes).IsEqualTo(3);
        await Assert.That(posted.All).Count().IsEqualTo(1);
    }

    [Test]
    public async Task The_pull_request_read_longest_ago_leaves_first()
    {
        using var fixtures = new DefaultFixtures();
        var posted = PostedStatuses.For(fixtures.Connection);
        for (var id = 1; id <= PostedStatuses.MaxPullRequests; id++)
        {
            posted.Keep(id, [Status(id, "Car 1")]);
        }

        posted.Keep(1, [Status(1, "Car 1")]);
        posted.Keep(1000, [Status(1000, "Car 1")]);
        var kept = posted.All.Select(p => p.PullRequest).ToList();
        await Assert.That(kept).Count().IsEqualTo(PostedStatuses.MaxPullRequests);
        await Assert.That((kept.Contains(1), kept.Contains(2), kept.Contains(1000))).IsEqualTo((true, false, true));
    }

    [Test]
    public async Task Each_connection_has_its_own_and_a_changed_profile_keeps_it()
    {
        using var fixtures = new DefaultFixtures();
        using var other = new DefaultFixtures();
        var posted = PostedStatuses.For(fixtures.Connection);
        await Assert.That(PostedStatuses.For(fixtures.Connection)).IsSameReferenceAs(posted);
        await Assert.That(ReferenceEquals(PostedStatuses.For(other.Connection), posted)).IsFalse();
    }

    [Test]
    public async Task A_list_drops_what_it_proves_closed_and_a_filtered_one_nothing()
    {
        var posted = new PostedStatuses(new FakeTimeProvider());
        foreach (var id in new[] { 1, 2, 3 })
        {
            posted.Keep(id, [Status(id, "Car 1")]);
        }

        // Mine: 1 and 2 are; 2 goes from the list, so it is closed. 3 is another's, and never was in it.
        posted.Listed([1, 2], posted.Mark(), PostedListing.Mine);
        posted.Listed([1], posted.Mark(), PostedListing.Some);
        await Assert.That(Ids(posted)).IsEquivalentTo([3, 2, 1], CollectionOrdering.Matching);
        posted.Listed([1], posted.Mark(), PostedListing.Mine);
        await Assert.That(Ids(posted)).IsEquivalentTo([3, 1], CollectionOrdering.Matching);

        // 4 was read after the list was asked for: opened since, so the list says nothing about it.
        var mark = posted.Mark();
        posted.Keep(4, [Status(4, "Car 1")]);
        posted.Listed([3], mark, PostedListing.All);
        await Assert.That(Ids(posted)).IsEquivalentTo([4, 3], CollectionOrdering.Matching);
    }

    [Test]
    public async Task What_was_seen_active_long_before_the_others_is_left_out()
    {
        var time = new FakeTimeProvider();
        var posted = new PostedStatuses(time);
        posted.Keep(1, [Status(1, "Car 1")]);
        posted.Keep(2, [Status(2, "Car 2")]);
        time.Advance(PostedStatuses.MaxBehind);
        posted.Listed([2], posted.Mark(), PostedListing.Some);
        await Assert.That(Ids(posted)).IsEquivalentTo([2, 1], CollectionOrdering.Matching);
        await Assert.That(posted.All[0].SeenAt - posted.All[1].SeenAt).IsEqualTo(PostedStatuses.MaxBehind);

        time.Advance(TimeSpan.FromMinutes(1));
        posted.Listed([2], posted.Mark(), PostedListing.Some);
        await Assert.That(Ids(posted)).IsEquivalentTo([2]);

        // All at rest (a laptop asleep) is not one behind the others.
        time.Advance(TimeSpan.FromDays(2));
        await Assert.That(Ids(posted)).IsEquivalentTo([2]);
    }

    [Test]
    [Arguments("merge queue")]
    [Arguments("all active")]
    public async Task A_pull_request_merged_without_being_opened_goes_with_the_next_whole_list(string list)
    {
        using var fixtures = new DefaultFixtures();
        var posted = PostedStatuses.For(fixtures.Connection);
        posted.Keep(Merged, [Status(1, "Car 1")]);
        await ReadAsync(fixtures.Connection, list);

        await Assert.That(Ids(posted)).DoesNotContain(Merged);
        posted.Keep(Merged, [Status(1, "Car 1")]);
        await ReadAsync(fixtures.Connection, "reviewing");
        await ReadAsync(fixtures.Connection, "created by me");
        await Assert.That(Ids(posted)).Contains(Merged);
    }

    [Test]
    [Arguments("merge queue")]
    [Arguments("all active")]
    public async Task A_cut_list_proves_nothing(string list)
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.AtOnce = uri => IsActiveList(uri) ? Page(uri) : null;
        var posted = PostedStatuses.For(fixtures.Connection);
        posted.Keep(Merged, [Status(1, "Car 1")]);
        await Assert.That((await ReadAsync(fixtures.Connection, list)).MayHaveMore).IsTrue();
        await Assert.That(Ids(posted)).Contains(Merged);
    }

    [Test]
    public async Task One_refresh_is_told_once_however_many_pull_requests_it_reads()
    {
        using var fixtures = new DefaultFixtures();
        var posted = PostedStatuses.For(fixtures.Connection);
        var changes = 0;
        posted.Changed += (_, _) => changes++;
        foreach (var (list, told) in new[] { ("merge queue", 1), ("created by me", 2), ("reviewing", 3), ("all active", 4) })
        {
            await ReadAsync(fixtures.Connection, list);
            await Assert.That(changes).IsEqualTo(told).Because(list);
        }

        await Assert.That(posted.All.Count).IsGreaterThan(3);
    }

    private const int Merged = 4242;

    private static Task<PullRequestList> ReadAsync(ActiveConnection connection, string list) => list switch
    {
        "merge queue" => LoadPullRequests.MergeQueueAsync(connection, null, null, CancellationToken.None),
        "all active" => LoadPullRequests.AllActiveAsync(connection, CancellationToken.None),
        "reviewing" => LoadPullRequests.ReviewingAsync(connection, CancellationToken.None),
        _ => LoadPullRequests.CreatedByMeAsync(connection, CancellationToken.None),
    };

    private static bool IsActiveList(string uri) =>
        uri.Contains("/_apis/git/pullrequests?", StringComparison.OrdinalIgnoreCase) && uri.Contains("searchCriteria.status=active", StringComparison.OrdinalIgnoreCase);

    // A full page of a hundred invented pull requests, other ones on each page.
    private static string Page(string uri)
    {
        var from = uri.Contains("skip=200", StringComparison.Ordinal) ? 90200 : uri.Contains("skip=100", StringComparison.Ordinal) ? 90100 : 90000;
        return $$"""{ "count": 100, "value": [{{string.Join(",", Enumerable.Range(from, 100).Select(id => $$"""{ "pullRequestId": {{id}}, "status": "active" }"""))}}] }""";
    }

    private static List<int> Ids(PostedStatuses posted) => [.. posted.All.Select(p => p.PullRequest)];

    private static GitPullRequestStatus Status(int id, string text, string name = "position") =>
        new(id, GitStatusState.Pending, text, new("release-train", name), null, null);
}
