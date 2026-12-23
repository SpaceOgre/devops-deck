using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class CommitAncestryTests
{
    [Test]
    public async Task A_commit_is_contained_when_the_merge_base_is_that_commit()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var tag = data.Tags.ToDictionary(t => t.Name, t => t.CommitId);
        var ancestry = new CommitAncestry(fixtures.Connection);
        var before = fixtures.Requests.Count;

        // The merge base comes back in upper case for v2.7.0: compared ignoring case.
        await Assert.That(await ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.7.0"])).IsTrue();
        await Assert.That(await ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.7.1"])).IsFalse();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(2);
        await Assert.That(fixtures.Requests[^1]).Contains($"baseVersion={tag["v2.7.1"]}&baseVersionType=commit&targetVersion={tag["v2.8.0"]}");
    }

    [Test]
    public async Task Answers_are_kept_for_the_run_and_a_commit_contains_itself_without_a_request()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var tag = data.Tags.ToDictionary(t => t.Name, t => t.CommitId);
        var ancestry = new CommitAncestry(fixtures.Connection);
        var before = fixtures.Requests.Count;

        await Assert.That(await ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.8.0"].ToUpperInvariant())).IsTrue();
        await ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.7.0"]);
        await ancestry.ContainsAsync(tag["v2.8.0"].ToUpperInvariant(), tag["v2.7.0"]);

        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
        await Assert.That(ancestry.Requests).IsEqualTo(1);
        await Assert.That(ancestry.IsKnown(tag["v2.8.0"], tag["v2.7.0"])).IsTrue();
        await Assert.That(ancestry.IsKnown(tag["v2.8.0"], tag["v2.7.1"])).IsFalse();
    }

    [Test]
    public async Task One_that_stops_waiting_does_not_end_the_answer_for_another()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var tag = data.Tags.ToDictionary(t => t.Name, t => t.CommitId);
        var ancestry = new CommitAncestry(fixtures.Connection);
        var before = fixtures.Requests.Count;
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = _ => held.Task;
        using var left = new CancellationTokenSource();

        var first = ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.7.0"], left.Token);
        var second = ancestry.ContainsAsync(tag["v2.8.0"], tag["v2.7.0"]);
        await left.CancelAsync();
        held.SetResult();

        await Assert.That(async () => await first).Throws<OperationCanceledException>();
        await Assert.That(await second).IsTrue();
        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1);
    }

    [Test]
    public async Task A_failed_answer_is_not_kept()
    {
        using var fixtures = new DefaultFixtures();
        var ancestry = new CommitAncestry(fixtures.Connection);
        var (a, b) = (Sample.Id("a"), Sample.Id("b"));

        // No fixture answers this pair: the request fails, and asking again asks again.
        await Assert.That(() => ancestry.ContainsAsync(a, b)).Throws<DevOpsDeck.AzureDevOps.AdoApiException>();
        await Assert.That(() => ancestry.ContainsAsync(a, b)).Throws<DevOpsDeck.AzureDevOps.AdoApiException>();

        await Assert.That(fixtures.Requests.Count).IsEqualTo(2);
        await Assert.That(ancestry.IsKnown(a, b)).IsFalse();
    }

    [Test]
    public async Task Commits_must_be_sha1s()
    {
        using var fixtures = new DefaultFixtures();

        await Assert.That(() => new CommitAncestry(fixtures.Connection).ContainsAsync("main", Sample.Id("b"))).Throws<ArgumentException>();
    }
}
