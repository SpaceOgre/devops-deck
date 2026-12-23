using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One commit's changed files, as its diff reads them.</summary>
/// <param name="Files">The files (the tree and "3 of 9"), with the commit and its first parent as their two sides (<see cref="FileVersions"/>).</param>
/// <param name="Parents">The commit's parents: two or more on a merge commit, none on a root commit.</param>
public sealed record CommitFiles(PullRequestFiles Files, IReadOnlyList<string> Parents)
{
    /// <summary>
    /// The changes Azure DevOps listed, folders included: what <c>changeCount</c> caps (assumed). As many as were asked
    /// for means the list may have been cut.
    /// </summary>
    public int Listed { get; init; }

    /// <summary>Azure DevOps said the commit has too many changes to list (<c>commitTooManyChanges</c>).</summary>
    public bool TooMany { get; init; }

    /// <summary>A merge commit: its changes are against its first parent.</summary>
    public bool IsMerge => Parents.Count > 1;

    /// <summary>The parent the files are compared with, or null on a root commit.</summary>
    public string? FirstParent => Parents.Count > 0 ? Parents[0] : null;
}

/// <summary>
/// Reads one commit of a pull request for its diff: Commits - Get with its changes (<c>changeCount</c>
/// <see cref="LoadPullRequestFiles.MaxRead"/>), one request, only when the commit is opened. Each file's sides are then
/// read as the Files diff reads them (<see cref="LoadFileDiff"/>): by blob when the change names one, else by path at a
/// commit, the new side at the commit and the old side at its first parent.
/// </summary>
public static class LoadCommitFiles
{
    public static async Task<CommitFiles> LoadAsync(ActiveConnection connection, PullRequestSnapshot pr, string commitId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var commit = await connection.Git.GetCommitAsync(connection.Project, pr.RepositoryId, commitId, LoadPullRequestFiles.MaxRead, cancellationToken);
        return Map(commit, commitId);
    }

    /// <summary>
    /// Maps a commit's changes as the Files tab maps an iteration's (folders left out, a path once, by folder then name).
    /// <see cref="PullRequestFiles.MayHaveMore"/> means the list Azure DevOps gave may be cut: it listed as many changes
    /// as were asked for (counted as listed, folders included, since that is what the cap counts), or it said the commit
    /// has too many. A cap lower than asked, applied without saying so, would go unnoticed (see quirks.md).
    /// </summary>
    public static CommitFiles Map(GitCommit commit, string commitId)
    {
        ArgumentNullException.ThrowIfNull(commit);
        var parents = (commit.Parents ?? []).Where(p => !string.IsNullOrEmpty(p)).ToList();
        var changes = commit.Changes ?? [];
        var mapped = LoadPullRequestFiles.Map(
            new GitPullRequestIterationChanges(
                [.. changes.Select((c, i) => new GitPullRequestChange(i + 1, 0, c.ChangeType, c.Item, c.OriginalPath))],
                0,
                0),
            new FileVersions(0, commit.CommitId ?? commitId, parents.Count > 0 ? parents[0] : null));
        var more = changes.Count >= LoadPullRequestFiles.MaxRead || commit.CommitTooManyChanges;
        return new CommitFiles(mapped with { MayHaveMore = more }, parents) { Listed = changes.Count, TooMany = commit.CommitTooManyChanges };
    }
}

/// <summary>
/// One commit of the selected pull request opened in the pane (Enter or a click on the Commits tab): its header (short
/// id, first line of the message, author, date; a merge commit says it is compared with its first parent), its changed
/// files as the Files tab's tree, and a file's diff in the same viewer. Comment threads and viewed marks belong to the
/// pull request's iterations, so neither shows here and Comment on line is off. The pane owns it
/// (<see cref="PullRequestDetailViewModel.CommitDiff"/>); this holds its state and texts. No Avalonia types.
/// </summary>
public sealed partial class CommitDiffViewModel : ObservableObject, IDisposable
{
    /// <summary>Why Comment on line is off in a commit's diff, the one line its header shows.</summary>
    public const string CommentsOffText =
        "Comments are off on one commit's diff: threads belong to the pull request's iterations. Comment on the Files tab.";

    public CommitDiffViewModel(FileTreeViewModel fileTree, FileDiffViewModel fileDiff)
    {
        FileTree = fileTree ?? throw new ArgumentNullException(nameof(fileTree));
        FileDiff = fileDiff ?? throw new ArgumentNullException(nameof(fileDiff));
        Files.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(NoFilesText));
        };
    }

    /// <summary>The read of the commit's changes.</summary>
    public SelectionLoad Files { get; } = new();

    /// <summary>The commit's files as a tree (no viewed marks, no thread counts).</summary>
    public FileTreeViewModel FileTree { get; }

    /// <summary>A file's diff against the commit's first parent.</summary>
    public FileDiffViewModel FileDiff { get; }

    /// <summary>The commit opened, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShortId), nameof(Message), nameof(BylineText), nameof(ToolTip))]
    public partial PullRequestCommit? Commit { get; private set; }

    /// <summary>The pull request it belongs to (<c>!4821</c>), for the scope line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeText))]
    public partial int PullRequestId { get; private set; }

    /// <summary>Its files as read, or null while read (or failed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText), nameof(MergeText), nameof(MoreText), nameof(NoFilesText), nameof(IsMerge))]
    public partial CommitFiles? Loaded { get; private set; }

    /// <summary>Why the commit cannot be read here (its id is not a commit id), shown as the error line; null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error), nameof(NoFilesText))]
    public partial string? Refused { get; private set; }

    /// <summary>When the commit was opened (its date's line is written against it).</summary>
    public DateTimeOffset Now { get; private set; }

    public string ShortId => Commit?.ShortId ?? string.Empty;

    public string Message => Commit?.Message ?? string.Empty;

    /// <summary>The full id and the message's first line.</summary>
    public string ToolTip => Commit is { } c ? $"{c.Id}: {c.Message}" : string.Empty;

    /// <summary><c>Alex Example · 2026-12-14 09:05 (25 min ago)</c>: who wrote it and when (UTC).</summary>
    public string BylineText => Commit is not { } c
        ? string.Empty
        : c.Date is { } date
            ? $"{c.Author} · {date.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC ({TimeText.Age(date, Now)} ago)"
            : c.Author;

    /// <summary>That this is one commit, not the pull request's whole change.</summary>
    public string ScopeText => $"One commit of !{PullRequestId.ToString(CultureInfo.InvariantCulture)}, not the pull request's whole change";

    public bool IsMerge => Loaded?.IsMerge == true;

    /// <summary>On a merge commit: <c>A merge commit: compared with its first parent, 84a51684 (it has 2 parents).</c></summary>
    /// <summary>On a merge commit with no change listed: <c>A merge commit (it has 2 parents).</c> Nothing is compared then.</summary>
    public string? MergeText => Loaded is { IsMerge: true, FirstParent: { } first } loaded
        ? loaded.Files.Read == 0
            ? $"A merge commit (it has {loaded.Parents.Count.ToString(CultureInfo.InvariantCulture)} parents)."
            : $"A merge commit: compared with its first parent, {Short(first)} (it has {loaded.Parents.Count.ToString(CultureInfo.InvariantCulture)} parents)."
        : null;

    /// <summary>The kinds of its files: <c>5 files · 2 added · 1 edited · 1 deleted · 1 renamed</c>.</summary>
    public string? SummaryText => Loaded is { Files.Read: > 0 } loaded ? loaded.Files.SummaryText : null;

    /// <summary>When the list Azure DevOps gave may be cut (<see cref="CommitFiles"/>): says why, and where to see all.</summary>
    public string? MoreText => Loaded is { Files.MayHaveMore: true } loaded
        ? loaded.TooMany
            ? $"Azure DevOps says this commit has too many changes to list; {FileCount(loaded.Files.Read)} shown. Open the commit in the browser to see all."
            : $"Azure DevOps listed {loaded.Listed.ToString(CultureInfo.InvariantCulture)} changes, as many as asked for, so there may be more than the {FileCount(loaded.Files.Read)} shown. Open the commit in the browser to see all."
        : null;

    /// <summary>No file listed: on a merge commit that says only what Azure DevOps listed (whether it lists a merge's changes is not known).</summary>
    public string? NoFilesText => Loaded is { Files.Read: 0 } loaded && !Files.IsLoading && Error is null
        ? loaded.IsMerge
            ? "Azure DevOps listed no change for this merge commit, so nothing is compared here. Open it in the browser to see what it merged."
            : "This commit changes no file."
        : null;

    public bool IsLoading => Files.IsLoading;

    public string? Error => Refused ?? Files.Error;

    /// <summary>The commit and its pull request, as opened (null while nothing is).</summary>
    internal void SetCommit(PullRequestCommit? commit, int pullRequestId, DateTimeOffset now)
    {
        Now = now;
        PullRequestId = pullRequestId;
        Commit = commit;
        OnPropertyChanged(nameof(BylineText));
    }

    /// <summary>Its files, once read.</summary>
    internal void SetLoaded(CommitFiles? loaded) => Loaded = loaded;

    /// <summary>Why it cannot be read here, or null.</summary>
    internal void SetRefused(string? reason) => Refused = reason;

    public void Dispose()
    {
        Files.Dispose();
        FileDiff.Dispose();
    }

    private static string Short(string id) => id.Length > 8 ? id[..8] : id;

    private static string FileCount(int count) => count == 1 ? "1 file" : $"{count.ToString(CultureInfo.InvariantCulture)} files";
}
