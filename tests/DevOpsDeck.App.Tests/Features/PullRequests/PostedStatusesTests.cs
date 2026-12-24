using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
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

    private static GitPullRequestStatus Status(int id, string text, string name = "position") =>
        new(id, GitStatusState.Pending, text, new("release-train", name), null, null);
}
