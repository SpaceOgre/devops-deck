using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>What the memory holds for one connection and kind: whether its baseline is set, and the keys seen.</summary>
/// <param name="HasBaseline">
/// Whether a first check already recorded what existed. Without one, a check records everything and notifies nothing.
/// </param>
/// <param name="Seen">The keys recorded and not yet forgotten.</param>
public sealed record NotificationMemoryState(bool HasBaseline, IReadOnlySet<string> Seen)
{
    public static NotificationMemoryState Empty { get; } = new(false, new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// What was already notified, per connection and kind (kinds by their stable name), kept in <c>snapshots.db</c> next to
/// the snapshots so it survives a restart and <see cref="ISnapshotStore.DeleteConnectionAsync"/> (disconnect, another
/// organisation, Clear stored lists) deletes it with the rest, which sets a new silent baseline.
/// </summary>
public interface INotificationMemory
{
    /// <summary>How long a key is kept after it was last present in a check.</summary>
    static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    /// <summary>At most this many keys per connection and kind; the ones present longest ago go first.</summary>
    const int MaxKeys = 2000;

    Task<NotificationMemoryState> GetNotificationsAsync(string connection, string kind, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records <paramref name="present"/> as seen at <paramref name="now"/> (a key seen before keeps its first time), sets
    /// the baseline when there was none, then forgets the kind's keys last present before <c>now - KeepFor</c> and, oldest
    /// first, those past <c>MaxKeys</c>. A project's own memory that no check used within <c>KeepFor</c> goes too, whichever
    /// project is recorded.
    /// </summary>
    Task RecordNotificationsAsync(string connection, string kind, IReadOnlyCollection<string> present, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the memory under the organisation alone (<c>ActiveConnection.NotificationsKey</c>) that of <paramref name="first"/>,
    /// the project connected first. It remembers whose it is: another one's goes under that one's own key, and what
    /// <paramref name="first"/> left under its own comes back. One that was not checked within <see cref="KeepFor"/> is
    /// forgotten, so the first check is silent, as for a project never checked. Without a name it is taken for the first's: a
    /// version from before this wrote it. Changes nothing when it is <paramref name="first"/>'s already.
    /// </summary>
    Task UseFirstProjectAsync(ProjectKey first, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets <paramref name="kind"/> (it was turned off: turning it on sets a new baseline) under
    /// <paramref name="connection"/>'s key, or everywhere without one.
    /// </summary>
    Task ForgetNotificationKindAsync(string kind, string? connection = null, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="INotificationMemory"/> in memory (tests); the same rules as <see cref="SqliteSnapshotStore"/>'s.</summary>
public sealed class InMemoryNotificationMemory : INotificationMemory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Connection, string Kind), Dictionary<string, DateTimeOffset>> _keys = [];
    private readonly Dictionary<(string Connection, string Kind), DateTimeOffset> _checked = [];
    private readonly Dictionary<string, string> _firsts = [];

    public Task<NotificationMemoryState> GetNotificationsAsync(string connection, string kind, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_keys.TryGetValue((connection, kind), out var keys)
                ? new NotificationMemoryState(true, keys.Keys.ToHashSet(StringComparer.Ordinal))
                : NotificationMemoryState.Empty);
        }
    }

    public Task RecordNotificationsAsync(string connection, string kind, IReadOnlyCollection<string> present, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(present);
        lock (_gate)
        {
            if (!_keys.TryGetValue((connection, kind), out var keys))
            {
                keys = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                _keys[(connection, kind)] = keys;
            }

            _checked[(connection, kind)] = now;
            ForgetUnchecked(now);
            foreach (var key in present)
            {
                keys[key] = now;
            }

            var expired = now - INotificationMemory.KeepFor;
            foreach (var key in keys.Where(k => k.Value < expired).Select(k => k.Key).ToList())
            {
                keys.Remove(key);
            }

            foreach (var key in keys.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Skip(INotificationMemory.MaxKeys).Select(k => k.Key).ToList())
            {
                keys.Remove(key);
            }
        }

        return Task.CompletedTask;
    }

    public Task ForgetNotificationKindAsync(string kind, string? connection = null, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var entry in _keys.Keys.Where(k => k.Kind == kind && (connection is null || k.Connection == connection)).ToList())
            {
                _keys.Remove(entry);
                _checked.Remove(entry);
            }
        }

        return Task.CompletedTask;
    }

    public Task UseFirstProjectAsync(ProjectKey first, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(first);
        lock (_gate)
        {
            var organisation = first.Organisation;
            var before = _firsts.GetValueOrDefault(organisation, first.ToString());
            _firsts[organisation] = first.ToString();
            if (before != first.ToString())
            {
                ForgetUnchecked(now);
                Move(organisation, before);
                Move(first.ToString(), organisation);
            }
        }

        return Task.CompletedTask;

        void Move(string from, string to)
        {
            foreach (var entry in _keys.Keys.Where(k => k.Connection == to).ToList())
            {
                _ = _keys.Remove(entry);
                _ = _checked.Remove(entry);
            }

            foreach (var entry in _keys.Keys.Where(k => k.Connection == from).ToList())
            {
                _ = _keys.Remove(entry, out var keys);
                _ = _checked.Remove(entry, out var at);
                _keys[(to, entry.Kind)] = keys!;
                _checked[(to, entry.Kind)] = at;
            }
        }
    }

    // A project's own key that no check used within KeepFor.
    private void ForgetUnchecked(DateTimeOffset now)
    {
        foreach (var entry in _checked.Where(c => c.Key.Connection.Contains('|', StringComparison.Ordinal) && c.Value < now - INotificationMemory.KeepFor).Select(c => c.Key).ToList())
        {
            _ = _keys.Remove(entry);
            _ = _checked.Remove(entry);
        }
    }

    /// <summary>Forgets a connection (as <see cref="ISnapshotStore.DeleteConnectionAsync"/> does for the SQLite store).</summary>
    public void DeleteConnection(string connection)
    {
        lock (_gate)
        {
            foreach (var entry in _keys.Keys.Where(k => k.Connection == connection || k.Connection.StartsWith(connection + "|", StringComparison.Ordinal)).ToList())
            {
                _keys.Remove(entry);
                _checked.Remove(entry);
            }

            _firsts.Remove(connection);
        }
    }
}
