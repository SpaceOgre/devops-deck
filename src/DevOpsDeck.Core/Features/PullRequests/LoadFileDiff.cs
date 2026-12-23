using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What the diff viewer can show of a file.</summary>
public enum FileDiffState
{
    /// <summary>The diff, line by line.</summary>
    Shown,

    /// <summary>A side is not text (a NUL byte in its start): no diff, only a line saying so.</summary>
    Binary,

    /// <summary>A side is over <see cref="LoadFileDiff.MaxBytes"/> or <see cref="LoadFileDiff.MaxLines"/>: no diff.</summary>
    TooLarge,

    /// <summary>A side cannot be read: Azure DevOps sent neither its blob nor the iteration's commit.</summary>
    Unavailable,
}

/// <summary>A file's diff as read: the diff and its colours when it can be shown, else why not; and the notes above it.</summary>
/// <param name="File">The file.</param>
/// <param name="State">Whether a diff is shown.</param>
/// <param name="Diff">The diff, when shown.</param>
/// <param name="OldTokens">The old side's syntax colours, one array per line; null: none (no grammar, or over the cap).</param>
/// <param name="NewTokens">The new side's.</param>
/// <param name="Reason">Why no diff is shown, in a sentence (with the size), or null.</param>
/// <param name="Notes">Lines above the diff: line endings or encoding changed, a side read as Latin-1, colours off.</param>
/// <param name="Requests">How many requests reading it took (tests and the pull request's description).</param>
public sealed record LoadedFileDiff(
    ChangedFile File,
    FileDiffState State,
    FileDiff? Diff,
    IReadOnlyList<SyntaxToken[]>? OldTokens,
    IReadOnlyList<SyntaxToken[]>? NewTokens,
    string? Reason,
    IReadOnlyList<string> Notes,
    int Requests);

/// <summary>
/// Reads both sides of a changed file and compares them, for the diff viewer. The new side is the change's blob
/// (<c>item.objectId</c>, Blobs - Get), else the file at the iteration's source commit (Items - Get); the old side is
/// <c>item.originalObjectId</c>, else the file at the iteration's common commit, by its old path when renamed. An added
/// file has no old side, a deleted one no new side. Both sides are read at once, each at most <see cref="MaxBytes"/>
/// (a larger one is not read past that: the diff is not shown and says why). Comparing and colouring run off the UI
/// thread. Nothing is cached here: the view model keeps the last few files.
/// </summary>
public static class LoadFileDiff
{
    /// <summary>The most bytes read of a side. The web's own diff stops summarising at 0.5 MB and cuts files at 5 MB.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>The most lines a side may have to be compared.</summary>
    public const int MaxLines = 20_000;

    /// <summary>The most lines a side may have to get syntax colours (tokenising is the slow part; past this the diff shows in one colour).</summary>
    public const int MaxColouredLines = 10_000;

    /// <summary>The most characters a side may have to get syntax colours.</summary>
    public const int MaxColouredChars = 600_000;

    public static async Task<LoadedFileDiff> LoadAsync(
        ActiveConnection connection, PullRequestSnapshot pr, ChangedFile file, FileVersions? versions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(file);
        var git = connection.Git;
        var project = connection.Project;
        var requests = 0;

        Task<byte[]?>? Read(string? objectId, string? path, string? commit)
        {
            if (GitClient.IsObjectId(objectId))
            {
                requests++;
                return git.GetBlobAsync(project, pr.RepositoryId, objectId!, MaxBytes, cancellationToken);
            }

            if (path is not null && GitClient.IsObjectId(commit))
            {
                requests++;
                return git.GetItemContentAsync(project, pr.RepositoryId, path!, commit!, MaxBytes, cancellationToken);
            }

            return null;
        }

        var newRead = file.Kind == FileChangeKind.Deleted ? Task.FromResult<byte[]?>([]) : Read(file.ObjectId, file.Path, versions?.SourceCommit);
        var oldRead = file.Kind == FileChangeKind.Added ? Task.FromResult<byte[]?>([]) : Read(file.OriginalObjectId, file.OriginalPath ?? file.Path, versions?.CommonCommit);
        if (newRead is null || oldRead is null)
        {
            return new LoadedFileDiff(file, FileDiffState.Unavailable, null, null, null,
                $"Azure DevOps sent no version of the {(newRead is null ? "new" : "old")} side of this file, so its diff cannot be shown here.", [], requests);
        }

        var both = await Task.WhenAll(oldRead, newRead);
        var (oldBytes, newBytes) = (both[0], both[1]);
        if (oldBytes is null || newBytes is null)
        {
            return new LoadedFileDiff(file, FileDiffState.TooLarge, null, null, null,
                $"The {(newBytes is null ? "new" : "old")} side is larger than {Size(MaxBytes)}, so its diff is not shown here. Open in browser shows it.", [], requests);
        }

        var deleted = file.Kind == FileChangeKind.Deleted;
        var added = file.Kind == FileChangeKind.Added;
        return await Task.Run(() => Compare(file, added ? null : oldBytes, deleted ? null : newBytes, requests, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Compares two sides' bytes (null: the side does not exist) and colours them: the part that runs off the UI thread.
    /// </summary>
    public static LoadedFileDiff Compare(ChangedFile file, byte[]? oldBytes, byte[]? newBytes, int requests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var oldText = oldBytes is null ? DiffText.Empty : DiffText.Read(oldBytes);
        var newText = newBytes is null ? DiffText.Empty : DiffText.Read(newBytes);
        if (oldText.IsBinary || newText.IsBinary)
        {
            var size = newBytes ?? oldBytes ?? [];
            return new LoadedFileDiff(file, FileDiffState.Binary, null, null, null,
                $"This is a binary file ({Size(size.Length)}), so there is no text diff to show. Open in browser shows it.", [], requests);
        }

        if (oldText.Lines.Count > MaxLines || newText.Lines.Count > MaxLines)
        {
            var lines = Math.Max(oldText.Lines.Count, newText.Lines.Count);
            return new LoadedFileDiff(file, FileDiffState.TooLarge, null, null, null,
                $"A side has {lines.ToString("N0", CultureInfo.InvariantCulture)} lines, more than the {MaxLines.ToString("N0", CultureInfo.InvariantCulture)} the diff viewer compares, so its diff is not shown here. Open in browser shows it.", [], requests);
        }

        var diff = FileDiff.Compute(oldText, newText, cancellationToken);
        var notes = new List<string>();
        if (diff.LineEndingNote is { } endings)
        {
            notes.Add(endings);
        }

        if (diff.EncodingNote is { } encoding)
        {
            notes.Add(encoding);
        }

        if (oldText.Encoding == TextEncodingKind.Latin1 || newText.Encoding == TextEncodingKind.Latin1)
        {
            notes.Add("Not valid UTF-8 and no byte order mark: read as Latin-1, so some characters may show wrong.");
        }

        IReadOnlyList<SyntaxToken[]>? oldTokens = null;
        IReadOnlyList<SyntaxToken[]>? newTokens = null;
        if (CodeLanguages.IdOfPath(file.Path) is { } language)
        {
            if (Colourable(oldText) && Colourable(newText))
            {
                oldTokens = oldText.Lines.Count == 0 ? [] : CodeTokenizer.Shared.TokenizeFile(language, oldText.Lines, cancellationToken);
                newTokens = newText.Lines.Count == 0 ? [] : CodeTokenizer.Shared.TokenizeFile(language, newText.Lines, cancellationToken);
            }
            else
            {
                notes.Add($"No syntax colours: a side is over {MaxColouredLines.ToString("N0", CultureInfo.InvariantCulture)} lines.");
            }
        }

        return new LoadedFileDiff(file, FileDiffState.Shown, diff, oldTokens, newTokens, null, notes, requests);
    }

    /// <summary>Whether <paramref name="text"/> is small enough for syntax colours.</summary>
    public static bool Colourable(DiffText text)
    {
        if (text.Lines.Count > MaxColouredLines)
        {
            return false;
        }

        long chars = 0;
        foreach (var line in text.Lines)
        {
            chars += line.Length + 1;
        }

        return chars <= MaxColouredChars;
    }

    /// <summary>A size in words: <c>1 MB</c>, <c>340 KB</c>, <c>812 bytes</c>.</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{(bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture)} MB",
        >= 1024 => $"{(bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture)} KB",
        1 => "1 byte",
        _ => $"{bytes.ToString(CultureInfo.InvariantCulture)} bytes",
    };
}
