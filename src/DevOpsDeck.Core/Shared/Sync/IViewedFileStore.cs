namespace DevOpsDeck.App.Shared.Sync;

/// <summary>A file marked viewed: its path, the blob it had when marked (so a later push shows as changed) and when.</summary>
/// <param name="Path">The file's path in the pull request, as Azure DevOps sends it (<c>/src/Retry.cs</c>).</param>
/// <param name="Blob">What the file was when marked (its new side's object id, or a marker for a deleted file).</param>
/// <param name="MarkedAt">When it was marked.</param>
public sealed record ViewedFileMark(string Path, string Blob, DateTimeOffset MarkedAt);

/// <summary>
/// The files the user marked viewed in a pull request, kept on this machine only: Azure DevOps's own "Mark as reviewed"
/// has no documented REST API. Kept in <c>snapshots.db</c> per connection and pull request, so
/// <see cref="ISnapshotStore.DeleteConnectionAsync"/> (disconnect, another organisation, Clear stored lists) deletes them
/// with the rest; never in settings or a profile. Every write ages marks out by <see cref="KeepFor"/> and keeps at most
/// <see cref="MaxMarks"/> per connection (the oldest go first).
/// </summary>
public interface IViewedFileStore
{
    /// <summary>A mark not renewed for this long goes (a pull request is usually completed well within it).</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    /// <summary>The most marks kept per connection: 20 pull requests of 1,000 files, at about 100 bytes each.</summary>
    public const int MaxMarks = 20_000;

    /// <summary>The marks of <paramref name="pullRequest"/> (<c>{repository id}/{pull request id}</c>).</summary>
    Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default);

    /// <summary>
    /// The store to write a mark given now with, however much later. A store that deletes marks on its own answers one
    /// that writes nothing once they are deleted.
    /// </summary>
    IViewedFileStore AsOfNow() => this;

    /// <summary>
    /// Marks <paramref name="marks"/> viewed (replacing a mark of the same path), then deletes the connection's marks
    /// older than <see cref="KeepFor"/> before <paramref name="now"/> and the oldest past <see cref="MaxMarks"/>.
    /// </summary>
    Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> marks, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Takes the marks of <paramref name="paths"/> away.</summary>
    Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default);
}

/// <summary>The viewed marks in memory (tests, and an app built without a database), with the same rules.</summary>
public sealed class InMemoryViewedFileStore : IViewedFileStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Connection, string PullRequest, string Path), ViewedFileMark> _marks = [];

    /// <summary>How many marks are kept, every connection together.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _marks.Count;
            }
        }
    }

    public Task<IReadOnlyList<ViewedFileMark>> GetViewedFilesAsync(string connection, string pullRequest, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ViewedFileMark>>(
                [.. _marks.Where(m => m.Key.Connection == connection && m.Key.PullRequest == pullRequest).Select(m => m.Value)]);
        }
    }

    public Task SetViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<ViewedFileMark> marks, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(marks);
        lock (_lock)
        {
            foreach (var mark in marks)
            {
                _marks[(connection, pullRequest, mark.Path)] = mark;
            }

            var expired = now - IViewedFileStore.KeepFor;
            var ofConnection = _marks.Where(m => m.Key.Connection == connection).OrderByDescending(m => m.Value.MarkedAt).ToList();
            foreach (var (key, mark) in ofConnection.Select((m, i) => (m.Key, i < IViewedFileStore.MaxMarks ? m.Value : null)))
            {
                if (mark is null || mark.MarkedAt < expired)
                {
                    _marks.Remove(key);
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task ClearViewedFilesAsync(string connection, string pullRequest, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        lock (_lock)
        {
            foreach (var path in paths)
            {
                _marks.Remove((connection, pullRequest, path));
            }
        }

        return Task.CompletedTask;
    }
}
