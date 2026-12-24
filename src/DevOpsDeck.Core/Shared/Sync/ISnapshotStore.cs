using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>The last value fetched for a sync source, and when it was fetched.</summary>
public sealed record Snapshot<T>(T Value, DateTimeOffset FetchedAt);

/// <summary>
/// Keeps the last snapshot of every sync source, keyed by connection (the organisation) and source key, so a
/// view paints from the cache at once on the next start. Values are stored as JSON through a source-generated
/// <see cref="JsonTypeInfo{T}"/>.
/// </summary>
public interface ISnapshotStore
{
    /// <summary>The stored snapshot, or null when there is none (or it no longer reads as <typeparamref name="T"/>).</summary>
    Task<Snapshot<T>?> GetAsync<T>(string connection, string sourceKey, JsonTypeInfo<T> type, CancellationToken cancellationToken = default);

    /// <summary>Stores <paramref name="value"/>, replacing the previous snapshot of the source.</summary>
    Task SetAsync<T>(string connection, string sourceKey, T value, DateTimeOffset fetchedAt, JsonTypeInfo<T> type, CancellationToken cancellationToken = default);

    /// <summary>Deletes every snapshot of <paramref name="connection"/> (on disconnect).</summary>
    Task DeleteConnectionAsync(string connection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes every snapshot of <paramref name="project"/> (<see cref="ProjectKey.Owns"/>) and nothing else of its
    /// organisation. As written here it is for a store that never holds a second project, where that is all of it.
    /// </summary>
    Task DeleteProjectAsync(ProjectKey project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        return DeleteConnectionAsync(project.Organisation, cancellationToken);
    }
}
