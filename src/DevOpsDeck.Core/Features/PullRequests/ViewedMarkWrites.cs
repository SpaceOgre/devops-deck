using System.Globalization;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// How both apps read and write viewed marks. Where they are kept is the <see cref="IViewedFileStore"/> alone: to keep
/// them somewhere else, such as where Azure DevOps's web keeps them, write another one.
/// </summary>
/// <param name="store">Where the marks are kept.</param>
public sealed class ViewedMarkWrites(IViewedFileStore store)
{
    /// <summary>A pull request's key in the store: its repository and id, unique in the organisation.</summary>
    public static string Key(Guid repository, int pullRequest) =>
        repository.ToString() + "/" + pullRequest.ToString(CultureInfo.InvariantCulture);

    /// <summary>The writes so far: complete once every mark given is stored or given up.</summary>
    public Task Done { get; private set; } = Task.CompletedTask;

    /// <summary>The marks of a pull request, after what is still being written.</summary>
    public async Task<IReadOnlyList<ViewedFileMark>> ReadAsync(string connection, string pullRequest, CancellationToken cancellationToken = default)
    {
        await Done;
        return await store.GetViewedFilesAsync(connection, pullRequest, cancellationToken);
    }

    /// <summary>
    /// Stores what <see cref="FileViewedMarks.Set"/> gave, after the writes before it, so marking and clearing a file
    /// quickly is stored in that order. A store that cannot be written leaves the mark for this run only.
    /// </summary>
    public void Write(string connection, string pullRequest, (IReadOnlyList<ViewedFileMark> Set, IReadOnlyList<string> Cleared) change, DateTimeOffset now) =>
        Done = WriteAsync(Done, store.AsOfNow(), connection, pullRequest, change, now);

    private static async Task WriteAsync(Task before, IViewedFileStore to, string connection, string pullRequest, (IReadOnlyList<ViewedFileMark> Set, IReadOnlyList<string> Cleared) change, DateTimeOffset now)
    {
        await before;
        try
        {
            if (change.Set.Count > 0)
            {
                await to.SetViewedFilesAsync(connection, pullRequest, change.Set, now);
            }

            if (change.Cleared.Count > 0)
            {
                await to.ClearViewedFilesAsync(connection, pullRequest, change.Cleared);
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException
            or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // The store is closing (the app exits) or cannot be written.
        }
    }
}
