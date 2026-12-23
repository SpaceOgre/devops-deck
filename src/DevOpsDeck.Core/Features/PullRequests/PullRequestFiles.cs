using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What happened to a file, in the words the Files tab uses.</summary>
public enum FileChangeKind
{
    Edited,
    Added,
    Deleted,
    Renamed,
}

/// <summary>A file the pull request changes.</summary>
/// <param name="Path">Its path from the repository's root, with a leading <c>/</c> as Azure DevOps sends it.</param>
/// <param name="Kind">What happened to it.</param>
/// <param name="OriginalPath">Its path before a rename, else null.</param>
/// <param name="ObjectId">The blob of its new side (the change's <c>item.objectId</c>), when Azure DevOps sent one.</param>
/// <param name="OriginalObjectId">The blob of its old side (<c>item.originalObjectId</c>), when sent.</param>
/// <param name="ChangeTrackingId">Azure DevOps's id for the file across iterations (a thread's <c>changeTrackingId</c>).</param>
public sealed record ChangedFile(
    string Path, FileChangeKind Kind, string? OriginalPath, string? ObjectId = null, string? OriginalObjectId = null, int ChangeTrackingId = 0)
{
    /// <summary>Set on a file of "Since my last review"; null in "All changes".</summary>
    public SinceReviewFile? Since { get; init; }

    /// <summary>The folder without the leading <c>/</c> (<c>src/Export</c>), or empty for the root.</summary>
    public string Folder
    {
        get
        {
            var trimmed = Path.TrimStart('/');
            var slash = trimmed.LastIndexOf('/');
            return slash < 0 ? string.Empty : trimmed[..slash];
        }
    }

    /// <summary>The file's name (<c>RetryBudget.cs</c>).</summary>
    public string Name
    {
        get
        {
            var slash = Path.LastIndexOf('/');
            return slash < 0 ? Path : Path[(slash + 1)..];
        }
    }
}

/// <summary>The files of the pull request's latest iteration, and how many of each kind.</summary>
/// <param name="Shown">Every file read, by folder then name (the tree shows them all).</param>
/// <param name="Read">How many files were read (at most <see cref="LoadPullRequestFiles.MaxRead"/>).</param>
/// <param name="MayHaveMore">Whether Azure DevOps has more than were read.</param>
/// <param name="Added">How many of those read were added.</param>
/// <param name="Edited">… edited.</param>
/// <param name="Deleted">… deleted.</param>
/// <param name="Renamed">… renamed (with or without edits).</param>
/// <param name="Versions">The iteration the files are of and its commits, which the diff viewer reads both sides at; null when unknown.</param>
public sealed record PullRequestFiles(
    IReadOnlyList<ChangedFile> Shown,
    int Read,
    bool MayHaveMore,
    int Added,
    int Edited,
    int Deleted,
    int Renamed,
    FileVersions? Versions = null)
{
    /// <summary>The pull request's iterations as read with its files; empty for a comparison's files.</summary>
    public IReadOnlyList<GitPullRequestIteration> Iterations { get; init; } = [];

    public static PullRequestFiles None { get; } = new([], 0, false, 0, 0, 0, 0);

    /// <summary>The tab's count: <c>12</c>, or <c>1000+</c> when there are more than were read.</summary>
    public string CountText => Read.ToString(CultureInfo.InvariantCulture) + (MayHaveMore ? "+" : string.Empty);

    /// <summary>The line above the list: <c>12 files · 4 added · 6 edited · 1 deleted · 1 renamed</c> (kinds with none left out).</summary>
    public string SummaryText
    {
        get
        {
            var parts = new List<string> { Read == 1 && !MayHaveMore ? "1 file" : $"{CountText} files" };
            AddPart(parts, Added, "added");
            AddPart(parts, Edited, "edited");
            AddPart(parts, Deleted, "deleted");
            AddPart(parts, Renamed, "renamed");
            return string.Join(" · ", parts) + (MayHaveMore ? " (of the first " + Read.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty);
        }
    }

    /// <summary>The line under the tree when Azure DevOps has more than were read: <c>More files than the 1000 read: …</c>, or null.</summary>
    public string? MoreText => MayHaveMore
        ? $"More files than the {Read.ToString(CultureInfo.InvariantCulture)} read: open them all in the browser"
        : null;


    private static void AddPart(List<string> parts, int count, string word)
    {
        if (count > 0)
        {
            parts.Add($"{count.ToString(CultureInfo.InvariantCulture)} {word}");
        }
    }
}

/// <summary>What a file of "Since my last review" is compared with.</summary>
/// <param name="BaseIteration">The iteration that was latest at the review: the left side.</param>
/// <param name="LatestIteration">The right side.</param>
/// <param name="InAllChanges">Whether "All changes" lists the file too (a comment on it is off when not).</param>
/// <param name="MarkId">What a viewed mark keeps for it, as in "All changes"; null when not listed there.</param>
/// <param name="MergedFrom">The target branch whose commits are part of the comparison, or null.</param>
public sealed record SinceReviewFile(int BaseIteration, int LatestIteration, bool InAllChanges, string? MarkId, string? MergedFrom)
{
    /// <summary>Whether "All changes" was cut at one page, so a file it does not list may still be part of it.</summary>
    public bool AllChangesCut { get; init; }

    /// <summary>The diff header's line.</summary>
    public string Text =>
        string.Create(CultureInfo.InvariantCulture, $"Since your last review: iteration {BaseIteration} → {LatestIteration}. Comment on the right side.")
        + (MergedFrom is { } branch ? $" {MergedText(branch)}" : string.Empty);

    /// <summary>The muted line when the two iterations do not share their common commit.</summary>
    public static string MergedText(string branch) => $"Includes changes merged from {branch} since then";
}

/// <summary>
/// The commits a diff reads by path: the latest iteration's source commit (the files' new side) and, in "All changes",
/// the first commit its source and target share (their old side, as the web's "All changes" compares); in "Since my last
/// review" (<paramref name="BaseIteration"/> above 0) the old side is that iteration's source commit. Each is null when
/// the iteration did not carry it.
/// </summary>
public sealed record FileVersions(int IterationId, string? SourceCommit, string? CommonCommit, int BaseIteration = 0);

/// <summary>
/// Reads the files of the selected pull request for the Files tab: its iterations (to find the latest), then one page
/// of that iteration's changes against the target branch. Two requests, read when the tab is first shown, never by a
/// list refresh.
/// </summary>
public static class LoadPullRequestFiles
{
    /// <summary>
    /// The most files read, and shown: one page (Azure DevOps allows 2000 per page; past it the tree says "or more", with a
    /// link to the browser).
    /// </summary>
    public const int MaxRead = 1000;

    public static async Task<PullRequestFiles> LoadAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var iterations = await connection.Git.ListIterationsAsync(connection.Project, pr.RepositoryId, pr.Id, cancellationToken);
        if (iterations.Count == 0)
        {
            return PullRequestFiles.None;
        }

        var latest = iterations.MaxBy(i => i.Id)!;
        var changes = await connection.Git.GetIterationChangesAsync(connection.Project, pr.RepositoryId, pr.Id, latest.Id, MaxRead, 0, cancellationToken);
        return Map(changes, new FileVersions(latest.Id, latest.SourceRefCommit?.CommitId, latest.CommonRefCommit?.CommitId)) with { Iterations = iterations };
    }

    /// <summary>
    /// The files the latest iteration of <paramref name="all"/> changes since <paramref name="since"/>: one page of
    /// <c>$compareTo</c> changes, or none without a request when nothing was pushed since. One request at most.
    /// </summary>
    public static async Task<PullRequestFiles> SinceAsync(
        ActiveConnection connection, PullRequestSnapshot pr, PullRequestFiles all, GitPullRequestIteration since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(since);
        var latest = all.Iterations.MaxBy(i => i.Id)!;
        var changes = since.Id >= latest.Id
            ? new GitPullRequestIterationChanges([], 0, 0)
            : await connection.Git.GetIterationChangesSinceAsync(connection.Project, pr.RepositoryId, pr.Id, latest.Id, since.Id, MaxRead, cancellationToken);
        return MapSince(changes, all, since, pr.TargetBranch);
    }

    /// <summary>
    /// Maps a comparison's changes: each file knows what "All changes" says of it, so a viewed mark and a new comment are
    /// the same from both.
    /// </summary>
    public static PullRequestFiles MapSince(GitPullRequestIterationChanges changes, PullRequestFiles all, GitPullRequestIteration since, string targetBranch)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(since);
        var latest = all.Iterations.MaxBy(i => i.Id)!;
        var merged = since.CommonRefCommit?.CommitId is { } before && latest.CommonRefCommit?.CommitId is { } now && before != now
            ? GitRefs.Branch(targetBranch)
            : null;
        var inAll = all.Shown.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var mapped = Map(changes, new FileVersions(latest.Id, latest.SourceRefCommit?.CommitId, since.SourceRefCommit?.CommitId, since.Id));
        return mapped with
        {
            Iterations = all.Iterations,
            Shown = [.. mapped.Shown.Select(f => inAll.TryGetValue(f.Path, out var whole)
                ? f with { ChangeTrackingId = whole.ChangeTrackingId, Since = new(since.Id, latest.Id, true, FileViewedMarks.BlobOf(whole), merged) }
                : f with { Since = new(since.Id, latest.Id, false, null, merged) { AllChangesCut = all.MayHaveMore } })],
        };
    }

    /// <summary>
    /// Maps one page of changes: folders left out, a path listed twice taken once, sorted by folder then name (ignoring
    /// case), counted by kind.
    /// </summary>
    public static PullRequestFiles Map(GitPullRequestIterationChanges changes, FileVersions? versions = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var files = (changes.ChangeEntries ?? [])
            .Where(c => c.Item is { IsFolder: false, Path: { Length: > 0 } })
            .Select(c => new ChangedFile(
                c.Item!.Path!,
                Kind(c.ChangeType),
                string.IsNullOrEmpty(c.OriginalPath) ? null : c.OriginalPath,
                c.Item.ObjectId,
                c.Item.OriginalObjectId,
                c.ChangeTrackingId))
            .GroupBy(f => f.Path, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(f => f.Folder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new PullRequestFiles(
            files,
            files.Count,
            changes.NextSkip > 0 || changes.NextTop > 0,
            files.Count(f => f.Kind == FileChangeKind.Added),
            files.Count(f => f.Kind == FileChangeKind.Edited),
            files.Count(f => f.Kind == FileChangeKind.Deleted),
            files.Count(f => f.Kind == FileChangeKind.Renamed),
            versions);
    }

    /// <summary>
    /// The kind a change shows as: delete wins, then rename (<c>"edit, rename"</c> is a renamed file with edits), then
    /// add; anything else (edit, encoding, property, ...) is an edit.
    /// </summary>
    public static FileChangeKind Kind(VersionControlChangeType type) =>
        type.HasFlag(VersionControlChangeType.Delete) ? FileChangeKind.Deleted
        : type.HasFlag(VersionControlChangeType.Rename) || type.HasFlag(VersionControlChangeType.SourceRename) ? FileChangeKind.Renamed
        : type.HasFlag(VersionControlChangeType.Add) || type.HasFlag(VersionControlChangeType.Undelete) ? FileChangeKind.Added
        : FileChangeKind.Edited;

    /// <summary>
    /// The pull request's files view in the browser, at <paramref name="path"/> when given:
    /// <c>…/pullrequest/4821?_a=files&amp;path=/src/Retry.cs</c>.
    /// </summary>
    public static Uri FilesUrl(ActiveConnection connection, PullRequestSnapshot pr, string? path)
    {
        var page = PullRequestAddress.Url(connection, pr).AbsoluteUri;
        return new Uri(path is null ? $"{page}?_a=files" : $"{page}?_a=files&path={Uri.EscapeDataString(path)}");
    }
}
