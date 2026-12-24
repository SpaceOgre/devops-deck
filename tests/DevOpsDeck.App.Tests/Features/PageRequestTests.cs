using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Features.Sprints;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// What a page sends when it opens, at a poll and at F5, on the default fixtures. A poll reads what changes; F5 reads
/// everything the page shows, also what the lists share and keep (<see cref="TeamReads"/>, <see cref="ApprovalRounds"/>).
/// Test results are left out (<see cref="DefaultFixtures.IsTestsRead"/>).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PageRequestTests
{
    [Test]
    public async Task The_deployments_page_reads_the_pending_approvals_once_a_round()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        // What is new in the approval selected is read once: neither a poll nor the page's own refresh reads it again.
        await page.Approvals!.Detail.WhenReadAsync();
        await Assert.That(page.Approvals!.Detail.News.HasBlocks).IsTrue();
        await AssertSentAsync(await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, Sources()), 17, 17);

        // With "Waiting for others" open, both read the others' runs and stages too. The targets ask for one of those runs
        // (9129) by itself and the approvals for it with two more, so the targets' request is sent only when it comes first:
        // else the round has the run already, read since the refresh began. Which comes first is up to the answers, so each
        // order is made here.
        page.Approvals!.IsOthersOpen = true;
        await page.Approvals!.Lists.OthersRead;
        await page.WhenLoadedAsync();
        const string targetsRun = "buildIds=9129&";
        const string othersRuns = "buildIds=9115%2C9129%2C9132&";
        var before = Pending();

        // The runs waiting for me come before the others': held, they keep the approvals behind the targets.
        fixtures.Capture.Hold = InOrder(targetsRun, "buildIds=9130%2C9131&");
        var targetsFirst = await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, Sources());
        await AssertSentAsync(targetsFirst, 19, 19);
        await Assert.That(Pending() - before).IsEqualTo(2);

        // The targets ask for that run once they have all of their runs lists.
        fixtures.Capture.Hold = InOrder(othersRuns, "tagFilters=Prod&");
        var approvalsFirst = await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, Sources());
        await AssertSentAsync(approvalsFirst, 18, 18);
        await Assert.That(Pending() - before).IsEqualTo(4);
        foreach (var (all, fewer) in new[] { (targetsFirst.Poll, approvalsFirst.Poll), (targetsFirst.F5, approvalsFirst.F5) })
        {
            await Assert.That(Without(fewer, all)).IsEmpty();
            await Assert.That(Without(all, fewer).Single()).Contains(targetsRun);
            await Assert.That(fewer.Count(r => r.Contains(othersRuns, StringComparison.Ordinal))).IsEqualTo(1);
        }

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        int Pending() => fixtures.Requests.Count(r => r.Contains("/approvals?state=pending", StringComparison.Ordinal));
        ISyncSourceControl[] Sources() => [page.Targets.Lists!.Source, page.Approvals!.Lists.Source];
    }

    [Test]
    public async Task My_work_items_read_the_sprints_again_at_F5_and_not_after_a_write()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        var lists = WorkItemLists.Peek(test.Services.Connection.Primary!)!;
        await test.Sync.WhenSettledAsync();

        var before = fixtures.Requests.Count;
        var parked = ((ISyncSourceControl)lists.Source).NextParkAsync();
        lists.RefreshNow();
        await parked;
        await Assert.That(WorkItems()).IsEqualTo(3);

        // The iterations and the settings (2: the order and the backlog's name on the rows) too.
        before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(home.Refresh);
        await test.Sync.WhenSettledAsync();
        await Assert.That(WorkItems()).IsEqualTo(3 + 3);

        int WorkItems() => fixtures.Requests.Skip(before).Count(r => r.Contains("/wit/", StringComparison.Ordinal) || r.Contains("/work/", StringComparison.Ordinal));
    }

    [Test]
    public async Task The_sprints_page_reads_the_sprints_areas_and_settings_once_and_again_at_F5()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenAsync(test);
        var team = TeamWorkItemLists.Peek(test.Services.Connection.Primary!)!.Source;
        await Assert.That(Sent(fixtures, 0)).IsEqualTo(18);
        await AssertSentAsync(await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, team), 3, 7);

        // The Backlog view: its stories, children and parents (7) and the selected story's comments.
        var before = fixtures.Requests.Count;
        _ = page.StartAction("view:backlog");
        await page.WhenLoadedAsync();
        await Assert.That(Sent(fixtures, before)).IsEqualTo(8);
        await AssertSentAsync(await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, page.Backlog.Lists!.Source), 5, 9);

        // New user story: the sprints, areas and settings (2) now, the type's fields and the parents (2).
        before = fixtures.Requests.Count;
        var creating = page.Backlog.CreateStory();
        await page.Backlog.StoryPrepared;
        await Assert.That(Sent(fixtures, before)).IsEqualTo(7);
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/_apis/work/", StringComparison.Ordinal))).IsEqualTo(4);
        test.Services.Actions.Cancel();
        await creating;
    }

    [Test]
    public async Task The_plans_review_reads_everything_it_compares_with_now()
    {
        await using var plan = await PlanViewTests.Plan.OpenAsync();
        plan.Tick(4165);
        plan.Board.MoveAcross();
        var before = plan.Fixtures.Requests.Count;

        var review = plan.Board.ReviewAsync();
        await plan.Board.WhenLoadedAsync();

        await Assert.That(plan.Fixtures.Requests.Skip(before).Count(r => r.Contains("/_apis/work/", StringComparison.Ordinal))).IsEqualTo(4);
        await Assert.That(Sent(plan.Fixtures, before)).IsEqualTo(9);
        plan.Actions.Cancel();
        await review;
    }

    [Test]
    public async Task The_releases_page_reads_the_sprints_again_at_F5()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        await AssertSentAsync(
            await PollAndF5Async(fixtures, test, page.Refresh, page.WhenLoadedAsync, page.Board.Lists!.Source, page.Board.TargetLists!.Source), 15, 16);
    }

    [Test]
    public async Task F5_on_releases_looks_for_a_repository_that_was_not_found_and_not_for_a_known_one()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("/git/repositories?", StringComparison.Ordinal)
            ? text.Replace("\"orders-api\"", "\"orders-old\"", StringComparison.Ordinal)
            : text;
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Lists!.Value!.RepositoryId).IsNull();
        fixtures.Capture.MapBody = null;
        var before = Reads();

        await test.Sync.RefreshedAsync(page.Refresh);
        await Assert.That(page.Board.Lists!.Value!.RepositoryId).IsNotNull();
        await Assert.That(Reads()).IsEqualTo(before + 1);

        await test.Sync.RefreshedAsync(page.Refresh);
        await Assert.That(Reads()).IsEqualTo(before + 1);

        int Reads() => fixtures.Requests.Count(r => r.Contains("/git/repositories?", StringComparison.Ordinal));
    }

    private static int Sent(DefaultFixtures fixtures, int from) => SentSince(fixtures, from).Count;

    private static IReadOnlyList<string> SentSince(DefaultFixtures fixtures, int from) =>
        [.. fixtures.Requests.Skip(from).Where(r => !DefaultFixtures.IsTestsRead(r))];

    /// <summary>Checks how many requests a poll and F5 sent; a failure names those only one of them sent, then all of both.</summary>
    private static async Task AssertSentAsync((IReadOnlyList<string> Poll, IReadOnlyList<string> F5) sent, int poll, int f5) =>
        await Assert.That((sent.Poll.Count, sent.F5.Count)).IsEqualTo((poll, f5)).Because(string.Join(
            Environment.NewLine,
            [
                "of what was sent:",
                "Only the poll:", .. Without(sent.Poll, sent.F5),
                "Only F5:", .. Without(sent.F5, sent.Poll),
                "The poll:", .. sent.Poll.Order(StringComparer.Ordinal),
                "F5:", .. sent.F5.Order(StringComparer.Ordinal),
            ]));

    /// <summary><paramref name="requests"/> without <paramref name="others"/>, each taken away as often as it was sent.</summary>
    private static List<string> Without(IReadOnlyList<string> requests, IReadOnlyList<string> others)
    {
        var left = requests.ToList();
        foreach (var other in others)
        {
            left.Remove(other);
        }

        return left;
    }

    /// <summary>
    /// For <see cref="CapturingHandler.Hold"/>: each request whose address contains <paramref name="then"/> waits until one
    /// with <paramref name="first"/> was sent (one each a refresh).
    /// </summary>
    private static Func<string, Task> InOrder(string first, string then)
    {
        var sent = new SemaphoreSlim(0);
        return async uri =>
        {
            if (uri.Contains(first, StringComparison.Ordinal))
            {
                sent.Release();
            }
            else if (uri.Contains(then, StringComparison.Ordinal) && !await sent.WaitAsync(Wait.Limit))
            {
                throw new TimeoutException($"{then} waited for {first}, which was not sent.");
            }
        };
    }

    private static async Task<(IReadOnlyList<string> Poll, IReadOnlyList<string> F5)> PollAndF5Async(
        DefaultFixtures fixtures, TestServices test, Action refresh, Func<Task> loaded, params ISyncSourceControl[] sources)
    {
        await test.Sync.WhenSettledAsync();
        var before = fixtures.Requests.Count;
        var parks = sources.Select(s => s.NextParkAsync()).ToList();
        test.Time.Advance(TimeSpan.FromSeconds(61));
        await Task.WhenAll(parks);
        await test.Sync.WhenSettledAsync();
        await loaded();
        var poll = SentSince(fixtures, before);

        before = fixtures.Requests.Count;
        await test.Sync.RefreshedAsync(refresh);
        await test.Sync.WhenSettledAsync();
        await loaded();
        return (poll, SentSince(fixtures, before));
    }
}
