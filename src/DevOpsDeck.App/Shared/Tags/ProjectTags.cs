using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Tags;

/// <summary>
/// The connected project's tags (Tags - List): read when a tag picker first opens, kept in memory for the connection,
/// read again after F5. A failed read is not kept: the next picker asks again.
/// </summary>
public sealed class ProjectTags
{
    private static readonly ConditionalWeakTable<ActiveConnection, ProjectTags> _cache = [];

    private readonly ActiveConnection _connection;
    private Task<IReadOnlyList<string>?>? _read;
    private long _readAt;

    // Azure DevOps deletes a tag nothing has used for three days, so an older list may name one that is gone.
    private static readonly TimeSpan _oldAfter = TimeSpan.FromMinutes(5);

    private ProjectTags(ActiveConnection connection) => _connection = connection;

    public static ProjectTags Of(ActiveConnection connection) => _cache.GetValue(connection, c => new ProjectTags(c));

    /// <summary>Why the last read failed, in Azure DevOps's words, or null.</summary>
    public string? Failure { get; private set; }

    /// <summary>The project's tags, sorted by name; null when they could not be read (<see cref="Failure"/> says why).</summary>
    public Task<IReadOnlyList<string>?> GetAsync()
    {
        if (_read is { IsCompleted: false } || _read is { IsCompletedSuccessfully: true, Result: not null })
        {
            return _read;
        }

        return _read = ReadAsync();
    }

    /// <summary>
    /// The list to check a tag against before it is added by name or tick: read again when what is kept is old.
    /// </summary>
    public Task<IReadOnlyList<string>?> GetRecentAsync()
    {
        if (_read is { IsCompletedSuccessfully: true } && Environment.TickCount64 - _readAt > _oldAfter.TotalMilliseconds)
        {
            Invalidate();
        }

        return GetAsync();
    }

    /// <summary>Makes what was read older, for tests.</summary>
    internal void Age(TimeSpan by) => _readAt -= (long)by.TotalMilliseconds;

    /// <summary>Forgets what was read: the next <see cref="GetAsync"/> reads again.</summary>
    public void Invalidate() => _read = null;

    /// <summary>Reads the list now, past what is kept: a create checks no other spelling appeared since.</summary>
    public Task<IReadOnlyList<string>?> ReadFreshAsync()
    {
        Invalidate();
        return GetAsync();
    }

    private async Task<IReadOnlyList<string>?> ReadAsync()
    {
        try
        {
            var tags = await _connection.WorkItems.ListTagsAsync(_connection.Project);
            Failure = null;
            _readAt = Environment.TickCount64;
            return
            [
                .. tags.Select(t => t.Name?.Trim()).OfType<string>().Where(n => n.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.CurrentCultureIgnoreCase),
            ];
        }
        catch (Exception ex) when (ex is AdoApiException or HttpRequestException or OperationCanceledException)
        {
            Failure = ex is AdoApiException ? ex.Message : "the request failed.";
            return null;
        }
    }
}
