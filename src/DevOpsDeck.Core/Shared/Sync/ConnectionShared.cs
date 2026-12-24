using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>A sync source as <see cref="ConnectionShared{T}"/> drives it: started, shown or hidden, and stopped.</summary>
public interface ISyncSource : IDisposable
{
    /// <summary>Starts polling; calling it again does nothing.</summary>
    void Start();

    /// <summary>Whether a page showing the source is visible: it polls on its visible interval while it is.</summary>
    bool IsPageVisible { get; set; }

    /// <summary>
    /// Whether every page that shows the source now shows it beside another project's: it is then read less often
    /// (<see cref="ProjectPace"/>).
    /// </summary>
    bool IsBeside
    {
        get => false;
        set { }
    }

    /// <summary>
    /// Whether a page shows the source for itself, so that it is read on its own interval: an open item may count on its rows
    /// (<c>ItemTab</c>), as it may not on those of a list beside.
    /// </summary>
    bool IsInFront => IsPageVisible && !IsBeside;

    /// <summary>Whether a notification kind needs the source: it keeps polling while the window is hidden or minimised.</summary>
    bool PollsWhileHidden { get; set; }

    /// <summary>
    /// Refreshes now and completes once a refresh that started after the call has ended: true when it fetched a value
    /// (<see cref="SyncSource{T}.RefreshNowAsync"/>). A source that cannot refresh on demand answers false at once.
    /// </summary>
    Task<bool> RefreshNowAsync() => Task.FromResult(false);
}

/// <summary>A hold on shared sources that can ask them to keep polling while the window cannot be seen (a notification kind's).</summary>
public interface IPollingLease : IDisposable
{
    /// <summary>Whether this holder needs the sources polled while the window is hidden or minimised.</summary>
    bool PollsWhileHidden { get; set; }

    /// <summary>Keeps the source needed by this notification kind polling while hidden.</summary>
    void PollSourceWhileHidden(ISyncSource source) => PollsWhileHidden = true;
}

/// <summary>Something shared per connection that keeps its data fresh through sync sources (a slice's lists).</summary>
public interface ISharedSources
{
    /// <summary>The sources <see cref="ConnectionShared{T}"/> starts, shows, hides and disposes.</summary>
    IReadOnlyList<ISyncSource> Sources { get; }
}

/// <summary>
/// One <typeparamref name="T"/> per connection, shared by every page that shows it through a <see cref="Lease"/>, so
/// two pages never poll the same data twice. The first lease creates it and starts its sources (call on the UI thread),
/// the sources poll fast while any lease's page is shown, and the last lease disposed stops them; the next lease after
/// that creates a fresh one. A slice keeps one static instance: <c>static readonly ConnectionShared&lt;XLists&gt;</c>.
/// </summary>
/// <typeparam name="T">The shared object, such as the Pull requests slice's lists.</typeparam>
public sealed class ConnectionShared<T>
    where T : class, ISharedSources
{
    private readonly ConditionalWeakTable<ActiveConnection, Entry> _shared = [];
    private readonly Lock _gate = new();

    /// <summary>
    /// A lease on the <typeparamref name="T"/> of <paramref name="connection"/>, made by <paramref name="create"/>
    /// when there is none yet (or the last one was stopped).
    /// </summary>
    public Lease Acquire(ActiveConnection connection, Func<T> create)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(create);
        lock (_gate)
        {
            if (!_shared.TryGetValue(connection, out var entry) || entry.Stopped)
            {
                entry = new Entry(this, connection, create());
                _shared.AddOrUpdate(connection, entry);
            }

            var lease = new Lease(entry);
            entry.Leases.Add(lease);
            foreach (var source in entry.Value.Sources)
            {
                source.Start();
            }

            return lease;
        }
    }

    /// <summary>
    /// The <typeparamref name="T"/> of <paramref name="connection"/> while a page holds a lease on it (its sources
    /// running), else null. Takes no lease and starts nothing: for reading what a list already holds (an item tab opened
    /// from a row of it costs no request).
    /// </summary>
    public T? Peek(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_gate)
        {
            return _shared.TryGetValue(connection, out var entry) && !entry.Stopped ? entry.Value : null;
        }
    }

    private void Release(Entry entry, Lease lease)
    {
        lock (_gate)
        {
            entry.Leases.Remove(lease);
            if (entry.Leases.Count > 0)
            {
                entry.UpdateVisibility();
                return;
            }

            entry.Stopped = true;
            _shared.Remove(entry.Connection);
        }

        foreach (var source in entry.Value.Sources)
        {
            source.Dispose();
        }

        // A T that subscribed to something that outlives it lets go here.
        (entry.Value as IDisposable)?.Dispose();
    }

    /// <summary>One page's hold on the shared <typeparamref name="T"/>.</summary>
    public sealed class Lease : IPollingLease
    {
        private readonly Entry _entry;
        private bool _disposed;
        internal ISyncSource? HiddenSource { get; private set; }

        internal Lease(Entry entry) => _entry = entry;

        /// <summary>The shared object.</summary>
        public T Value => _entry.Value;

        /// <summary>Whether the page holding this lease is shown; the sources poll fast while any is.</summary>
        public bool IsPageVisible
        {
            get;
            set
            {
                field = value;
                _entry.UpdateVisibility();
            }
        }

        /// <summary>
        /// Whether the page shows this project beside another that comes first on it: a page that shows several projects at
        /// once sets it for all but one. A page that shows only this project keeps the sources at their full pace.
        /// </summary>
        public bool IsBeside
        {
            get;
            set
            {
                field = value;
                _entry.UpdateVisibility();
            }
        }

        /// <summary>
        /// Whether this holder (a notification kind's feed) needs the sources polled while the window is hidden or
        /// minimised; they do while any lease does.
        /// </summary>
        public bool PollsWhileHidden
        {
            get;
            set
            {
                field = value;
                _entry.UpdateVisibility();
            }
        }

        public void PollSourceWhileHidden(ISyncSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            HiddenSource = source;
            PollsWhileHidden = true;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                _entry.Owner.Release(_entry, this);
            }
        }
    }

    internal sealed class Entry(ConnectionShared<T> owner, ActiveConnection connection, T value)
    {
        public ConnectionShared<T> Owner { get; } = owner;

        public ActiveConnection Connection { get; } = connection;

        public T Value { get; } = value;

        public List<Lease> Leases { get; } = [];

        public bool Stopped { get; set; }

        public void UpdateVisibility()
        {
            var visible = Leases.Any(l => l.IsPageVisible);
            var beside = visible && Leases.All(l => l.IsBeside || !l.IsPageVisible);
            foreach (var source in Value.Sources)
            {
                source.IsBeside = beside;
                source.IsPageVisible = visible;
                source.PollsWhileHidden = Leases.Any(l => l.PollsWhileHidden && (l.HiddenSource is null || l.HiddenSource == source));
            }
        }
    }
}
