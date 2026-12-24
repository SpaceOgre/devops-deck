using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>The notification memory's two tables: a baseline per (connection, kind), and the keys seen.</summary>
public sealed partial class SqliteSnapshotStore
{
    private static readonly string[] _notificationTables = ["notification_baselines", "notification_seen"];

    public Task<NotificationMemoryState> GetNotificationsAsync(string connection, string kind, CancellationToken cancellationToken = default) =>
        RunAsync(
            db =>
            {
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT 1 FROM notification_baselines WHERE connection = $connection AND kind = $kind";
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$kind", kind);
                    if (command.ExecuteScalar() is null)
                    {
                        return NotificationMemoryState.Empty;
                    }
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT key FROM notification_seen WHERE connection = $connection AND kind = $kind";
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$kind", kind);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        seen.Add(reader.GetString(0));
                    }
                }

                return new NotificationMemoryState(true, seen);
            },
            cancellationToken);

    public Task RecordNotificationsAsync(string connection, string kind, IReadOnlyCollection<string> present, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(present);
        var keys = present.Distinct(StringComparer.Ordinal).ToList();
        return RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                var at = now.ToUnixTimeMilliseconds();
                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        INSERT INTO notification_baselines (connection, kind, set_at) VALUES ($connection, $kind, $now)
                        ON CONFLICT (connection, kind) DO NOTHING
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$kind", kind);
                    command.Parameters.AddWithValue("$now", at);
                    command.ExecuteNonQuery();
                }

                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        INSERT INTO notification_seen (connection, kind, key, first_seen, last_seen) VALUES ($connection, $kind, $key, $now, $now)
                        ON CONFLICT (connection, kind, key) DO UPDATE SET last_seen = excluded.last_seen
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$kind", kind);
                    command.Parameters.AddWithValue("$now", at);
                    var key = command.Parameters.Add("$key", Microsoft.Data.Sqlite.SqliteType.Text);
                    foreach (var value in keys)
                    {
                        key.Value = value;
                        command.ExecuteNonQuery();
                    }
                }

                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        DELETE FROM notification_seen WHERE connection = $connection AND kind = $kind AND last_seen < $expired;
                        DELETE FROM notification_seen WHERE connection = $connection AND kind = $kind AND key IN (
                            SELECT key FROM notification_seen WHERE connection = $connection AND kind = $kind
                            ORDER BY last_seen DESC, key ASC LIMIT -1 OFFSET $max);
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$kind", kind);
                    command.Parameters.AddWithValue("$expired", (now - INotificationMemory.KeepFor).ToUnixTimeMilliseconds());
                    command.Parameters.AddWithValue("$max", INotificationMemory.MaxKeys);
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return null;
            },
            cancellationToken);
    }

    public Task ChangeFirstProjectAsync(ProjectKey before, ProjectKey after, bool keepsBefore, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                using var command = db.CreateCommand();
                command.CommandText = string.Concat(_notificationTables.Select(table =>
                    $"""
                    DELETE FROM {table} WHERE connection = $before;
                    UPDATE {table} SET connection = $before WHERE connection = $organisation AND $keeps;
                    DELETE FROM {table} WHERE connection = $organisation;
                    UPDATE {table} SET connection = $organisation WHERE connection = $after;

                    """));
                command.Parameters.AddWithValue("$organisation", before.Organisation);
                command.Parameters.AddWithValue("$before", before.ToString());
                command.Parameters.AddWithValue("$after", after.ToString());
                command.Parameters.AddWithValue("$keeps", keepsBefore);
                command.ExecuteNonQuery();
                transaction.Commit();
                return null;
            },
            cancellationToken);
    }

    public Task ForgetNotificationKindAsync(string kind, CancellationToken cancellationToken = default) =>
        RunAsync<object?>(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM notification_seen WHERE kind = $kind; DELETE FROM notification_baselines WHERE kind = $kind";
                command.Parameters.AddWithValue("$kind", kind);
                command.ExecuteNonQuery();
                return null;
            },
            cancellationToken);

    /// <summary>For tests: how many notification keys <paramref name="connection"/> has, all kinds together.</summary>
    internal Task<long> CountNotificationKeysAsync(string connection, CancellationToken cancellationToken = default) =>
        RunAsync(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM notification_seen WHERE connection = $connection";
                command.Parameters.AddWithValue("$connection", connection);
                return (long)command.ExecuteScalar()!;
            },
            cancellationToken);
}
