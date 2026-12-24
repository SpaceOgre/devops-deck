using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The states each work item type allows (<c>wit/workitemtypes/{type}/states</c>) and the type's colour
/// (<c>wit/workitemtypes/{type}</c>), kept in memory and in the snapshot store per connection, project and type, so a refresh
/// asks Azure DevOps only for a type it has not seen in the last <see cref="MaxAge"/>. State names are never hardcoded: they
/// differ per process and can be customised. An entry of an older <see cref="WorkItemTypeStates.Version"/> is read again.
/// One instance per connection (<see cref="For"/>): lists that need the same type at once wait for one read. A failed read
/// reaches each of them and is not kept.
/// </summary>
public sealed class WorkItemStatesCache
{
    /// <summary>How long states are used, in memory or stored, before they are read again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    private static readonly ConditionalWeakTable<ActiveConnection, WorkItemStatesCache> _shared = [];

    private readonly ActiveConnection _connection;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (WorkItemTypeStates States, DateTimeOffset FetchedAt)> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<WorkItemTypeStates>> _reading = new(StringComparer.OrdinalIgnoreCase);

    internal WorkItemStatesCache(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>The instance of <paramref name="connection"/>, created on first use with <paramref name="store"/> and <paramref name="time"/>.</summary>
    public static WorkItemStatesCache For(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _shared.GetValue(connection, c => new WorkItemStatesCache(c, store, time));
    }

    /// <summary>The source key of one type's states in the snapshot store.</summary>
    public static string SourceKey(ActiveConnection connection, string type)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("wit/states", type.ToUpperInvariant());
    }

    /// <summary>The states of <paramref name="type"/>: from memory or the store while younger than <see cref="MaxAge"/>, else Azure DevOps (then stored).</summary>
    public async Task<WorkItemTypeStates> GetAsync(string type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(type);
        Task<WorkItemTypeStates>? reading;
        lock (_lock)
        {
            if (_known.TryGetValue(type, out var known) && _time.GetUtcNow() - known.FetchedAt < MaxAge)
            {
                return known.States;
            }

            if (!_reading.TryGetValue(type, out reading))
            {
                _reading[type] = reading = ReadAsync(type);

                // A failure is seen here too: everyone who waited may have stopped waiting.
                _ = reading.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
        }

        return await reading.WaitAsync(cancellationToken);
    }

    // Not cancelled with the caller that started it: others wait for it too.
    private async Task<WorkItemTypeStates> ReadAsync(string type)
    {
        await Task.Yield();
        try
        {
            var key = SourceKey(_connection, type);
            var now = _time.GetUtcNow();
            var stored = await _store.GetAsync(_connection.CacheKey, key, WorkItemsJsonContext.Default.WorkItemTypeStates);
            if (stored is not null && now - stored.FetchedAt < MaxAge && stored.Value.IsCurrent)
            {
                return Keep(stored.Value, stored.FetchedAt);
            }

            var states = await _connection.WorkItems.ListStatesAsync(_connection.Project, type, CancellationToken.None);
            var info = await _connection.WorkItems.GetTypeAsync(_connection.Project, type, CancellationToken.None);
            var result = new WorkItemTypeStates(type, [.. states.Select(Map)], info.Color, WorkItemTypeStates.CurrentVersion);
            try
            {
                await _store.SetAsync(_connection.CacheKey, key, result, now, WorkItemsJsonContext.Default.WorkItemTypeStates, _connection.Ended);
            }
            catch (OperationCanceledException) when (_connection.Ended.IsCancellationRequested)
            {
                // What is stored for the project was deleted meanwhile: who asked still gets the answer.
            }

            return Keep(result, now);
        }
        finally
        {
            lock (_lock)
            {
                _reading.Remove(type);
            }
        }

        WorkItemTypeStates Keep(WorkItemTypeStates read, DateTimeOffset fetchedAt)
        {
            lock (_lock)
            {
                _known[type] = (read, fetchedAt);
            }

            return read;
        }
    }

    /// <summary>The states of each of <paramref name="types"/> (once, ignoring case; no empty name), read one after another (<see cref="GetAsync"/>).</summary>
    public async Task<IReadOnlyList<WorkItemTypeStates>> ForAsync(IEnumerable<string> types, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(types);
        var states = new List<WorkItemTypeStates>();
        foreach (var type in types.Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            states.Add(await GetAsync(type, cancellationToken));
        }

        return states;
    }

    /// <summary>
    /// The states of <paramref name="type"/> already kept (in memory or in the store, however old), else null; never a
    /// request (for an icon's colour in a search result).
    /// </summary>
    public async Task<WorkItemTypeStates?> PeekAsync(string type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(type);
        lock (_lock)
        {
            if (_known.TryGetValue(type, out var known))
            {
                return known.States;
            }
        }

        var stored = await _store.GetAsync(_connection.CacheKey, SourceKey(_connection, type), WorkItemsJsonContext.Default.WorkItemTypeStates, cancellationToken);
        return stored?.Value;
    }

    private static WorkItemState Map(WorkItemStateColor state) => new(
        state.Name,
        Enum.TryParse<WorkItemStateCategory>(state.Category, ignoreCase: true, out var category) && Enum.IsDefined(category)
            ? category
            : WorkItemStateCategory.Unknown,
        state.Color);
}
