using System.Collections.Concurrent;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The states each work item type allows (<c>wit/workitemtypes/{type}/states</c>) and the type's colour
/// (<c>wit/workitemtypes/{type}</c>), kept in the snapshot store per connection, project and type, so a refresh asks
/// Azure DevOps only for a type it has not seen in the last <see cref="MaxAge"/>. State names are never hardcoded: they
/// differ per process and can be customised. An entry of an older <see cref="WorkItemTypeStates.Version"/> is read again.
/// </summary>
public sealed class WorkItemStatesCache(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
{
    /// <summary>How long stored states are used before they are read again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    private readonly ActiveConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private readonly ISnapshotStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private readonly ConcurrentDictionary<string, WorkItemTypeStates> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The source key of one type's states in the snapshot store.</summary>
    public static string SourceKey(ActiveConnection connection, string type)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"wit/states/{connection.ProjectId:N}/{type.ToUpperInvariant()}";
    }

    /// <summary>The states of <paramref name="type"/>: from memory, else the store when fresh, else Azure DevOps (then stored).</summary>
    public async Task<WorkItemTypeStates> GetAsync(string type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (_known.TryGetValue(type, out var known))
        {
            return known;
        }

        var key = SourceKey(_connection, type);
        var now = _time.GetUtcNow();
        var stored = await _store.GetAsync(_connection.CacheKey, key, WorkItemsJsonContext.Default.WorkItemTypeStates, cancellationToken);
        if (stored is not null && now - stored.FetchedAt < MaxAge && stored.Value.IsCurrent)
        {
            return _known[type] = stored.Value;
        }

        var states = await _connection.WorkItems.ListStatesAsync(_connection.Project, type, cancellationToken);
        var info = await _connection.WorkItems.GetTypeAsync(_connection.Project, type, cancellationToken);
        var result = new WorkItemTypeStates(type, [.. states.Select(Map)], info.Color, WorkItemTypeStates.CurrentVersion);
        await _store.SetAsync(_connection.CacheKey, key, result, now, WorkItemsJsonContext.Default.WorkItemTypeStates, cancellationToken);
        return _known[type] = result;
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
        if (_known.TryGetValue(type, out var known))
        {
            return known;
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
