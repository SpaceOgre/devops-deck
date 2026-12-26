using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>The rules every item tab shares.</summary>
public static class ItemTabs
{
    /// <summary>How old a tab's answer may be when it is shown again before it is read again.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The shared part of an <see cref="IItemTab"/>: one read at a time through a <see cref="SelectionLoad"/> (a new read stops
/// the one before; dispose stops it), the loading and error lines, and when the item was last read. A slice's tab says how
/// to read its item (<see cref="ReadAsync"/>: a list's row when one holds it, else by id) and how to show what it read
/// (<see cref="Apply"/>: feed it to its detail view model), and disposes its content (<see cref="Dispose(bool)"/>).
/// </summary>
/// <typeparam name="TData">What one read gives.</typeparam>
public abstract partial class ItemTab<TData> : ObservableObject, IItemTab
{
    private readonly SelectionLoad _load = new();
    private readonly TimeProvider _time;
    /// <summary>How often the shown tab reads an item that can still change: the lists' minute.</summary>
    public static readonly TimeSpan Beat = TimeSpan.FromMinutes(1);

    private bool _disposed;
    private bool _stale;
    private bool _catchUp;
    private bool _showing;
    private bool _quietFailed;
    private bool _quietReading;
    private AppVisibility? _visibility;
    private Func<AdoRateLimitStatus?>? _rateLimit;
    private Func<bool>? _busy;
    private SyncSchedule? _schedule;
    private CancellationTokenSource? _beat;
    private readonly ParkSignal _park = new();

    /// <param name="item">The item, as the kind spells it.</param>
    /// <param name="time">The clock (when the item was read, and whether it is stale).</param>
    /// <param name="name">The name to show until the item is loaded.</param>
    /// <param name="shortLabel">The id as people write it.</param>
    /// <param name="iconKey">The kind's icon until the item's own is known.</param>
    protected ItemTab(ItemRef item, TimeProvider time, string name, string shortLabel, string iconKey)
    {
        Ref = item;
        _time = time ?? throw new ArgumentNullException(nameof(time));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        ShortLabel = shortLabel ?? throw new ArgumentNullException(nameof(shortLabel));
        IconKey = iconKey ?? throw new ArgumentNullException(nameof(iconKey));
        _load.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(FailureKind));
            OnPropertyChanged(nameof(ErrorText));
        };
    }

    /// <inheritdoc />
    /// <remarks>A kind whose links write one item in several ways gives it its one form once the item is read.</remarks>
    [ObservableProperty]
    public partial ItemRef Ref { get; protected set; }

    public abstract ActiveConnection? Connection { get; }

    [ObservableProperty]
    public partial string Name { get; protected set; }

    [ObservableProperty]
    public partial string ShortLabel { get; protected set; }

    [ObservableProperty]
    public partial string? Title { get; protected set; }

    [ObservableProperty]
    public partial string IconKey { get; protected set; }

    [ObservableProperty]
    public partial HexColour? IconColour { get; protected set; }

    [ObservableProperty]
    public partial StatusKind Status { get; protected set; }

    [ObservableProperty]
    public partial DateTimeOffset? LoadedAt { get; private set; }

    public bool IsLoading => _load.IsLoading;

    /// <summary>The read's error; after a failed poll also since when what is shown is old.</summary>
    public string? ErrorText => _load.Error is { } error && _quietFailed && LoadedAt is { } at
        ? $"{error} Shown as read at {TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}."
        : _load.Error;

    public AdoErrorKind? FailureKind => _load.FailureKind;

    public abstract object Content { get; }

    public Task Loaded => _load.Loaded;

    /// <summary>Whether the tab's last read started after <paramref name="mark"/> (<see cref="SelectionLoad.Mark"/>): F5's own.</summary>
    protected bool ReadStartedSince(long mark) => _load.StartedSince(mark);

    public async Task WhenIdleAsync()
    {
        await Loaded;
        await ContentLoaded();
    }

    /// <summary>What the content loads once the item is read (a pull request's threads, a run's timeline); none by default.</summary>
    protected virtual Task ContentLoaded() => Task.CompletedTask;

    /// <summary>None by default; a slice whose detail pane has links (the pull request's work items) gives them.</summary>
    public virtual IPaneLinks? Links => null;

    /// <inheritdoc />
    public virtual IReadOnlyList<FooterKey> FooterKeys => [];

    /// <inheritdoc />
    public virtual string? EscHint => null;

    /// <inheritdoc />
    public virtual bool HasLinkKeys => true;

    /// <inheritdoc />
    public virtual bool HasBrowserPage => true;

    /// <summary>Whether the tab was disposed: a read that answers after it is dropped.</summary>
    protected bool IsDisposed => _disposed;

    /// <summary>The clock's time now (rows are aged against it).</summary>
    protected DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>When what is shown was fetched, by a list or by id: each tab sets it as it applies a read.</summary>
    protected DateTimeOffset? ItemFetchedAt { get; set; }

    /// <summary>Whether a row fetched then may replace what is shown: an older one never does.</summary>
    protected bool IsCurrent(DateTimeOffset? fetchedAt) => ItemFetchedAt is not { } shown || fetchedAt >= shown;

    /// <summary>
    /// The row to take of the lists that hold the item: the newest of those a shown page polls, else the newest of the
    /// others. Null when none holds it, or when that row is older than what is shown (from before a write, say).
    /// </summary>
    protected (T Row, DateTimeOffset? At)? Newest<T>(IReadOnlyCollection<(T Row, DateTimeOffset? At, bool Shown)> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        var candidates = held.Any(h => h.Shown) ? held.Where(h => h.Shown) : held;
        return candidates.OrderByDescending(h => h.At).Select(h => ((T Row, DateTimeOffset? At)?)(h.Row, h.At)).FirstOrDefault() is { } newest && IsCurrent(newest.At)
            ? newest
            : null;
    }

    /// <summary>
    /// Whether the tab may take a row of this list, read then. One beside another project's is read less often than an open
    /// item is: an older row of it is left, and the item is read by id.
    /// </summary>
    protected bool MayTakeFrom(ISyncSource source, DateTimeOffset? readAt)
    {
        ArgumentNullException.ThrowIfNull(source);
        return !source.IsBeside || Now - readAt < Beat;
    }

    /// <summary>When the newest list in front that holds the item was read; null when none holds it.</summary>
    protected virtual DateTimeOffset? ShownListReadAt => null;

    // A shown list that is still being read brings a newer row soon: the item is not read beside it only because the tab's
    // own read came last. One that has not been read for two beats (it fails) is not waited for.
    private bool ListBringsIt => !_stale && ShownListReadAt is { } at && !IsCurrent(at) && Now - at < 2 * Beat;

    /// <summary>Whether the side pane shows this tab now (<see cref="OnShown"/> until <see cref="OnHidden"/>).</summary>
    public bool IsShown { get; private set; }

    public void OnShown()
    {
        if (!IsShown && !_disposed)
        {
            IsShown = true;
            _showing = true;
            ShownChanged();
            _showing = false;
        }

        // A poll under way reads it already.
        if (_disposed || IsLoading || _quietReading)
        {
            return;
        }

        if (IsStale)
        {
            Refresh();
        }
    }

    private bool IsStale => _stale || LoadedAt is not { } loaded || _time.GetUtcNow() - loaded >= ItemTabs.StaleAfter;

    public void OnHidden()
    {
        if (IsShown)
        {
            IsShown = false;
            ShownChanged();
        }
    }

    /// <summary><see cref="IsShown"/> changed: content that follows something live starts or stops.</summary>
    protected virtual void ShownChanged() => UpdateBeat();

    /// <summary>Whether the item can still change: while false, the shown tab is not polled. False until it is read.</summary>
    protected virtual bool CanChange => false;

    /// <summary>Reads this tab has been told to keep up with: a poll's, else by default the same as F5's.</summary>
    protected virtual Task<TData> BeatReadAsync(CancellationToken cancellationToken) =>
        ShownListsHolding().Any() ? ReadAsync(cancellationToken) : ReadByIdAsync(cancellationToken);

    /// <summary>Shows what a poll read; by default as any read.</summary>
    protected virtual void ApplyBeat(TData data) => Apply(data);

    /// <summary>
    /// Makes the shown tab read its item on <see cref="Beat"/> while the window can be seen and
    /// <see cref="CanChange"/>, by the lists' rules for a hidden window and the rate limit.
    /// </summary>
    protected void KeepUp(AppVisibility visibility, Func<AdoRateLimitStatus?> rateLimit, Func<bool> busy)
    {
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _rateLimit = rateLimit;
        _busy = busy;
        _schedule = new SyncSchedule(new SyncSourceOptions("item-tab", Beat, Beat));
        _visibility.Changed += OnSeenChanged;
    }

    /// <summary>For tests: see <see cref="ParkSignal.ParkedAsync"/>, on the poll's waits.</summary>
    internal Task<long> BeatParkedAsync(long after = 0) => _park.ParkedAsync(after);

    /// <summary>Whether the tab polls its item now.</summary>
    public bool IsKeepingUp => _beat is not null;

    /// <summary>
    /// The app has seen the item change: the shown tab reads it at once, a hidden one when it is next shown.
    /// </summary>
    protected void CatchUp()
    {
        if (_disposed)
        {
            return;
        }

        // Never beside an action being confirmed or sent: the next beat reads it, or the action's own read.
        if (!IsShown || _visibility is { IsWindowVisible: false } || _busy?.Invoke() == true)
        {
            _stale = true;
        }
        else if (IsHeld())
        {
            // Azure DevOps asked for a pause: the beat reads it once that has passed.
            _stale = true;
            _schedule!.RequestNow();
        }
        else if (IsLoading || _quietReading)
        {
            _catchUp = true;
        }
        else
        {
            QuietRead();
        }
    }

    private bool IsHeld()
    {
        _schedule?.RecordRateLimit(_rateLimit?.Invoke());
        return _schedule?.IsHeld(Now) == true;
    }

    /// <summary>The item may have changed without a read here: the next showing reads it.</summary>
    protected void MarkStale() => _stale = true;

    private void OnSeenChanged(object? sender, EventArgs e)
    {
        UpdateBeat();
        if (_stale && IsShown && _visibility is { IsWindowVisible: true } && !IsLoading && !_quietReading)
        {
            CatchUp();
        }
    }

    /// <summary>Starts or stops the poll as the tab, the window and the item allow.</summary>
    protected void UpdateBeat()
    {
        var wanted = _schedule is not null && IsShown && !_disposed && _visibility is { IsWindowVisible: true } && CanChange;
        if (wanted == _beat is not null)
        {
            return;
        }

        if (wanted)
        {
            // A tab being shown with an old answer is read by OnShown: the poll counts from that read.
            _schedule!.RecordAttempt(_showing && IsStale ? Now : LoadedAt ?? Now);
            _beat = new CancellationTokenSource();
            var token = _beat.Token;
            _ = _park.RunAsync(() => BeatAsync(token));
        }
        else
        {
            _beat!.Cancel();
            _beat.Dispose();
            _beat = null;
        }
    }

    private async Task BeatAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            _schedule!.RecordRateLimit(_rateLimit?.Invoke());
            if (_schedule.TimeUntilNext(Now, windowVisible: true, pageVisible: true) is { Ticks: > 0 } wait)
            {
                try
                {
                    await _park.WaitAsync(Task.Delay(wait, _time, cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            _schedule.RecordAttempt(Now);

            // Never beside an action being confirmed or sent: that action reads the item again itself.
            if (!IsLoading && !_quietReading && _busy?.Invoke() != true && !ListBringsIt)
            {
                QuietRead();
            }
        }
    }

    private void QuietRead()
    {
        if (_disposed)
        {
            return;
        }

        _stale = false;
        _catchUp = false;
        _quietReading = true;
        _schedule?.RecordAttempt(Now);
        _load.StartQuiet(
            async ct =>
            {
                try
                {
                    return await BeatReadAsync(ct);
                }
                catch (AdoApiException ex)
                {
                    _quietFailed = true;
                    if (ex.Kind == AdoErrorKind.RateLimited)
                    {
                        _schedule?.RecordRateLimited(Now, ex.RetryAfter);
                    }

                    throw;
                }
                finally
                {
                    _quietReading = false;
                }
            },
            data => Show(data, ApplyBeat),
            $"Could not load {Name}");
    }

    private void Show(TData data, Action<TData> apply)
    {
        if (_disposed)
        {
            return;
        }

        _quietFailed = false;
        LoadedAt = _time.GetUtcNow();
        apply(data);
        UpdateBeat();
        if (_catchUp)
        {
            CatchUp();
        }
    }

    public void Refresh() => StartRead(ReadAsync);

    public void ReloadItem() => StartRead(ReadByIdAsync);

    public void Reload()
    {
        if (_disposed)
        {
            return;
        }

        var lists = ShownListsHolding().ToList();
        StartRead(async cancellationToken =>
        {
            if (lists.Count == 0)
            {
                return await ReadByIdAsync(cancellationToken);
            }

            // Share the page's refresh. Read by id if the item left the list or a list refresh failed.
            var fetched = await Task.WhenAll(lists.Select(l => l.RefreshNowAsync())).WaitAsync(cancellationToken);
            return fetched.All(f => f) ? await ReadAsync(cancellationToken) : await ReadByIdAsync(cancellationToken);
        });
    }

    private void StartRead(Func<CancellationToken, Task<TData>> read)
    {
        if (_disposed)
        {
            return;
        }

        // A normal read replaces a poll under way.
        _quietReading = false;
        _quietFailed = false;
        _stale = false;

        // The next beat counts from this read.
        _schedule?.RecordAttempt(Now);
        _load.Start(read, data => Show(data, Apply), $"Could not load {Name}");
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Starts an action of the content (its <c>StartAction</c>); false while the tab is disposed.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return !_disposed && StartContentAction(name);
    }

    /// <summary>The content's own <c>StartAction</c>.</summary>
    protected abstract bool StartContentAction(string name);

    /// <summary>Reads the item: a list's row when one holds it (no request), else by id.</summary>
    protected abstract Task<TData> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads the item by id, past any list's row (F5's read, <see cref="Reload"/>); by default <see cref="ReadAsync"/>, for
    /// a tab that reads nothing from a list.
    /// </summary>
    protected virtual Task<TData> ReadByIdAsync(CancellationToken cancellationToken) => ReadAsync(cancellationToken);

    /// <summary>
    /// The list sources a shown page polls for themselves (<see cref="ISyncSource.IsInFront"/>) whose rows hold the item now: F5 waits
    /// for their refresh instead of reading the item by id. None by default.
    /// </summary>
    protected virtual IEnumerable<ISyncSource> ShownListsHolding() => [];

    /// <summary>Shows what <see cref="ReadAsync"/> gave: the tab's texts, and the item in the content's detail view model.</summary>
    protected abstract void Apply(TData data);

    /// <summary>Stops the read in progress; a slice's tab also disposes its content (which stops the content's own loads).</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (disposing)
        {
            UpdateBeat();
            if (_visibility is not null)
            {
                _visibility.Changed -= OnSeenChanged;
            }

            _load.Dispose();
        }
    }
}
