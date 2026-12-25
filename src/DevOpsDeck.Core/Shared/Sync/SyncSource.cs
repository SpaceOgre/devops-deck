using System.Text.Json.Serialization.Metadata;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// One source of data kept fresh in the background (stale-while-revalidate): it shows the cached snapshot at
/// once, then refreshes, then polls on its interval (faster while its page is shown; while the window is hidden or
/// minimised only when a notification kind needs it (<see cref="PollsWhileHidden"/>), else not at all; slower when Azure
/// DevOps rate-limits). A failed refresh keeps the old value and sets
/// <see cref="LastError"/>. Start it on the UI thread: its state changes then arrive on the UI thread.
/// </summary>
public sealed partial class SyncSource<T> : ObservableObject, ISyncSource, ISyncSourceControl
    where T : class
{
    private static readonly TimeSpan _restoreRefreshGrace = TimeSpan.FromSeconds(5);

    private readonly SyncSourceOptions _options;
    private readonly Func<CancellationToken, Task<T>> _fetch;
    private readonly Func<CancellationToken, Task<T>>? _fetchWhileHidden;
    // Null: the value is never stored.
    private readonly JsonTypeInfo<T>? _type;
    private readonly ISnapshotStore _store;
    private readonly string _connection;
    private readonly TimeProvider _time;
    private readonly AppVisibility _visibility;
    private readonly Func<AdoRateLimitStatus?> _rateLimit;
    private readonly SyncSchedule _schedule;
    private readonly Action<ISyncSourceControl>? _stopped;
    private readonly Action<ISyncSourceControl>? _asked;
    private readonly Action<SyncReadEnd>? _ended;
    private readonly ProjectPace? _pace;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _firstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _parkGate = new();
    private readonly Lock _waitGate = new();
    private List<TaskCompletionSource<bool>> _waiting = [];
    private readonly IAppLog _log;
    private Task? _loop;
    // The fetch loop owns this. Manual requests and their waiters are handed over under _waitGate.
    private bool _lastFetchWasHidden;
    private bool _wasBeside;
    private bool _fullRefreshRequested;
    private SyncPark? _park;
    private long _parkCount;
    private TaskCompletionSource<SyncPark> _nextPark = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal SyncSource(
        SyncSourceOptions options,
        string connection,
        JsonTypeInfo<T>? type,
        Func<CancellationToken, Task<T>> fetch,
        ISnapshotStore store,
        TimeProvider time,
        AppVisibility visibility,
        Func<AdoRateLimitStatus?>? rateLimit,
        Action<ISyncSourceControl>? stopped = null,
        IAppLog? log = null,
        Action<ISyncSourceControl>? asked = null,
        Func<CancellationToken, Task<T>>? fetchWhileHidden = null,
        Action<SyncReadEnd>? ended = null,
        ProjectPace? pace = null)
    {
        _log = log ?? NullAppLog.Instance;
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _type = type;
        _fetch = fetch ?? throw new ArgumentNullException(nameof(fetch));
        _fetchWhileHidden = fetchWhileHidden;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _rateLimit = rateLimit ?? (() => null);
        _schedule = new SyncSchedule(options);
        _stopped = stopped;
        _asked = asked;
        _ended = ended;
        _pace = pace;
    }

    /// <summary>Raised whenever <see cref="Value"/> is set, from the cache or a refresh; lists diff it in.</summary>
    public event EventHandler<T>? ValueChanged;

    /// <summary>
    /// Raised after a fresh read, including a notification-only read that doesn't update <see cref="Value"/>.
    /// Never raised for the cache or a failed refresh.
    /// </summary>
    public event EventHandler<T>? Refreshed;

    /// <summary>
    /// Raised, on the caller's thread, when a refresh is asked for (<see cref="RefreshNow"/>, <see cref="RefreshNowAsync"/>)
    /// and before it starts: a list then lets go of what it would otherwise take from another list's read. Never for a poll.
    /// </summary>
    public event EventHandler? RefreshAsked;

    /// <summary>The latest value, or null before the cache or the first refresh answered.</summary>
    [ObservableProperty]
    public partial T? Value { get; private set; }

    /// <summary>When <see cref="Value"/> was fetched from Azure DevOps; its oldest part when it says so (<see cref="IReadEarlier"/>).</summary>
    [ObservableProperty]
    public partial DateTimeOffset? LastUpdated { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Whether a refresh has succeeded since the source started: before that, <see cref="Value"/> is from disk.</summary>
    public bool HasRefreshed { get; private set; }

    /// <summary>Why the last refresh failed, in words safe to show, or null after a success.</summary>
    [ObservableProperty]
    public partial string? LastError { get; private set; }

    public string Key => _options.Key;

    /// <summary>The connection the source's snapshots are stored under.</summary>
    public string Connection => _connection;

    /// <summary>Whether the source's page is shown; decides between the visible and background interval.</summary>
    public bool IsPageVisible
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Wake();
            }
        }
    }

    /// <inheritdoc/>
    public bool IsBeside
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _wasBeside |= value;
                Wake();
            }
        }
    }

    /// <inheritdoc/>
    public bool IsInFront => IsPageVisible && !IsBeside;

    /// <summary>
    /// Whether a notification kind leases the source, so it keeps polling every <see cref="SyncSchedule.HiddenInterval"/>
    /// while the window is hidden or minimised.
    /// </summary>
    public bool PollsWhileHidden
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Wake();
            }
        }
    }

    /// <summary>
    /// For tests: where the loop waits now (its timer is set, or it is paused until woken), or null while it runs.
    /// Once a park is published its timer exists, so advancing a fake clock past <see cref="SyncPark.Wait"/> fires it.
    /// </summary>
    internal SyncPark? CurrentPark
    {
        get
        {
            lock (_parkGate)
            {
                return _park;
            }
        }
    }

    /// <summary>
    /// For tests: whether the loop waits now with nothing asked of it (no <see cref="RefreshNow"/> or visibility change it
    /// has not gone round for yet), or has ended: a source being stopped ends before the engine lets go of it, and whoever
    /// waits may go on in between.
    /// </summary>
    bool ISyncSourceControl.IsSettled
    {
        get
        {
            lock (_parkGate)
            {
                return _loop is { IsCompleted: true } || (_park is not null && !_wake.Task.IsCompleted);
            }
        }
    }

    /// <summary>For tests: completes once the loop has gone round and waits again (the park after the current one), or has ended.</summary>
    Task ISyncSourceControl.NextParkAsync()
    {
        lock (_parkGate)
        {
            return _loop is { } loop ? Task.WhenAny(_nextPark.Task, loop) : _nextPark.Task;
        }
    }

    /// <summary>
    /// For tests: completes with the first park numbered above <paramref name="after"/>: the current one if it is,
    /// else the next. Pass the number of the park last seen to wait until the loop has gone round and waits again.
    /// </summary>
    internal Task<SyncPark> ParkedAsync(long after = 0)
    {
        lock (_parkGate)
        {
            return _park is { } park && park.Number > after ? Task.FromResult(park) : _nextPark.Task;
        }
    }

    /// <summary>Completes once the first refresh has finished (or failed), so screenshots and tests can wait.</summary>
    public Task FirstLoad => _firstLoad.Task;

    /// <summary>Shows the cached snapshot and starts refreshing. Calling it again does nothing.</summary>
    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _visibility.Changed += OnVisibilityChanged;
        _loop = RunAsync(_stop.Token);
    }

    /// <summary>
    /// Until <paramref name="until"/>, a shown page's refreshes come every <paramref name="interval"/> (when that is
    /// sooner); null ends it. Hidden windows, pages not shown and the rate limit are as always.
    /// </summary>
    public void Hurry(TimeSpan interval, DateTimeOffset? until)
    {
        if (_schedule.Hurry(interval, until))
        {
            Wake();
        }
    }

    /// <summary>Refreshes as soon as the rate limit allows.</summary>
    public void RefreshNow()
    {
        RefreshAsked?.Invoke(this, EventArgs.Empty);
        _asked?.Invoke(this);
        lock (_waitGate)
        {
            _fullRefreshRequested = true;
        }
        Wake();
    }

    /// <summary>
    /// Refreshes as soon as the rate limit allows, as <see cref="RefreshNow"/> (several asks before it starts make one
    /// refresh), and completes once a refresh that started after this call has ended: true when it fetched a value (its
    /// <see cref="ValueChanged"/> raised), false when it failed or the source stopped. A refresh already in flight does not
    /// count, since it may have read before the call.
    /// </summary>
    public Task<bool> RefreshNowAsync()
    {
        RefreshAsked?.Invoke(this, EventArgs.Empty);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waitGate)
        {
            if (_stop.IsCancellationRequested)
            {
                return Task.FromResult(false);
            }

            _waiting.Add(done);
            _fullRefreshRequested = true;
        }

        _asked?.Invoke(this);
        Wake();
        return done.Task;
    }

    /// <summary>Stops refreshing. A refresh in flight is cancelled and writes nothing; see <see cref="StopAsync"/>.</summary>
    public void Dispose()
    {
        _visibility.Changed -= OnVisibilityChanged;
        if (!_stop.IsCancellationRequested)
        {
            _stop.Cancel();
        }

        List<TaskCompletionSource<bool>> waiting;
        lock (_waitGate)
        {
            waiting = TakeWaiting();
        }
        Answer(waiting, false);
        _firstLoad.TrySetResult();
        _stopped?.Invoke(this);
    }

    /// <summary>Stops refreshing and completes once the loop has ended, so no snapshot is written after it.</summary>
    public async Task StopAsync()
    {
        Dispose();
        if (_loop is { } loop)
        {
            await loop;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var cached = _type is null ? null : await _store.GetAsync(_connection, _options.Key, _type, cancellationToken);
            if (cached is not null && Value is null)
            {
                SetValue(cached.Value, cached.FetchedAt);
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                // Every wake-up reason (a manual refresh, visibility) is held in state that is read below, so a
                // wake-up already delivered can be cleared before the next wait.
                var wake = _wake;
                if (wake.Task.IsCompleted)
                {
                    var fresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    wake = Interlocked.CompareExchange(ref _wake, fresh, wake) == wake ? fresh : _wake;
                }

                var now = _time.GetUtcNow();
                if (FullRefreshRequested() ||
                    (_lastFetchWasHidden && _visibility.IsWindowVisible && IsPageVisible &&
                        (LastUpdated is not { } last || now - last >= _restoreRefreshGrace)))
                {
                    _schedule.RequestNow();
                }

                var wait = TimeUntilNext(now);
                if (wait is null)
                {
                    await ParkAsync(wake.Task.WaitAsync(cancellationToken), null);
                }
                else if (wait > TimeSpan.Zero)
                {
                    try
                    {
                        await ParkAsync(wake.Task.WaitAsync(wait.Value, _time, cancellationToken), wait);
                    }
                    catch (TimeoutException)
                    {
                        // Due: go round and refresh.
                    }
                }
                else if (_pace is { } pace && TakesTurn(pace))
                {
                    await RefreshInTurnAsync(pace.Turns, wake.Task, cancellationToken);
                }
                else
                {
                    await RefreshOnceAsync(cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Disposed.
        }
        finally
        {
            _firstLoad.TrySetResult();
        }
    }

    private TimeSpan? TimeUntilNext(DateTimeOffset now)
    {
        if (_pace is { } pace && TakesTurn(pace))
        {
            // What another project's read was told counts before this one's next, not after it.
            _schedule.RecordRateLimit(_rateLimit());
        }

        return _schedule.TimeUntilNext(
            now,
            _visibility.IsWindowVisible,
            IsPageVisible,
            PollsWhileHidden,
            !_visibility.IsWindowVisible && PollsWhileHidden && _visibility.IsBatterySaverOn,
            IsBeside ? _pace?.Interval(_options.VisibleInterval) : null);
    }

    // A poll of a project that is not in front. What someone asked for (F5, after a write) goes at once, and so does the first
    // read of a list that no page has shown beside: a dialog may be waiting for it. One that waits for its first turn when
    // its page is left keeps its place in the queue, or all of them would be read at that moment.
    private bool TakesTurn(ProjectPace pace) =>
        !FullRefreshRequested() &&
        (IsBeside || (!IsPageVisible && (_firstLoad.Task.IsCompleted ? !pace.IsFirst : _wasBeside)));

    // Woken while it waits, it goes round without having read: it may have been asked for, shown for itself or hidden.
    private async Task RefreshInTurnAsync(SemaphoreSlim turns, Task woken, CancellationToken cancellationToken)
    {
        using var stopWaiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var turn = turns.WaitAsync(stopWaiting.Token);
        var read = await Task.WhenAny(turn, woken) == turn;
        if (!read)
        {
            await stopWaiting.CancelAsync();
        }

        try
        {
            await turn;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            // The reads before it may have been told to wait: then it goes round and waits too.
            if (read && TimeUntilNext(_time.GetUtcNow()) == TimeSpan.Zero)
            {
                await RefreshOnceAsync(cancellationToken);
            }
        }
        finally
        {
            turns.Release();
        }
    }

    private async Task RefreshOnceAsync(CancellationToken cancellationToken)
    {
        List<TaskCompletionSource<bool>> waiting;
        Func<CancellationToken, Task<T>>? hidden;
        // Decide what to fetch and take only the waiters that asked before this fetch started.
        lock (_waitGate)
        {
            hidden = !_fullRefreshRequested && !_visibility.IsWindowVisible ? _fetchWhileHidden : null;
            _fullRefreshRequested = false;
            waiting = TakeWaiting();
        }
        _lastFetchWasHidden = hidden is not null;
        var started = _time.GetUtcNow();
        _schedule.RecordAttempt(started);
        if (hidden is null)
        {
            IsRefreshing = true;
        }

        var fetched = false;
        var read = false;
        AdoApiException? failure = null;
        try
        {
            var value = await (hidden ?? _fetch)(cancellationToken);

            // A fetch that ignored the token must not show or store a value after the source was stopped.
            cancellationToken.ThrowIfCancellationRequested();
            read = true;
            if (hidden is not null)
            {
                Refreshed?.Invoke(this, value);
                return;
            }

            var fetchedAt = (value as IReadEarlier)?.ReadAt ?? _time.GetUtcNow();
            HasRefreshed = true;
            SetValue(value, fetchedAt);
            LastError = null;
            fetched = true;
            Refreshed?.Invoke(this, value);
            if (_type is not null)
            {
                await _store.SetAsync(_connection, _options.Key, value, fetchedAt, _type, cancellationToken);
            }
        }
        catch (AdoApiException ex)
        {
            failure = ex;
            if (hidden is null)
            {
                LastError = ex.Message;
            }
            _log.Warning("sync", $"Refreshing {_options.Key} failed: {LogText.Failure(ex)}");
            if (ex.Kind == AdoErrorKind.RateLimited)
            {
                _schedule.RecordRateLimited(_time.GetUtcNow(), ex.RetryAfter);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not from Azure DevOps (a mapping bug, a full disk): keep the old value and say so without details
            // that could carry anything sensitive.
            if (hidden is null)
            {
                LastError = $"Refreshing failed unexpectedly ({ex.GetType().Name}).";
            }
            _log.Error("sync", $"Refreshing {_options.Key} failed unexpectedly: {ex.GetType().Name}");
        }
        finally
        {
            IsRefreshing = false;
            _schedule.RecordRateLimit(_rateLimit());
            _firstLoad.TrySetResult();
            Answer(waiting, fetched);
            if (_options.Area is { } area && !cancellationToken.IsCancellationRequested)
            {
                // Last of all: whoever hears it may stop this source. What they fail at never ends the polling.
                try
                {
                    _ended?.Invoke(new SyncReadEnd(_connection, _options.Key, area, _options.ReadsPartOfArea, read, failure));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _log.Error("sync", $"What follows from reading {_options.Key} failed unexpectedly: {ex.GetType().Name}");
                }
            }
        }
    }

    private bool FullRefreshRequested()
    {
        lock (_waitGate)
        {
            return _fullRefreshRequested;
        }
    }

    private List<TaskCompletionSource<bool>> TakeWaiting()
    {
        var taken = _waiting;
        _waiting = [];
        return taken;
    }

    private static void Answer(List<TaskCompletionSource<bool>> waiting, bool fetched)
    {
        foreach (var done in waiting)
        {
            done.TrySetResult(fetched);
        }
    }

    /// <summary>Waits for <paramref name="waiting"/>, published as a park (for tests) while it has not completed.</summary>
    private async Task ParkAsync(Task waiting, TimeSpan? wait)
    {
        if (waiting.IsCompleted)
        {
            await waiting;
            return;
        }

        TaskCompletionSource<SyncPark> parked;
        SyncPark park;
        lock (_parkGate)
        {
            park = new SyncPark(++_parkCount, wait);
            _park = park;
            parked = _nextPark;
            _nextPark = new TaskCompletionSource<SyncPark>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        parked.TrySetResult(park);
        try
        {
            await waiting;
        }
        finally
        {
            lock (_parkGate)
            {
                _park = null;
            }
        }
    }

    private void SetValue(T value, DateTimeOffset fetchedAt)
    {
        LastUpdated = fetchedAt;
        Value = value;
        ValueChanged?.Invoke(this, value);
    }

    private void OnVisibilityChanged(object? sender, EventArgs e) => Wake();

    private void Wake() => _wake.TrySetResult();
}

/// <summary>For tests: one wait of a sync source's loop.</summary>
/// <param name="Number">Counts the waits from 1, so a test can wait for the one after the last it saw.</param>
/// <param name="Wait">How long until the timer fires, or null when paused until woken (the window is hidden and no notification kind needs the source).</param>
internal sealed record SyncPark(long Number, TimeSpan? Wait);
