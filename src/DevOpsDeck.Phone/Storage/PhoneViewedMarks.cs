using DevOpsDeck.App.Shared.Sync;
using Microsoft.Data.Sqlite;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// The phone's viewed marks, in the desktop's store (<see cref="SqliteSnapshotStore"/>) and by its rules, in a file of
/// their own that no backup takes. The file is opened for one call at a time: a mark is rare. Off (Remember the lists),
/// they are kept in memory only and the file is deleted.
/// </summary>
public sealed class PhoneViewedMarks : IViewedFileStore
{
    private readonly string _folder;
    private InMemoryViewedFileStore _memory = new();

    public PhoneViewedMarks(string folder, bool isOn)
    {
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        Turn(isOn);
    }

    public bool IsOn { get; private set; }

    private string File => Path.Combine(_folder, "viewed.db");

    /// <summary>What a project's marks are kept under: removing the project removes what is under it.</summary>
    public static string ConnectionKey(string organisation, Guid project) => $"{organisation}|{project:N}";

    public void Turn(bool on)
    {
        IsOn = on;
        if (!on)
        {
            DeleteFile();
        }
    }

    public Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default) =>
        !IsOn ? _memory.GetViewedFilesAsync(connection, pullRequest, cancellationToken)
        : !System.IO.File.Exists(File) ? Task.FromResult<IReadOnlyList<ViewedFileMark>>([])
        : UseAsync(store => store.GetViewedFilesAsync(connection, pullRequest, cancellationToken));

    public Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> marks, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        !IsOn ? _memory.SetViewedFilesAsync(connection, pullRequest, marks, now, cancellationToken)
        : UseAsync(async store =>
        {
            await store.SetViewedFilesAsync(connection, pullRequest, marks, now, cancellationToken);
            return true;
        });

    public Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default) =>
        !IsOn ? _memory.ClearViewedFilesAsync(connection, pullRequest, paths, cancellationToken)
        : UseAsync(async store =>
        {
            await store.ClearViewedFilesAsync(connection, pullRequest, paths, cancellationToken);
            return true;
        });

    /// <summary>Ends when the last removal has.</summary>
    internal Task Removal { get; private set; } = Task.CompletedTask;

    /// <summary>Removes the marks of every project but these.</summary>
    internal void KeepOnly(IReadOnlyCollection<string> connections) => Removal = KeepOnlyAsync(connections);

    private async Task KeepOnlyAsync(IReadOnlyCollection<string> connections)
    {
        // What is in memory is of this run; a project that is gone is not asked for again.
        if (connections.Count == 0)
        {
            _memory = new();
            DeleteFile();
            return;
        }

        if (!IsOn || !System.IO.File.Exists(File))
        {
            return;
        }

        try
        {
            await UseAsync(async store =>
            {
                await store.KeepViewedFilesOfAsync(connections);
                return true;
            });
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }

    private async Task<T> UseAsync<T>(Func<SqliteSnapshotStore, Task<T>> use)
    {
        using var store = SqliteSnapshotStore.Open(File, pooled: false);
        return await use(store);
    }

    private void DeleteFile()
    {
        try
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A call has it open. Off, nothing reads it; the next start tries again.
        }
    }
}
