namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>A clone found under a search folder: its folder and remotes.</summary>
public sealed record FoundClone(GitFolder Folder);

/// <summary>What a search found, and whether it stopped at its limit.</summary>
public sealed record CloneSearch(IReadOnlyList<FoundClone> Clones, bool HitLimit);

/// <summary>
/// "Search your folders": looks only under the folders the user names, at most <see cref="MaxDepth"/> levels deep, stops at a
/// folder with <c>.git</c>, skips <c>node_modules</c>, <c>bin</c>, <c>obj</c>, hidden folders and links, and visits at
/// most <see cref="MaxFolders"/> folders. Run it off the UI thread; it can be cancelled.
/// </summary>
public static class CloneFinder
{
    public const int MaxDepth = 3;

    public const int MaxFolders = 5000;

    private static readonly string[] _skipped = ["node_modules", "bin", "obj"];

    public static CloneSearch Find(ICheckoutFiles files, IEnumerable<string> searchFolders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(searchFolders);
        var clones = new List<FoundClone>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Folder, int Depth)>(searchFolders.Where(Path.IsPathFullyQualified).Select(f => (LocalPaths.Full(f), 0)));
        var found = queue.Count;
        var hitLimit = false;
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folder, depth) = queue.Dequeue();
            if (!seen.Add(Path.TrimEndingDirectorySeparator(folder)))
            {
                continue;
            }

            try
            {
                if (!files.DirectoryExists(folder))
                {
                    continue;
                }

                var dotGit = Path.Join(folder, ".git");
                // A link is left to GitFolder.Read, which checks where it leads before asking about it.
                if (files.LinkTarget(dotGit) is not null || files.DirectoryExists(dotGit) || files.FileExists(dotGit))
                {
                    if (GitFolder.Read(files, folder) is { State: GitFolderState.Ok, Folder: { } clone })
                    {
                        clones.Add(new FoundClone(clone));
                    }

                    continue;
                }

                if (depth >= MaxDepth)
                {
                    continue;
                }

                foreach (var child in files.Directories(folder))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        // Only whether it is a link: where it leads is never asked.
                        if (_skipped.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)
                            || files.IsHidden(child) || files.LinkTarget(child) is not null)
                        {
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    // The limit counts what waits too.
                    if (found == MaxFolders)
                    {
                        hitLimit = true;
                        break;
                    }

                    found++;
                    queue.Enqueue((child, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read is passed over.
            }
        }

        return new CloneSearch(clones, hitLimit);
    }
}
