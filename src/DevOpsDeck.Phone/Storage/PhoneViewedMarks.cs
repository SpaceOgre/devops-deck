using DevOpsDeck.App.Shared.Sync;
using Microsoft.Data.Sqlite;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// The phone's viewed marks, in the desktop's store (<see cref="SqliteSnapshotStore"/>) and by its rules, in a file of
/// their own that no backup takes. The file is opened for one call at a time: a mark is rare. Off (Remember the lists),
/// they are kept in memory only and the file is deleted.
/// </summary>
/// <remarks>
/// Calls and deletions go one after another, and a mark given before a deletion, or for a project that was removed,
/// stores nothing: nothing that was deleted comes back.
/// </remarks>
public sealed class PhoneViewedMarks : IViewedFileStore
{
    private readonly Lock _gate = new();
    private readonly string _folder;
    private readonly Dictionary<string, int> _removedAt = new(StringComparer.Ordinal);
    private InMemoryViewedFileStore _memory = new();

    // Goes up with every deletion: what is older than the deletion of what it writes to is dropped.
    private int _deletions;
    private int _wipedAt;

    // The projects the phone has, or null while that was not said.
    private HashSet<string>? _kept;

    public PhoneViewedMarks(string folder, bool isOn)
    {
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        try
        {
            Turn(isOn);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The quiet clean-up of a start: off, nothing reads the file, and the next start tries again.
        }
    }

    public bool IsOn { get; private set; }

    private string File => Path.Combine(_folder, "viewed.db");

    /// <summary>Ends when the last removal of projects has.</summary>
    internal Task Removal { get; private set; } = Task.CompletedTask;

    /// <summary>What a project's marks are kept under: removing the project removes what is under it.</summary>
    public static string ConnectionKey(string organisation, Guid project) => $"{organisation}|{project:N}";

    /// <summary>Off deletes the file, and throws when it cannot.</summary>
    public void Turn(bool on)
    {
        lock (_gate)
        {
            var was = IsOn;
            IsOn = on;
            if (on)
            {
                return;
            }

            if (was)
            {
                _wipedAt = ++_deletions;
            }

            DeleteFile();
        }
    }

    /// <summary>Removes every mark, and throws when the file cannot be deleted.</summary>
    internal void DeleteAll()
    {
        lock (_gate)
        {
            _wipedAt = ++_deletions;
            _memory = new();
            _kept = null;
            DeleteFile();
        }
    }

    /// <summary>Removes the marks of every project but these. What cannot be removed now is at the next start.</summary>
    internal void KeepOnly(IReadOnlyCollection<string> connections)
    {
        lock (_gate)
        {
            var kept = connections.ToHashSet(StringComparer.Ordinal);
            _deletions++;
            foreach (var gone in _kept?.Except(kept, StringComparer.Ordinal) ?? [])
            {
                _removedAt[gone] = _deletions;
            }

            _kept = kept;
        }

        // Not on the caller's thread: it is the app's start too, which opens no database.
        Removal = Task.Run(RemoveOthers);
    }

    /// <summary>The store for a mark given now, which is written later: what is deleted in between stays deleted.</summary>
    public IViewedFileStore AsOfNow()
    {
        lock (_gate)
        {
            return new Given(this, _deletions);
        }
    }

    public Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                lock (_gate)
                {
                    return !IsOn ? _memory.GetViewedFilesAsync(connection, pullRequest, cancellationToken).GetAwaiter().GetResult()
                        : !System.IO.File.Exists(File) ? []
                        : Use(store => store.GetViewedFilesAsync(connection, pullRequest, cancellationToken));
                }
            },
            cancellationToken);

    public Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> marks, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        AsOfNow().SetViewedFilesAsync(connection, pullRequest, marks, now, cancellationToken);

    public Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default) =>
        AsOfNow().ClearViewedFilesAsync(connection, pullRequest, paths, cancellationToken);

    private Task WriteAsync(string connection, int asOf, Func<IViewedFileStore, Task> write, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                lock (_gate)
                {
                    var isDeleted = _wipedAt > asOf
                        || (_removedAt.TryGetValue(connection, out var removed) && removed > asOf)
                        || _kept?.Contains(connection) == false;
                    if (isDeleted)
                    {
                        return;
                    }

                    if (!IsOn)
                    {
                        write(_memory).GetAwaiter().GetResult();
                        return;
                    }

                    _ = Use(async store =>
                    {
                        await write(store).ConfigureAwait(false);
                        return true;
                    });
                }
            },
            cancellationToken);

    private void RemoveOthers()
    {
        lock (_gate)
        {
            if (!IsOn || _kept is not { } kept || !System.IO.File.Exists(File))
            {
                return;
            }

            try
            {
                _ = Use(async store =>
                {
                    await store.KeepViewedFilesOfAsync(kept).ConfigureAwait(false);
                    return true;
                });
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                // The next start tries again.
            }
        }
    }

    // Waited for inside the gate, on the thread pool: the store never needs the caller's thread.
    private T Use<T>(Func<SqliteSnapshotStore, Task<T>> use)
    {
        using var store = SqliteSnapshotStore.Open(File, pooled: false);
        return use(store).GetAwaiter().GetResult();
    }

    private void DeleteFile()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Given(PhoneViewedMarks marks, int asOf) : IViewedFileStore
    {
        public Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default) =>
            marks.GetViewedFilesAsync(connection, pullRequest, cancellationToken);

        public Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> set, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            marks.WriteAsync(connection, asOf, store => store.SetViewedFilesAsync(connection, pullRequest, set, now, cancellationToken), cancellationToken);

        public Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default) =>
            marks.WriteAsync(connection, asOf, store => store.ClearViewedFilesAsync(connection, pullRequest, paths, cancellationToken), cancellationToken);
    }
}
