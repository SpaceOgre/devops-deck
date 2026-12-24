using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using Microsoft.Extensions.Time.Testing;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Sync;

/// <summary>The lists of several projects of one organisation: how often each is read, and in whose turn.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectPaceTests
{
    private static readonly SyncSourceOptions _options = new("items", TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));

    [Test]
    [Arguments("E", 60)]
    [Arguments("EE", 90)]
    [Arguments("EEE", 120)]
    [Arguments("ENN", 60)]
    public async Task A_project_followed_whole_is_read_less_often_the_more_there_are(string others, int seconds)
    {
        using var org = new Organisation(others);

        await Assert.That(org.Others[0].Pace.Interval(TimeSpan.FromSeconds(30))).IsEqualTo(TimeSpan.FromSeconds(seconds));
        await Assert.That(org.Others[0].Pace.Interval(TimeSpan.FromMinutes(1))).IsEqualTo(ProjectPace.Longest);
        // Never sooner than when it is shown for itself.
        await Assert.That(org.Others[0].Pace.Interval(TimeSpan.FromMinutes(3))).IsEqualTo(TimeSpan.FromMinutes(3));
    }

    [Test]
    public async Task A_project_of_which_only_what_needs_me_is_shown_is_read_every_two_minutes()
    {
        using var org = new Organisation("N");

        await Assert.That(org.Others[0].Pace.Interval(TimeSpan.FromSeconds(30))).IsEqualTo(TimeSpan.FromMinutes(2));
    }

    [Test]
    public async Task A_list_shown_beside_goes_back_to_its_own_interval_when_shown_for_itself()
    {
        using var org = new Organisation("E");
        var source = org.Source(org.Others[0], _ => { });
        source.IsPageVisible = true;
        source.IsBeside = true;
        source.Start();
        var park = await source.ParkedAsync();
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromSeconds(60));

        source.IsBeside = false;
        park = await source.ParkedAsync(park.Number);

        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    [Test]
    public async Task Only_two_lists_beside_are_read_at_once_and_the_first_projects_wait_for_none()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var held = new TaskCompletionSource();
        var beside = org.Others.Select((p, at) => org.Source(p, _ => reading.Add($"other {at + 1}"), held.Task)).ToList();
        var first = org.Source(org.First, _ => reading.Add("first"), held.Task);
        foreach (var source in beside)
        {
            source.IsPageVisible = true;
            source.IsBeside = true;
            source.Start();
        }

        first.IsPageVisible = true;
        first.Start();
        await Wait.UntilAsync(() => reading.Contains("first"), "the first project's list to be read");
        await Assert.That(reading).IsEquivalentTo(["other 1", "other 2", "first"]);

        held.SetResult();
        await org.Sync.WhenSettledAsync();
        await Assert.That(reading).Contains("other 3");
    }

    [Test]
    public async Task What_is_asked_for_goes_at_once_and_a_stopped_list_gives_up_its_place()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var held = new TaskCompletionSource();
        var all = org.Others.Select((p, at) => org.Source(p, _ => reading.Add($"other {at + 1}"), held.Task)).ToList();
        var stopped = org.Source(org.Others[2], _ => reading.Add("stopped"), held.Task);
        foreach (var source in all.Append(stopped))
        {
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        await Wait.UntilAsync(() => reading.Count == 2, "both turns to be taken");
        await stopped.StopAsync();
        all[2].RefreshNow();
        await Wait.UntilAsync(() => reading.Contains("other 3"), "the list that was asked for");

        held.SetResult();
        await org.Sync.WhenSettledAsync();
        await Assert.That(reading).DoesNotContain("stopped");
        await Assert.That(org.First.Session.Turns.CurrentCount).IsEqualTo(ProjectPace.ListsAtOnce);
    }

    [Test]
    public async Task What_another_projects_read_was_told_of_the_rate_limit_holds_a_list_beside_before_its_next_read()
    {
        using var org = new Organisation("E");
        var reads = 0;
        var source = org.Source(org.Others[0], _ => reads++);
        source.IsBeside = true;
        source.IsPageVisible = true;
        source.Start();
        var park = await source.ParkedAsync();

        var now = org.Time.GetUtcNow();
        org.RateLimit = new AdoRateLimitStatus("Core", 200, 10, now.AddMinutes(4), null, now);
        org.Time.Advance(TimeSpan.FromSeconds(60));
        park = await source.ParkedAsync(park.Number);

        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromMinutes(3));
    }

    [Test]
    public async Task A_list_stopped_while_a_test_waits_for_all_to_settle_does_not_keep_it_waiting()
    {
        using var org = new Organisation("");
        var source = org.Source(org.First, _ => { }, new TaskCompletionSource().Task);
        source.Start();
        await Wait.UntilAsync(() => source.IsRefreshing, "the read to start");

        // Off this thread, so that whoever waits goes on inside the stop, before the engine has let go of the list.
        var stopped = Task.Run(async () =>
        {
            var settled = org.Sync.WhenSettledAsync();
            source.Dispose();
            await settled;
        });

        await Wait.UntilAsync(() => stopped.IsCompleted, "the wait for all to settle to end");
        await stopped;
    }

    [Test]
    public async Task A_list_that_waited_for_its_turn_waits_on_when_the_reads_before_it_were_told_to()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var held = new TaskCompletionSource();
        var all = org.Others.Select((p, at) => org.Source(p, _ => reading.Add($"other {at + 1}"), held.Task)).ToList();
        foreach (var source in all)
        {
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        await Wait.UntilAsync(() => reading.Count == 2, "both turns to be taken");
        var now = org.Time.GetUtcNow();
        org.RateLimit = new AdoRateLimitStatus("Core", 200, 0, null, TimeSpan.FromMinutes(1), now);
        held.SetResult();
        await org.Sync.WhenSettledAsync();

        await Assert.That(reading).IsEquivalentTo(["other 1", "other 2"]);
        org.Time.Advance(TimeSpan.FromMinutes(1));
        await Wait.UntilAsync(() => reading.Contains("other 3"), "the one that waited");
    }

    [Test]
    public async Task The_first_read_of_a_list_no_page_shows_takes_no_turn()
    {
        using var org = new Organisation("EEE");
        var held = new TaskCompletionSource();
        foreach (var project in org.Others.Take(2))
        {
            var source = org.Source(project, _ => { }, held.Task);
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        var asked = org.Source(org.Others[2], _ => { });
        asked.Start();

        await Wait.UntilAsync(() => asked.FirstLoad.IsCompleted, "the list that no page shows");
        await Assert.That(asked.HasRefreshed).IsTrue();
        held.SetResult();
    }

    [Test]
    public async Task Lists_that_wait_for_their_first_turn_still_wait_for_it_when_the_page_is_left()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var held = new TaskCompletionSource();
        var all = Enumerable.Range(0, 6).Select(at => org.Source(org.Others[at % 3], _ => reading.Add($"list {at + 1}"), held.Task)).ToList();
        foreach (var source in all)
        {
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        await Wait.UntilAsync(() => reading.Count == 2, "both turns to be taken");
        foreach (var source in all)
        {
            source.IsBeside = false;
            source.IsPageVisible = false;
        }

        // Somebody asks for one of them: once it is read, the others have gone round too.
        all[5].RefreshNow();
        await Wait.UntilAsync(() => reading.Contains("list 6"), "the list that was asked for");
        await Wait.UntilAsync(() => org.First.Session.Turns.CurrentCount == 0, "the turns to be taken still");
        await Assert.That(reading).IsEquivalentTo(["list 1", "list 2", "list 6"]);

        held.SetResult();
        await org.Sync.WhenSettledAsync();
        await Assert.That(reading.Distinct()).Count().IsEqualTo(6);
        await Assert.That(org.First.Session.Turns.CurrentCount).IsEqualTo(ProjectPace.ListsAtOnce);
    }

    [Test]
    public async Task A_list_put_in_front_while_it_waits_for_a_turn_is_read_at_once()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var held = new TaskCompletionSource();
        var all = org.Others.Select((p, at) => org.Source(p, _ => reading.Add($"other {at + 1}"), held.Task)).ToList();
        foreach (var source in all)
        {
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        await Wait.UntilAsync(() => reading.Count == 2, "both turns to be taken");
        all[2].IsBeside = false;
        await Wait.UntilAsync(() => reading.Contains("other 3"), "the list put in front");

        held.SetResult();
        await org.Sync.WhenSettledAsync();
        await Assert.That(reading).Count().IsEqualTo(3);
        await Assert.That(org.First.Session.Turns.CurrentCount).IsEqualTo(ProjectPace.ListsAtOnce);
    }

    [Test]
    public async Task A_read_that_fails_gives_its_turn_back()
    {
        using var org = new Organisation("EEE");
        var reading = new List<string>();
        var failed = Task.FromException(new AdoApiException(AdoErrorKind.Server, "It failed."));
        var all = org.Others.Select((p, at) => org.Source(p, _ => reading.Add($"other {at + 1}"), failed)).ToList();
        foreach (var source in all)
        {
            source.IsBeside = true;
            source.IsPageVisible = true;
            source.Start();
        }

        await org.Sync.WhenSettledAsync();

        await Assert.That(reading).IsEquivalentTo(["other 1", "other 2", "other 3"]);
        await Assert.That(all.All(s => s.LastError is not null)).IsTrue();
        await Assert.That(org.First.Session.Turns.CurrentCount).IsEqualTo(ProjectPace.ListsAtOnce);
    }

    /// <summary>A first project and others ("E" followed whole, "N" only what needs me) on one session, without a network.</summary>
    private sealed class Organisation : IDisposable
    {
        private readonly HttpClient _http = new();
        private readonly SqliteSnapshotStore _store = SqliteSnapshotStore.InMemory();
        private readonly List<IDisposable> _sources = [];
        private int _made;

        public Organisation(string others)
        {
            var session = new OrganisationSession(new AdoHttp(_http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential("invented")));
            First = new ActiveConnection(session, "First", Guid.NewGuid(), "Team", Guid.NewGuid());
            Others = [.. others.Select((c, at) => new ActiveConnection(session, $"Other {at + 1}", Guid.NewGuid(), "Team", Guid.NewGuid())
            {
                IsFirst = false,
                Follow = c == 'E' ? ProjectFollow.Everything : ProjectFollow.WhatNeedsMe,
            })];
            session.Projects = [First, .. Others];
            Sync = new SyncEngine(_store, Time, new AppVisibility());
        }

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

        public SyncEngine Sync { get; }

        public ActiveConnection First { get; }

        public IReadOnlyList<ActiveConnection> Others { get; }

        public AdoRateLimitStatus? RateLimit { get; set; }

        public SyncSource<ItemList> Source(ActiveConnection project, Action<CancellationToken> onRead, Task? until = null)
        {
            var source = Sync.Create(
                _options with { Key = $"items/{++_made}" },
                project.CacheKey,
                SyncTestJsonContext.Default.ItemList,
                async ct =>
                {
                    onRead(ct);
                    await (until ?? Task.CompletedTask).WaitAsync(ct);
                    return new ItemList([]);
                },
                () => RateLimit,
                pace: project.Pace);
            _sources.Add(source);
            return source;
        }

        public void Dispose()
        {
            _sources.ForEach(s => s.Dispose());
            _store.Dispose();
            _http.Dispose();
        }
    }
}
