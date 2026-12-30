namespace DevOpsDeck.App.Shared.Sync;

/// <summary>The viewed marks' table: one row per (connection, pull request, path), with the blob marked and when.</summary>
public sealed partial class SqliteSnapshotStore
{
    public Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<ViewedFileMark>>(
            db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT path, blob, marked_at FROM viewed_files WHERE connection = $connection AND pull_request = $pr";
                command.Parameters.AddWithValue("$connection", connection);
                command.Parameters.AddWithValue("$pr", pullRequest);
                using var reader = command.ExecuteReader();
                var marks = new List<ViewedFileMark>();
                while (reader.Read())
                {
                    marks.Add(new ViewedFileMark(reader.GetString(0), reader.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))));
                }

                return marks;
            },
            cancellationToken);

    public Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> marks, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var copy = marks.ToList();
        return RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        INSERT INTO viewed_files (connection, pull_request, path, blob, marked_at) VALUES ($connection, $pr, $path, $blob, $at)
                        ON CONFLICT (connection, pull_request, path) DO UPDATE SET blob = excluded.blob, marked_at = excluded.marked_at
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$pr", pullRequest);
                    var path = command.Parameters.Add("$path", Microsoft.Data.Sqlite.SqliteType.Text);
                    var blob = command.Parameters.Add("$blob", Microsoft.Data.Sqlite.SqliteType.Text);
                    var at = command.Parameters.Add("$at", Microsoft.Data.Sqlite.SqliteType.Integer);
                    foreach (var mark in copy)
                    {
                        path.Value = mark.Path;
                        blob.Value = mark.Blob;
                        at.Value = mark.MarkedAt.ToUnixTimeMilliseconds();
                        command.ExecuteNonQuery();
                    }
                }

                using (var command = db.CreateCommand())
                {
                    command.CommandText =
                        """
                        DELETE FROM viewed_files WHERE connection = $connection AND marked_at < $expired;
                        DELETE FROM viewed_files WHERE rowid IN (
                            SELECT rowid FROM viewed_files WHERE connection = $connection
                            ORDER BY marked_at DESC, rowid DESC LIMIT -1 OFFSET $max);
                        """;
                    command.Parameters.AddWithValue("$connection", connection);
                    command.Parameters.AddWithValue("$expired", (now - IViewedFileStore.KeepFor).ToUnixTimeMilliseconds());
                    command.Parameters.AddWithValue("$max", IViewedFileStore.MaxMarks);
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return null;
            },
            cancellationToken);
    }

    /// <summary>Deletes the viewed marks of every connection but these.</summary>
    public Task KeepViewedFilesOfAsync(IReadOnlyCollection<string> connections, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connections);
        var kept = connections.ToList();
        return RunAsync<object?>(
            db =>
            {
                using var command = db.CreateCommand();
                var names = kept.Select((_, i) => "$kept" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
                command.CommandText = "PRAGMA secure_delete = ON; DELETE FROM viewed_files WHERE connection NOT IN (" + string.Join(", ", names) + ")";
                for (var i = 0; i < kept.Count; i++)
                {
                    command.Parameters.AddWithValue(names[i], kept[i]);
                }

                command.ExecuteNonQuery();
                return null;
            },
            cancellationToken);
    }

    public Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var copy = paths.ToList();
        return RunAsync<object?>(
            db =>
            {
                using var transaction = db.BeginTransaction();
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM viewed_files WHERE connection = $connection AND pull_request = $pr AND path = $path";
                command.Parameters.AddWithValue("$connection", connection);
                command.Parameters.AddWithValue("$pr", pullRequest);
                var path = command.Parameters.Add("$path", Microsoft.Data.Sqlite.SqliteType.Text);
                foreach (var value in copy)
                {
                    path.Value = value;
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return null;
            },
            cancellationToken);
    }
}
