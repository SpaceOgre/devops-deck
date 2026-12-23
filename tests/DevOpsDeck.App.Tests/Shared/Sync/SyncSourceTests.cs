using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Sync;

/// <summary>
/// The source's loop on a fake clock. No test sleeps or polls: each waits for the loop to say where it waits
/// (<see cref="SyncSource{T}.ParkedAsync"/>), whose timer then exists, so advancing the clock is deterministic. The
/// harness stops every source before it disposes the store, so no refresh is still writing when the store closes.
/// </summary>
public class SyncSourceTests
{
    private static readonly SyncSourceOptions _options = new("items", TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));

    [Test]
    public async Task Shows_the_cached_snapshot_then_the_fresh_value()
    {
        await using var harness = new Harness();
        var cachedAt = harness.Time.GetUtcNow().AddHours(-1);
        await harness.Store.SetAsync("org", "items", List("cached"), cachedAt, SyncTestJsonContext.Default.ItemList);
        var fetching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<string>();
        var source = harness.Create(async _ =>
        {
            fetching.SetResult();
            await release.Task;
            return List("fresh");
        });
        source.ValueChanged += (_, v) => seen.Add(v.Items[0].Title);

        source.Start();
        await Within(fetching.Task);

        // The cached value is shown before the fetch starts, and the fetch runs while IsRefreshing is set.
        await Assert.That(seen).IsEquivalentTo(["cached"]);
        await Assert.That(source.LastUpdated).IsEqualTo(cachedAt);
        await Assert.That(source.IsRefreshing).IsTrue();

        release.SetResult();
        await Within(source.FirstLoad);

        await Assert.That(source.IsRefreshing).IsFalse();
        await Assert.That(seen).IsEquivalentTo(["cached", "fresh"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(source.LastUpdated).IsEqualTo(harness.Time.GetUtcNow());
        var stored = await harness.Store.GetAsync("org", "items", SyncTestJsonContext.Default.ItemList);
        await Assert.That(stored!.Value.Items[0].Title).IsEqualTo("fresh");
    }

    [Test]
    public async Task A_cached_snapshot_that_no_longer_reads_is_dropped_and_fetched_again()
    {
        await using var harness = new Harness();
        await harness.Store.SetAsync("org", "items", new ItemsAsText("written by an older version"), harness.Time.GetUtcNow().AddHours(-1), SyncTestJsonContext.Default.ItemsAsText);
        var seen = new List<string>();
        var source = harness.Create(_ => Task.FromResult(List("fresh")));
        source.ValueChanged += (_, v) => seen.Add(v.Items[0].Title);

        source.Start();
        await Within(source.FirstLoad);

        await Assert.That(seen).IsEquivalentTo(["fresh"]);
        await Assert.That(source.LastUpdated).IsEqualTo(harness.Time.GetUtcNow());
        var stored = await harness.Store.GetAsync("org", "items", SyncTestJsonContext.Default.ItemList);
        await Assert.That(stored!.Value.Items[0].Title).IsEqualTo("fresh");
    }

    [Test]
    public async Task Polls_on_the_interval_of_its_visibility()
    {
        await using var harness = new Harness();
        var calls = 0;
        var source = harness.Create(_ => Task.FromResult(List($"v{Interlocked.Increment(ref calls)}")));
        source.IsPageVisible = true;

        source.Start();
        var park = await Parked(source);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromSeconds(30));

        harness.Time.Advance(TimeSpan.FromSeconds(30));
        park = await Parked(source, park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(2);

        // Hidden page: the loop wakes, sets the background interval from the last refresh, and 30 s do nothing.
        source.IsPageVisible = false;
        park = await Parked(source, park);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromMinutes(5));
        harness.Time.Advance(TimeSpan.FromSeconds(30));
        await Assert.That(source.CurrentPark).IsEqualTo(park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(2);

        harness.Time.Advance(TimeSpan.FromMinutes(4.5));
        await Parked(source, park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(3);
    }

    [Test]
    public async Task Pauses_while_hidden_and_catches_up_when_shown()
    {
        await using var harness = new Harness();
        var calls = 0;
        var source = harness.Create(_ => Task.FromResult(List($"v{Interlocked.Increment(ref calls)}")));
        source.IsPageVisible = true;
        source.Start();
        var park = await Parked(source);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);

        // Hidden window: paused with no timer at all, so no amount of time refreshes it.
        harness.Visibility.IsWindowVisible = false;
        park = await Parked(source, park);
        await Assert.That(park.Wait).IsNull();
        harness.Time.Advance(TimeSpan.FromMinutes(10));
        await Assert.That(source.CurrentPark).IsEqualTo(park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);

        // Shown again: overdue, so it refreshes at once and waits a visible interval.
        harness.Visibility.IsWindowVisible = true;
        park = await Parked(source, park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(2);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    [Test]
    public async Task A_failed_refresh_keeps_the_value_and_reports_a_safe_message()
    {
        await using var harness = new Harness();
        var fail = false;
        var source = harness.Create(_ => Volatile.Read(ref fail)
            ? throw new AdoApiException(AdoErrorKind.Network, "Azure DevOps could not be reached.")
            : Task.FromResult(List("good")));
        source.Start();
        var park = await Parked(source);
        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("good");

        Volatile.Write(ref fail, true);
        source.RefreshNow();
        park = await Parked(source, park);

        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("good");
        await Assert.That(source.LastError).IsEqualTo("Azure DevOps could not be reached.");

        Volatile.Write(ref fail, false);
        source.RefreshNow();
        await Parked(source, park);
        await Assert.That(source.LastError).IsNull();
    }

    [Test]
    public async Task An_unexpected_exception_shows_no_details()
    {
        await using var harness = new Harness();
        var source = harness.Create(_ => throw new InvalidOperationException("secret detail"));

        source.Start();
        await Within(source.FirstLoad);

        await Assert.That(source.LastError).IsEqualTo("Refreshing failed unexpectedly (InvalidOperationException).");
    }

    [Test]
    public async Task Waits_for_retry_after_when_rate_limited()
    {
        await using var harness = new Harness();
        var calls = 0;
        var source = harness.Create(
            _ =>
            {
                Interlocked.Increment(ref calls);
                throw new AdoApiException(AdoErrorKind.RateLimited, "Slow down.", retryAfter: TimeSpan.FromMinutes(2));
            });
        source.IsPageVisible = true;
        source.Start();
        var park = await Parked(source);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromMinutes(2));

        // A manual refresh 90 s in still waits for the rest of the Retry-After.
        harness.Time.Advance(TimeSpan.FromSeconds(90));
        source.RefreshNow();
        park = await Parked(source, park);
        await Assert.That(park.Wait).IsEqualTo(TimeSpan.FromSeconds(30));
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);

        harness.Time.Advance(TimeSpan.FromSeconds(30));
        await Parked(source, park);
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(2);
    }

    [Test]
    public async Task Dispose_stops_polling()
    {
        await using var harness = new Harness();
        var calls = 0;
        var source = harness.Create(_ => Task.FromResult(List($"v{Interlocked.Increment(ref calls)}")));
        source.Start();
        await Parked(source);

        source.Dispose();
        await Within(source.StopAsync());
        harness.Time.Advance(TimeSpan.FromHours(1));

        await Assert.That(source.CurrentPark).IsNull();
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);
    }

    // A refresh already running may have read before the ask: the ask waits for the one after it. Two asks before that one
    // starts (the page's F5 and a tab's on an item the page's list holds) are answered by one fetch.
    [Test]
    public async Task Refresh_now_async_waits_for_the_next_refresh_and_two_asks_share_it()
    {
        await using var harness = new Harness();
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = harness.Create(async token =>
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 2)
            {
                await gate.Task.WaitAsync(token);
            }

            return List($"v{call}");
        });
        source.Start();
        var park = await Parked(source);

        source.RefreshNow();
        await Wait.UntilAsync(() => Volatile.Read(ref calls) >= 2);

        var page = source.RefreshNowAsync();
        var tab = source.RefreshNowAsync();
        gate.SetResult();
        await Assert.That(await Within(page)).IsTrue();
        await Assert.That(await Within(tab)).IsTrue();

        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(3);
        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("v3");
        await Parked(source, park);
    }

    [Test]
    public async Task Refresh_now_async_answers_false_for_a_failed_refresh_and_a_stopped_source()
    {
        await using var harness = new Harness();
        var fail = false;
        var source = harness.Create(_ => Volatile.Read(ref fail)
            ? throw new AdoApiException(AdoErrorKind.Network, "Azure DevOps could not be reached.")
            : Task.FromResult(List("good")));
        source.Start();
        await Parked(source);

        Volatile.Write(ref fail, true);
        await Assert.That(await Within(source.RefreshNowAsync())).IsFalse();

        await Within(source.StopAsync());
        await Assert.That(await Within(source.RefreshNowAsync())).IsFalse();
    }

    [Test]
    public async Task A_full_refresh_requested_during_a_hidden_read_updates_the_page_value()
    {
        await using var harness = new Harness();
        harness.Visibility.IsWindowVisible = false;
        var hiddenStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = harness.Create(_ => Task.FromResult(List("full")), async token =>
        {
            hiddenStarted.TrySetResult();
            await releaseHidden.Task.WaitAsync(token);
            return List("notifications");
        });
        source.PollsWhileHidden = true;
        source.Start();
        await Within(hiddenStarted.Task);

        var requested = source.RefreshNowAsync();
        await Assert.That(requested.IsCompleted).IsFalse();
        releaseHidden.SetResult();

        await Assert.That(await Within(requested)).IsTrue();
        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("full");
        await Parked(source);
    }

    [Test]
    public async Task Restoring_after_a_recent_full_read_resumes_the_normal_interval_and_manual_refresh_still_works()
    {
        await using var harness = new Harness();
        var fetching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var source = harness.Create(async token =>
        {
            var number = Interlocked.Increment(ref calls);
            if (number == 1)
            {
                fetching.SetResult();
                await release.Task.WaitAsync(token);
            }
            return List($"full {number}");
        }, _ => Task.FromResult(List("notifications")));
        source.IsPageVisible = true;
        source.PollsWhileHidden = true;
        source.Start();
        await Within(fetching.Task);

        // The slow read finishes while hidden. The hidden poll is due from its start time.
        harness.Visibility.IsWindowVisible = false;
        harness.Time.Advance(SyncSchedule.HiddenInterval + TimeSpan.FromSeconds(1));
        release.SetResult();
        var hidden = await Parked(source);
        await Assert.That(hidden.Wait).IsEqualTo(SyncSchedule.HiddenInterval);

        harness.Visibility.IsWindowVisible = true;
        var visible = await Parked(source, hidden);
        await Assert.That(visible.Wait).IsEqualTo(TimeSpan.FromSeconds(30));
        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("full 1");

        await Assert.That(await Within(source.RefreshNowAsync())).IsTrue();
        await Assert.That(source.Value!.Items[0].Title).IsEqualTo("full 2");
    }

    private static ItemList List(string title) => new([new Item("1", title)]);

    /// <summary>The loop's next wait after <paramref name="previous"/> (the first wait when null).</summary>
    private static Task<SyncPark> Parked(SyncSource<ItemList> source, SyncPark? previous = null) =>
        Within(source.ParkedAsync(previous?.Number ?? 0));

    /// <summary>A guard so a broken source fails the test instead of hanging it; never what a test waits for.</summary>
    private static Task Within(Task task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    private static Task<T> Within<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    [Test]
    public async Task A_handler_of_a_reads_end_that_throws_is_logged_by_type_and_the_next_poll_still_comes()
    {
        await using var harness = new Harness();
        var log = new MemoryLog();
        var engine = new SyncEngine(harness.Store, harness.Time, harness.Visibility) { Log = log };
        engine.ReadEnded += (_, _) => throw new IOException("Secret path");
        var calls = 0;
        var source = engine.Create(
            _options with { Area = AccessArea.Runs }, "org", SyncTestJsonContext.Default.ItemList, _ => Task.FromResult(List($"v{++calls}")));

        source.Start();
        await Within(source.ParkedAsync(0));
        var parked = ((ISyncSourceControl)source).NextParkAsync();
        harness.Time.Advance(TimeSpan.FromMinutes(5));
        await Within(parked);
        await source.StopAsync();

        await Assert.That(calls).IsEqualTo(2);
        await Assert.That(log.Lines.Count(l => l.Contains("What follows from reading items failed unexpectedly: IOException", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(log.ToString()).DoesNotContain("Secret path");
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly List<SyncSource<ItemList>> _sources = [];

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

        public SqliteSnapshotStore Store { get; } = SqliteSnapshotStore.InMemory();

        public AppVisibility Visibility { get; } = new();

        public SyncSource<ItemList> Create(
            Func<CancellationToken, Task<ItemList>> fetch,
            Func<CancellationToken, Task<ItemList>>? fetchWhileHidden = null)
        {
            var source = new SyncEngine(Store, Time, Visibility).Create(
                _options, "org", SyncTestJsonContext.Default.ItemList, fetch, fetchWhileHidden: fetchWhileHidden);
            _sources.Add(source);
            return source;
        }

        /// <summary>Stops every source and waits for its loop to end, then closes the store.</summary>
        public async ValueTask DisposeAsync()
        {
            await Task.WhenAll(_sources.Select(s => s.StopAsync()));
            Store.Dispose();
        }
    }
}
