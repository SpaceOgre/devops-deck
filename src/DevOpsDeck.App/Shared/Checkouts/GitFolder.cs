namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>What reading a folder as a clone found.</summary>
public enum GitFolderState
{
    Ok,

    /// <summary>The folder does not exist.</summary>
    Missing,

    /// <summary>The folder has no <c>.git</c>.</summary>
    NotGit,

    /// <summary>Its <c>.git</c> could not be read, or is in a format the app does not know.</summary>
    Unreadable,

    /// <summary>The drive did not answer in time.</summary>
    TooSlow,
}

/// <summary>A folder read as a clone: its state and, when <see cref="GitFolderState.Ok"/>, what it holds.</summary>
public sealed record GitRead(GitFolderState State, GitFolder? Folder = null, string? ErrorType = null);

/// <summary>A worktree of a clone, or its main folder: where it is and its branch (null: none, or unknown).</summary>
public sealed record GitWorktree(string Folder, string? Branch, bool IsDetached);

/// <summary>
/// A clone read without running git: <c>.git</c> as a folder or as a <c>gitdir:</c> file (worktrees, submodules),
/// <c>commondir</c>, the remotes of the shared <c>config</c>, <c>HEAD</c>, and loose refs or <c>packed-refs</c>.
/// <c>include</c>, <c>insteadOf</c> and reftable repositories are not followed: what cannot be told is unknown (null).
/// </summary>
/// <param name="Root">The folder.</param>
/// <param name="CommonDir">The git folder shared by the clone and its worktrees.</param>
/// <param name="Branch">The branch checked out, without <c>refs/heads/</c>; null when detached or unknown.</param>
/// <param name="IsDetached">HEAD names a commit, not a branch.</param>
/// <param name="Remotes">The remotes' URLs, <c>origin</c> first.</param>
public sealed record GitFolder(string Root, string GitDir, string CommonDir, string? Branch, bool IsDetached, IReadOnlyList<string> Remotes)
{
    private const int MaxWorktrees = 200;

    private const int MaxRemotes = 100;

    private const int MaxHeadBytes = 4096;

    public static GitRead Read(ICheckoutFiles files, string folder)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            if (!Path.IsPathFullyQualified(folder) || !files.DirectoryExists(folder))
            {
                return new GitRead(GitFolderState.Missing);
            }

            var dotGit = Path.Join(folder, ".git");
            if (!LocalPaths.Reachable(files, dotGit, folder))
            {
                return new GitRead(GitFolderState.Unreadable);
            }

            string gitDir;
            if (files.DirectoryExists(dotGit))
            {
                gitDir = dotGit;
            }
            else if (!files.FileExists(dotGit))
            {
                return new GitRead(GitFolderState.NotGit);
            }
            else if (GitDirOf(files, dotGit, folder, folder) is { } named && files.DirectoryExists(named))
            {
                gitDir = named;
            }
            else
            {
                return new GitRead(GitFolderState.Unreadable);
            }

            var commonDir = gitDir;
            if (Text(files, Path.Join(gitDir, "commondir"), folder)?.Trim() is { Length: > 0 } common
                && !LocalPaths.TryFromGit(files, common, gitDir, folder, out commonDir))
            {
                return new GitRead(GitFolderState.Unreadable);
            }

            if (Text(files, Path.Join(commonDir, "config"), folder) is not { } config || Head(files, gitDir, folder) is not { } head)
            {
                return new GitRead(GitFolderState.Unreadable);
            }

            var (branch, detached) = ParseHead(head);
            return new GitRead(GitFolderState.Ok, new GitFolder(folder, gitDir, commonDir, branch, detached, ParseRemotes(config)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new GitRead(GitFolderState.Unreadable, ErrorType: ex.GetType().Name);
        }
    }

    /// <summary>
    /// The clone's worktrees and its main folder, this one among them; a worktree whose folder is gone is left out, and one
    /// that cannot be read too.
    /// </summary>
    public IReadOnlyList<GitWorktree> Worktrees(ICheckoutFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var found = new List<GitWorktree> { new(Root, Branch, IsDetached) };
        // Each on its own: one that cannot be read does not hide the others.
        Passing(() =>
        {
            if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(CommonDir)), ".git", StringComparison.OrdinalIgnoreCase)
                && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(CommonDir)) is { } main)
            {
                Add(files, found, main, CommonDir);
            }
        });
        Passing(() =>
        {
            var worktrees = Path.Join(CommonDir, "worktrees");
            if (!LocalPaths.Reachable(files, worktrees, Root) || !files.DirectoryExists(worktrees))
            {
                return;
            }

            foreach (var entry in files.Directories(worktrees).Take(MaxWorktrees))
            {
                Passing(() =>
                {
                    if (Text(files, Path.Join(entry, "gitdir"), Root)?.Trim() is { Length: > 0 } named
                        && LocalPaths.TryFromGit(files, named, entry, Root, out var dotGit)
                        && Path.GetDirectoryName(dotGit) is { } folder
                        && PointsBack(files, folder, entry))
                    {
                        Add(files, found, folder, entry);
                    }
                });
            }
        });

        return found;
    }

    // What cannot be read is passed over; what was found so far stands.
    private static void Passing(Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
    }

    /// <summary>HEAD's commit, from a loose ref or <c>packed-refs</c>; null when it cannot be told.</summary>
    public string? Commit(ICheckoutFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            var head = Head(files, GitDir, Root);
            if (head is null || !head.StartsWith("ref: ", StringComparison.Ordinal))
            {
                return IsObjectId(head) ? head : null;
            }

            var reference = head[5..].Trim();
            if (!reference.StartsWith("refs/heads/", StringComparison.Ordinal) || reference.Contains("..", StringComparison.Ordinal))
            {
                return null;
            }

            if (Text(files, Path.Join(CommonDir, reference), Root)?.Trim() is { } loose)
            {
                return IsObjectId(loose) ? loose : null;
            }

            foreach (var line in (Text(files, Path.Join(CommonDir, "packed-refs"), Root, 32 << 20) ?? string.Empty).Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
                if (space > 0 && trimmed[(space + 1)..] == reference && IsObjectId(trimmed[..space]))
                {
                    return trimmed[..space];
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // A file inside .git, read only once it, and every link on the way to it, is known to stay off the network.
    private static string? Text(ICheckoutFiles files, string path, string linked, long maxBytes = 1 << 20) =>
        LocalPaths.Reachable(files, path, linked) ? files.ReadText(path, maxBytes) : null;

    // HEAD's first line; a longer file than any HEAD is not read.
    private static string? Head(ICheckoutFiles files, string gitDir, string linked) =>
        Text(files, Path.Join(gitDir, "HEAD"), linked, MaxHeadBytes)?.Split('\n')[0].Trim();

    private void Add(ICheckoutFiles files, List<GitWorktree> found, string folder, string gitDir)
    {
        var full = Path.TrimEndingDirectorySeparator(LocalPaths.Full(folder));
        if (found.Any(w => string.Equals(Path.TrimEndingDirectorySeparator(LocalPaths.Full(w.Folder)), full, StringComparison.OrdinalIgnoreCase))
            || !files.DirectoryExists(full) || Head(files, gitDir, Root) is not { } head)
        {
            return;
        }

        var (branch, detached) = ParseHead(head);
        found.Add(new GitWorktree(full, branch, detached));
    }

    // Only a folder whose own .git file names this entry is its worktree: the entry's text alone could name any folder.
    // Both are compared with their links resolved: the clone may have been linked through a junction.
    private bool PointsBack(ICheckoutFiles files, string folder, string entry)
    {
        var dotGit = Path.Join(folder, ".git");
        return LocalPaths.Reachable(files, dotGit, Root) && files.FileExists(dotGit)
            && GitDirOf(files, dotGit, folder, Root) is { } named
            && LocalPaths.TryResolveLinks(files, named, Root, out var pointed)
            && LocalPaths.TryResolveLinks(files, entry, Root, out var own)
            && LocalPaths.SameFolder.Equals(pointed, own);
    }

    private static string? GitDirOf(ICheckoutFiles files, string dotGit, string folder, string linked)
    {
        var line = files.ReadText(dotGit)?.Split('\n')[0].Trim();
        return line is not null && line.StartsWith("gitdir:", StringComparison.Ordinal) && line["gitdir:".Length..].Trim() is { Length: > 0 } path
            && LocalPaths.TryFromGit(files, path, folder, linked, out var full)
            ? full
            : null;
    }

    private static (string? Branch, bool Detached) ParseHead(string head)
    {
        head = head.Trim();
        if (head.StartsWith("ref: refs/heads/", StringComparison.Ordinal))
        {
            var branch = head["ref: refs/heads/".Length..].Trim();

            // A reftable repository keeps a placeholder here: its real HEAD is not readable.
            return (branch is "" or ".invalid" || LocalPaths.IsDeceptive(branch) ? null : branch, false);
        }

        return (null, IsObjectId(head));
    }

    private static bool IsObjectId(string? text) => text is { Length: 40 or 64 } && text.All(char.IsAsciiHexDigit);

    // [remote "name"] url = … of git's config format.
    private static List<string> ParseRemotes(string config)
    {
        var remotes = new List<(string Name, string Url)>();
        string? remote = null;
        foreach (var raw in config.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                var open = line.IndexOf('"', StringComparison.Ordinal);
                var close = line.LastIndexOf('"');
                remote = open > 0 && close > open && line[1..open].Trim().Equals("remote", StringComparison.OrdinalIgnoreCase)
                    ? line[(open + 1)..close]
                    : null;
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (remote is not null && equals > 0 && line[..equals].Trim().Equals("url", StringComparison.OrdinalIgnoreCase)
                && remotes.Count < MaxRemotes && !remotes.Any(r => r.Name == remote))
            {
                remotes.Add((remote, Value(line[(equals + 1)..])));
            }
        }

        return [.. remotes.OrderByDescending(r => r.Name == "origin").Select(r => r.Url)];
    }

    private static string Value(string text)
    {
        text = text.Trim();
        if (text.Length > 1 && text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 0 ? text[1..end] : text[1..];
        }

        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] is '#' or ';' && char.IsWhiteSpace(text[i - 1]))
            {
                return text[..i].TrimEnd();
            }
        }

        return text;
    }
}
