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
    /// first, those past <c>MaxKeys</c>.
    /// </summary>
    Task RecordNotificationsAsync(string connection, string kind, IReadOnlyCollection<string> present, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Another project of the organisation became the first, whose memory is under the organisation alone
    /// (<c>ActiveConnection.NotificationsKey</c>): what <paramref name="after"/> remembered under its own key goes there, and
    /// what was there goes under <paramref name="before"/>'s own key, or away when the app no longer works with it. A project
    /// that remembered nothing gets a new silent baseline.
    /// </summary>
    Task ChangeFirstProjectAsync(ProjectKey before, ProjectKey after, bool keepsBefore, CancellationToken cancellationToken = default);

    /// <summary>Forgets <paramref name="kind"/> on every connection (it was turned off: turning it on sets a new baseline).</summary>
    Task ForgetNotificationKindAsync(string kind, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="INotificationMemory"/> in memory (tests); the same rules as <see cref="SqliteSnapshotStore"/>'s.</summary>
public sealed class InMemoryNotificationMemory : INotificationMemory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Connection, string Kind), Dictionary<string, DateTimeOffset>> _keys = [];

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

    public Task ForgetNotificationKindAsync(string kind, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var entry in _keys.Keys.Where(k => k.Kind == kind).ToList())
            {
                _keys.Remove(entry);
            }
        }

        return Task.CompletedTask;
    }

    public Task ChangeFirstProjectAsync(ProjectKey before, ProjectKey after, bool keepsBefore, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        lock (_gate)
        {
            Move(before.Organisation, keepsBefore ? before.ToString() : null);
            Move(after.ToString(), after.Organisation);
        }

        return Task.CompletedTask;

        void Move(string from, string? to)
        {
            foreach (var entry in _keys.Keys.Where(k => k.Connection == to).ToList())
            {
                _keys.Remove(entry);
            }

            foreach (var (entry, keys) in _keys.Where(k => k.Key.Connection == from).ToList())
            {
                _keys.Remove(entry);
                if (to is not null)
                {
                    _keys[(to, entry.Kind)] = keys;
                }
            }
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
            }
        }
    }
}
