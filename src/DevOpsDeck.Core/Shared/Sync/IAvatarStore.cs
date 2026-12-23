namespace DevOpsDeck.App.Shared.Sync;

/// <summary>A stored profile picture: its bytes, or null for "no picture", and when it was read.</summary>
public sealed record StoredAvatar(byte[]? Image, DateTimeOffset FetchedAt);

/// <summary>
/// Profile pictures kept in <c>snapshots.db</c>, per connection and person, next to the snapshots, so
/// <see cref="ISnapshotStore.DeleteConnectionAsync"/> (disconnect, another organisation) deletes them with the rest.
/// </summary>
public interface IAvatarStore
{
    /// <summary>The stored picture (or "no picture") of <paramref name="person"/>, or null when none is stored.</summary>
    Task<StoredAvatar?> GetAvatarAsync(string connection, string person, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="image"/> (null: no picture) for <paramref name="person"/>, then deletes the connection's
    /// entries fetched before <paramref name="expiredBefore"/> and, oldest first, those past
    /// <paramref name="maxTotalBytes"/> of pictures in all.
    /// </summary>
    Task SetAvatarAsync(
        string connection,
        string person,
        byte[]? image,
        DateTimeOffset fetchedAt,
        DateTimeOffset expiredBefore,
        long maxTotalBytes,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes every stored picture (and "no picture") of <paramref name="connection"/>, and nothing else.</summary>
    Task DeleteAvatarsAsync(string connection, CancellationToken cancellationToken = default);
}
