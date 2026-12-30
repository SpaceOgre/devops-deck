using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Whether a file is marked viewed.</summary>
public enum FileViewedState
{
    /// <summary>Not marked.</summary>
    NotViewed,

    /// <summary>Marked, and the file is as it was then.</summary>
    Viewed,

    /// <summary>Marked, but a later push changed the file: it counts as not viewed.</summary>
    ChangedSinceViewed,
}

/// <summary>
/// The selected pull request's viewed marks, kept on this machine (<see cref="IViewedFileStore"/>): each file's path with
/// what it was when marked (<see cref="BlobOf"/>), so a file a later push changed shows as changed since viewed and
/// counts as not viewed. No Avalonia types.
/// </summary>
public sealed class FileViewedMarks
{
    private readonly Dictionary<string, string> _blobs = new(StringComparer.Ordinal);

    /// <summary>How many files are marked (whatever they are now).</summary>
    public int Count => _blobs.Count;

    /// <summary>
    /// What a file is, for a mark: its new side's blob id; a deleted file has none, so <c>deleted:</c> and its old side's
    /// id; a file Azure DevOps sent without ids <c>unknown</c> (its later changes cannot be told).
    /// </summary>
    public static string BlobOf(ChangedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Since?.MarkId is { } whole ? whole
            : file.ObjectId is { Length: > 0 } id ? id
            : file.Kind == FileChangeKind.Deleted ? "deleted:" + file.OriginalObjectId
            : "unknown";
    }

    /// <summary>Whether <paramref name="file"/> is marked, and as it is now.</summary>
    public FileViewedState StateOf(ChangedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return !_blobs.TryGetValue(file.Path, out var blob) ? FileViewedState.NotViewed
            : string.Equals(blob, BlobOf(file), StringComparison.Ordinal) ? FileViewedState.Viewed
            : FileViewedState.ChangedSinceViewed;
    }

    /// <summary>
    /// The next file after <paramref name="path"/> that is not viewed, going round <paramref name="files"/> in the order
    /// they are shown, or null when no other one is left.
    /// </summary>
    public ChangedFile? NextNotViewed(IReadOnlyList<ChangedFile> files, string? path)
    {
        ArgumentNullException.ThrowIfNull(files);
        var at = -1;
        for (var i = 0; path is not null && i < files.Count && at < 0; i++)
        {
            at = files[i].Path == path ? i : -1;
        }

        for (var i = 1; i <= files.Count; i++)
        {
            var file = files[(at + i + files.Count) % files.Count];
            if (!IsViewed(file) && (at < 0 || i < files.Count))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>Viewed and unchanged since.</summary>
    public bool IsViewed(ChangedFile file) => StateOf(file) == FileViewedState.Viewed;

    /// <summary>The marks read from the store, in place of any held.</summary>
    public void Replace(IEnumerable<ViewedFileMark> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        _blobs.Clear();
        foreach (var mark in marks)
        {
            _blobs[mark.Path] = mark.Blob;
        }
    }

    /// <summary>Forgets every mark held (another pull request).</summary>
    public void Clear() => _blobs.Clear();

    /// <summary>
    /// Marks <paramref name="files"/> viewed (as they are now) or not; gives what the store must write: the marks set and
    /// the paths cleared.
    /// </summary>
    public (IReadOnlyList<ViewedFileMark> Set, IReadOnlyList<string> Cleared) Set(IEnumerable<ChangedFile> files, bool viewed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(files);
        var set = new List<ViewedFileMark>();
        var cleared = new List<string>();
        foreach (var file in files)
        {
            if (viewed)
            {
                var blob = BlobOf(file);
                _blobs[file.Path] = blob;
                set.Add(new ViewedFileMark(file.Path, blob, now));
            }
            else if (_blobs.Remove(file.Path))
            {
                cleared.Add(file.Path);
            }
        }

        return (set, cleared);
    }
}
