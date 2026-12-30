using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Connection;
using Microsoft.Data.Sqlite;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// <see cref="ISnapshotStore"/> on SQLite: one table keyed by (connection, source key) holding the JSON payload
/// and the fetch time, one of profile pictures (<see cref="IAvatarStore"/>) keyed by (connection, person), and the notification memory
/// (<see cref="INotificationMemory"/>, two tables keyed by connection and kind) and the files marked viewed
/// (<see cref="IViewedFileStore"/>, keyed by connection, pull request and path). The database opens on first use, and every call runs off the calling thread, so the UI
/// thread never waits on disk.
/// </summary>
public sealed partial class SqliteSnapshotStore : ISnapshotStore, IAvatarStore, INotificationMemory, IViewedFileStore, IDisposable
{
    private readonly string _connectionString;
    private readonly string? _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _connection;
    private bool _disposed;

    private SqliteSnapshotStore(string connectionString, string? directory)
    {
        _connectionString = connectionString;
        _directory = directory;
    }

    /// <summary>A store in the database file <paramref name="path"/>, created (with its folder) when missing.</summary>
    /// <param name="path">The database file.</param>
    /// <param name="pooled">False where the file is opened for one call and must be closed with the store.</param>
    public static SqliteSnapshotStore Open(string path, bool pooled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = pooled };
        return new SqliteSnapshotStore(builder.ToString(), Path.GetDirectoryName(Path.GetFullPath(path)));
    }

    /// <summary>A store that lives in memory until disposed (tests).</summary>
    public static SqliteSnapshotStore InMemory() =>
        new(new SqliteConnectionStringBuilder { DataSource = ":memory:" }.ToString(), null);

    public Task<Snapshot<T>?> GetAsync<T>(string connection, string sourceKey, JsonTypeInfo<T> type, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        return RunAsync(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT payload, fetched_at FROM snapshots WHERE connection = $connection AND source_key = $key";
                command.Parameters.AddWithValue("$connection", connection);
                command.Parameters.AddWithValue("$key", sourceKey);
                using var reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    return null;
                }

                var payload = reader.GetString(0);
                var fetchedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1));
                try
                {
                    return JsonSerializer.Deserialize(payload, type) is { } value ? new Snapshot<T>(value, fetchedAt) : null;
                }
                catch (JsonException)
                {
                    // Written by an older version in another shape: as good as no snapshot.
                    return null;
                }
            },
            cancellationToken);
    }

    public Task SetAsync<T>(string connection, string sourceKey, T value, DateTimeOffset fetchedAt, JsonTypeInfo<T> type, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        var payload = JsonSerializer.Serialize(value, type);
        return RunAsync<object?>(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO snapshots (connection, source_key, payload, fetched_at)
                    VALUES ($connection, $key, $payload, $fetchedAt)
                    ON CONFLICT (connection, source_key) DO UPDATE SET payload = excluded.payload, fetched_at = excluded.fetched_at
                    """;
                command.Parameters.AddWithValue("$connection", connection);
                command.Parameters.AddWithValue("$key", sourceKey);
                command.Parameters.AddWithValue("$payload", payload);
                command.Parameters.AddWithValue("$fetchedAt", fetchedAt.ToUnixTimeMilliseconds());
                command.ExecuteNonQuery();
                return null;
            },
            cancellationToken);
    }

    public Task DeleteConnectionAsync(string connection, CancellationToken cancellationToken = default) =>
        RunAsync<object?>(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText =
                    """
                    DELETE FROM snapshots WHERE connection = $connection;
                    DELETE FROM avatars WHERE connection = $connection;
                    DELETE FROM notification_seen WHERE connection = $connection OR substr(connection, 1, length($connection) + 1) = $connection || '|';
                    DELETE FROM notification_baselines WHERE connection = $connection OR substr(connection, 1, length($connection) + 1) = $connection || '|';
                    DELETE FROM notification_first WHERE connection = $connection;
                    DELETE FROM viewed_files WHERE connection = $connection;
                    """;
                command.Parameters.AddWithValue("$connection", connection);
                command.ExecuteNonQuery();
                return null;
            },
            cancellationToken);

    /// <summary>
    /// Deletes the project's lists and its notification memory. What is stored under the organisation stays: the first
    /// project's memory, and the viewed marks, whose rows name the repository and not its project.
    /// </summary>
    public Task DeleteProjectAsync(ProjectKey project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        return RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                var keys = new List<string>();
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT source_key FROM snapshots WHERE connection = $connection";
                    command.Parameters.AddWithValue("$connection", project.Organisation);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        keys.Add(reader.GetString(0));
                    }
                }

                foreach (var key in keys.Where(project.Owns))
                {
                    using var command = db.CreateCommand();
                    command.CommandText = "DELETE FROM snapshots WHERE connection = $connection AND source_key = $key";
                    command.Parameters.AddWithValue("$connection", project.Organisation);
                    command.Parameters.AddWithValue("$key", key);
                    command.ExecuteNonQuery();
                }

                using (var command = db.CreateCommand())
                {
                    command.CommandText = "DELETE FROM notification_seen WHERE connection = $project; DELETE FROM notification_baselines WHERE connection = $project";
                    command.Parameters.AddWithValue("$project", project.ToString());
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return null;
            },
            cancellationToken);
    }

    public Task DeleteAvatarsAsync(string connection, CancellationToken cancellationToken = default) =>
        RunAsync<object?>(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM avatars WHERE connection = $connection";
                command.Parameters.AddWithValue("$connection", connection);
                command.ExecuteNonQuery();
                return null;
            },
            cancellationToken);

    public Task<StoredAvatar?> GetAvatarAsync(string connection, string person, CancellationToken cancellationToken = default) =>
        RunAsync(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT image, fetched_at FROM avatars WHERE connection = $connection AND person = $person";
                command.Parameters.AddWithValue("$connection", connection);
                command.Parameters.AddWithValue("$person", person);
                using var reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    return null;
                }

                var image = reader.IsDBNull(0) ? null : (byte[])reader.GetValue(0);
                return new StoredAvatar(image, DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)));
            },
            cancellationToken);

    public Task SetAvatarAsync(
        string connection,
        string person,
        byte[]? image,
        DateTimeOffset fetchedAt,
        DateTimeOffset expiredBefore,
        long maxTotalBytes,
        CancellationToken cancellationToken = default) =>
        RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        INSERT INTO avatars (connection, person, image, size, fetched_at)
                        VALUES ($connection, $person, $image, $size, $fetchedAt)
                        ON CONFLICT (connection, person) DO UPDATE SET image = excluded.image, size = excluded.size, fetched_at = excluded.fetched_at;
                        DELETE FROM avatars WHERE connection = $connection AND fetched_at < $expired;
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$person", person);
                    command.Parameters.AddWithValue("$image", (object?)image ?? DBNull.Value);
                    command.Parameters.AddWithValue("$size", image?.LongLength ?? 0);
                    command.Parameters.AddWithValue("$fetchedAt", fetchedAt.ToUnixTimeMilliseconds());
                    command.Parameters.AddWithValue("$expired", expiredBefore.ToUnixTimeMilliseconds());
                    command.ExecuteNonQuery();
                }

                // The cap: keep the newest pictures that fit, delete the rest ("no picture" entries weigh nothing).
                var over = new List<string>();
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT person, size FROM avatars WHERE connection = $connection AND size > 0 ORDER BY fetched_at DESC";
                    command.Parameters.AddWithValue("$connection", connection);
                    using var reader = command.ExecuteReader();
                    long total = 0;
                    while (reader.Read())
                    {
                        total += reader.GetInt64(1);
                        if (total > maxTotalBytes)
                        {
                            over.Add(reader.GetString(0));
                        }
                    }
                }

                foreach (var name in over)
                {
                    using var command = db.CreateCommand();
                    command.CommandText = "DELETE FROM avatars WHERE connection = $connection AND person = $person";
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$person", name);
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return null;
            },
            cancellationToken);

    /// <summary>For tests: how many profile pictures (and "no picture" entries) <paramref name="connection"/> has.</summary>
    internal Task<long> CountAvatarsAsync(string connection, CancellationToken cancellationToken = default) =>
        RunAsync(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM avatars WHERE connection = $connection";
                command.Parameters.AddWithValue("$connection", connection);
                return (long)command.ExecuteScalar()!;
            },
            cancellationToken);

    /// <summary>For tests: how many snapshots <paramref name="connection"/> has.</summary>
    internal Task<long> CountAsync(string connection, CancellationToken cancellationToken = default) =>
        RunAsync(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM snapshots WHERE connection = $connection";
                command.Parameters.AddWithValue("$connection", connection);
                return (long)command.ExecuteScalar()!;
            },
            cancellationToken);

    /// <summary>
    /// Closes the database once the call in progress (on another thread) has finished, so a sync source still
    /// writing when the app exits never meets a connection closing under it. Later calls throw
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        // Calls hold the gate only around work on the thread pool, never on the caller's thread, so waiting here
        // cannot deadlock; the bound keeps a stuck disk from holding up the exit.
        var entered = _gate.Wait(TimeSpan.FromSeconds(5));
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection?.Dispose();
            _connection = null;
        }
        finally
        {
            if (entered)
            {
                _gate.Release();
            }
        }
    }

    // ConfigureAwait(false), the one exception to the app's rule: the gate is released by this continuation, and
    // Dispose may wait for the gate on the UI thread, so the continuation must not need that thread.
    private async Task<TResult> RunAsync<TResult>(Func<SqliteConnection, TResult> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await Task.Run(() => work(EnsureOpen()), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private SqliteConnection EnsureOpen()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        if (_directory is not null)
        {
            Directory.CreateDirectory(_directory);
        }

        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                CREATE TABLE IF NOT EXISTS snapshots (
                    connection TEXT NOT NULL,
                    source_key TEXT NOT NULL,
                    payload TEXT NOT NULL,
                    fetched_at INTEGER NOT NULL,
                    PRIMARY KEY (connection, source_key)
                );
                CREATE TABLE IF NOT EXISTS avatars (
                    connection TEXT NOT NULL,
                    person TEXT NOT NULL,
                    image BLOB,
                    size INTEGER NOT NULL,
                    fetched_at INTEGER NOT NULL,
                    PRIMARY KEY (connection, person)
                );
                CREATE TABLE IF NOT EXISTS notification_baselines (
                    connection TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    set_at INTEGER NOT NULL,
                    PRIMARY KEY (connection, kind)
                );
                CREATE TABLE IF NOT EXISTS notification_seen (
                    connection TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    key TEXT NOT NULL,
                    first_seen INTEGER NOT NULL,
                    last_seen INTEGER NOT NULL,
                    PRIMARY KEY (connection, kind, key)
                );
                CREATE TABLE IF NOT EXISTS notification_first (
                    connection TEXT NOT NULL PRIMARY KEY,
                    project TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS viewed_files (
                    connection TEXT NOT NULL,
                    pull_request TEXT NOT NULL,
                    path TEXT NOT NULL,
                    blob TEXT NOT NULL,
                    marked_at INTEGER NOT NULL,
                    PRIMARY KEY (connection, pull_request, path)
                )
                """;
            command.ExecuteNonQuery();
        }

        _connection = connection;
        return connection;
    }
}
