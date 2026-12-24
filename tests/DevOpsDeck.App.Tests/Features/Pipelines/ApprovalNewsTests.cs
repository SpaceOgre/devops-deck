using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>When what is new is read for the approval selected, and what is said when it is not.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ApprovalNewsTests
{
    [Test]
    public async Task It_is_read_only_after_the_selection_has_rested_a_second()
    {
        using var fixtures = new DefaultFixtures();
        var contents = new Contents();
        using var news = new ApprovalNews(fixtures.Connection, contents, fixtures.Time, new AppVisibility());

        // Walking through three approvals: only the one it stops at is read, and only once.
        news.Follow(SampleApproval.Between("v1.0.0", "v1.1.0") with { Id = Guid.NewGuid() });
        fixtures.Time.Advance(TimeSpan.FromMilliseconds(600));
        news.Follow(SampleApproval.Between("v1.0.0", "v1.2.0") with { Id = Guid.NewGuid() });
        fixtures.Time.Advance(TimeSpan.FromMilliseconds(600));
        var last = SampleApproval.Between("v1.0.0", "v1.3.0") with { Id = Guid.NewGuid() };
        news.Follow(last);
        fixtures.Time.Advance(TimeSpan.FromMilliseconds(999));
        await Assert.That(contents.Read).IsEmpty();
        await Assert.That(news.Line).IsEqualTo("Reading what is new…");

        fixtures.Time.Advance(TimeSpan.FromMilliseconds(1));
        await news.Load.Loaded;
        news.Follow(last with { TimeoutMinutes = 5 });
        fixtures.Time.Advance(TimeSpan.FromMinutes(5));
        await news.Load.Loaded;
        await Assert.That(contents.Read).IsEquivalentTo(["v1.0.0 v1.3.0"]);
        await Assert.That(news.Line).IsNull();
        await Assert.That(news.Blocks.Single().Title).IsEqualTo("3 commits are new, linked to no work item");
    }

    [Test]
    public async Task Nothing_is_read_while_it_cannot_be_seen_or_the_area_is_refused()
    {
        using var fixtures = new DefaultFixtures();
        var contents = new Contents();
        var visibility = new AppVisibility { IsWindowVisible = false };
        using var news = new ApprovalNews(fixtures.Connection, contents, fixtures.Time, visibility) { IsShown = false };
        news.Follow(SampleApproval.Between("v1.0.0", "v1.1.0"));
        await news.WhenReadAsync();
        news.IsShown = true;
        await news.WhenReadAsync();
        await Assert.That(contents.Read).IsEmpty();

        contents.Refused = true;
        visibility.IsWindowVisible = true;
        await news.WhenReadAsync();
        await Assert.That(contents.Read).IsEmpty();
        await Assert.That(news.ReadAgain(0)).IsFalse();
        await Assert.That(news.Line!).Contains("refused to show the repositories");

        contents.Refused = false;
        news.IsShown = true;
        await news.WhenReadAsync();
        await Assert.That(contents.Read.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Leaving_or_hiding_the_window_within_the_rest_sends_nothing_and_the_rest_starts_anew()
    {
        using var fixtures = new DefaultFixtures();
        var contents = new Contents();
        var visibility = new AppVisibility();
        using var news = new ApprovalNews(fixtures.Connection, contents, fixtures.Time, visibility);
        news.Follow(SampleApproval.Between("v1.0.0", "v1.1.0"));
        foreach (var show in new Action<bool>[] { shown => news.IsShown = shown, shown => visibility.IsWindowVisible = shown })
        {
            fixtures.Time.Advance(TimeSpan.FromMilliseconds(600));
            show(false);
            fixtures.Time.Advance(TimeSpan.FromMinutes(5));
            await news.WhenReadAsync();
            await Assert.That(contents.Read).IsEmpty();
            show(true);
        }

        fixtures.Time.Advance(TimeSpan.FromMilliseconds(999));
        await Assert.That(contents.Read).IsEmpty();
        fixtures.Time.Advance(TimeSpan.FromMilliseconds(1));
        await news.Load.Loaded;
        await Assert.That(contents.Read.Count).IsEqualTo(1);

        // Once read, hiding and showing reads nothing more.
        news.IsShown = false;
        news.IsShown = true;
        fixtures.Time.Advance(TimeSpan.FromMinutes(5));
        await news.Load.Loaded;
        await Assert.That(contents.Read.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Work_items_that_were_left_out_of_the_answer_are_counted_and_never_called_unlinked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var all = await ReadAsync(_ => true);
        await Assert.That((all.Problem, all.Items.Count)).IsEqualTo((null, 7));
        var hidden = all.Items.Take(2).Select(i => i.Id).ToList();

        var some = await ReadAsync(id => !hidden.Contains(id));
        await Assert.That(some.Items.Count).IsEqualTo(5);
        await Assert.That(some.Problem).IsEqualTo("2 more work items of these commits could not be read: deleted, or not shown to you.");
        await Assert.That(new ApprovalNewsBlock(some, false).Title).IsEqualTo("5 work items and 10 commits are new");
        await Assert.That(new ApprovalNewsBlock(some, false).Problem).IsEqualTo(some.Problem);

        var none = await ReadAsync(_ => false);
        await Assert.That(none.Problem).IsEqualTo("7 work items of these commits could not be read: deleted, or not shown to you.");
        await Assert.That(new ApprovalNewsBlock(none, false).Title).IsEqualTo("10 commits are new");

        Task<ApprovalContents> ReadAsync(Func<int, bool> isReadable)
        {
            fixtures.Capture.MapBody = (uri, body) =>
            {
                if (!uri.Contains("workitemsbatch", StringComparison.Ordinal))
                {
                    return body;
                }

                var root = JsonNode.Parse(body)!;
                root["value"] = new JsonArray([.. root["value"]!.AsArray().Where(i => isReadable((int)i!["id"]!)).Select(i => i!.DeepClone())]);
                return root.ToJsonString();
            };
            return test.Services.ApprovalContents.ReadAsync(fixtures.Connection, "v2.7.1", "v2.8.0", again: true, CancellationToken.None);
        }
    }

    [Test]
    public async Task What_could_not_be_read_says_so_and_never_that_nothing_is_new()
    {
        using var fixtures = new DefaultFixtures();
        var contents = new Contents { Answer = (r, c) => new ApprovalContents(r, c, null, 0, false, [], [], "The tag v1.1.0 was not found.", Read: false) };
        using var news = new ApprovalNews(fixtures.Connection, contents, fixtures.Time, new AppVisibility());
        news.Follow(SampleApproval.Between("v1.0.0", "v1.1.0"));
        await news.WhenReadAsync();
        await Assert.That(news.Blocks.Single().Title).IsEqualTo("The tag v1.1.0 was not found.");

        contents.Answer = (r, c) => new ApprovalContents(r, c, null, 1000, true, [], [], "The work items are left out.");
        await Assert.That(news.ReadAgain(long.MaxValue)).IsTrue();
        await news.WhenReadAsync();
        await Assert.That(news.Blocks.Single().Title).IsEqualTo("At least 1000 commits are new");
        await Assert.That(news.Blocks.Single().Problem).IsEqualTo("The work items are left out.");

        contents.Answer = (_, _) => throw new AzureDevOps.AdoApiException(AzureDevOps.AdoErrorKind.Network, "No answer.");
        await Assert.That(news.ReadAgain(long.MaxValue)).IsTrue();
        await news.WhenReadAsync();
        await Assert.That(news.Line).IsEqualTo("What is new could not be read: No answer.");
    }

    private sealed class Contents : IApprovalContents
    {
        public List<string> Read { get; } = [];

        public bool Refused { get; set; }

        public bool IsLeftOut(ActiveConnection connection) => Refused;

        public Func<string, string, ApprovalContents> Answer { get; set; } = (r, c) => new ApprovalContents(r, c, null, 3, false, [], []);

        public bool IsKept(ActiveConnection connection, string running, string coming) => false;

        public Task<ApprovalContents> ReadAsync(ActiveConnection connection, string running, string coming, bool again, CancellationToken cancellationToken)
        {
            Read.Add($"{running} {coming}");
            return Task.FromResult(Answer(running, coming));
        }
    }
}
