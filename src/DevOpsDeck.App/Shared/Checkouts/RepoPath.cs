namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// A path Azure DevOps sends (<c>/src/a.cs</c>) made into a file inside a linked folder, or refused. A pull request's
/// author controls these paths: a way out of the folder (<c>..</c>, an absolute or network path, a drive, a stream, a
/// link or junction leading out), a device name, a name Windows would change, and characters that make a name show as
/// another are all refused. A link is followed by its text, and refused before anything outside the folder is asked about.
/// </summary>
public static class RepoPath
{
    private static readonly string[] _devices =
    [
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    ];

    /// <summary>The file's full path, when <paramref name="repositoryPath"/> stays inside <paramref name="root"/> by its text.</summary>
    public static bool TryResolve(string root, string repositoryPath, out string full)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(repositoryPath);
        full = string.Empty;
        if (!Path.IsPathFullyQualified(root) || repositoryPath.Length < 2 || repositoryPath[0] != '/' || repositoryPath[1] == '/')
        {
            return false;
        }

        var segments = repositoryPath[1..].Split('/');
        if (!segments.All(IsSafe))
        {
            return false;
        }

        // The segments are safe: joining them is all it takes, with nothing asked of the disk.
        var rootFull = LocalPaths.Full(root);
        var candidate = Path.Join([rootFull, .. segments]);
        if (!IsInside(rootFull, candidate))
        {
            return false;
        }

        full = candidate;
        return true;
    }

    /// <summary>
    /// As <see cref="TryResolve(string, string, out string)"/>, and refuses a path through a link or junction that leads
    /// out of the folder. Reads the disk.
    /// </summary>
    public static bool TryResolve(ICheckoutFiles files, string root, string repositoryPath, out string full)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (!TryResolve(root, repositoryPath, out full))
        {
            return false;
        }

        // The linked folder is the user's: it may itself be a link, and a target inside where it leads is inside.
        var folder = LocalPaths.Full(root);
        var realRoot = files.LinkTarget(folder) is { } own ? LocalPaths.Full(own, Path.GetDirectoryName(folder) ?? folder) : folder;
        if (!LocalPaths.Follow(files, folder, full, target => IsAllowed(folder, target) || IsAllowed(realRoot, target), realRoot))
        {
            full = string.Empty;
            return false;
        }

        return true;
    }

    // A link's target: the folder itself or inside it, by names that would be accepted in a pull request's path.
    private static bool IsAllowed(string root, string target)
    {
        if (LocalPaths.IsNetwork(target) && !LocalPaths.IsNetwork(root))
        {
            return false;
        }

        var bare = Path.TrimEndingDirectorySeparator(target);
        return string.Equals(bare, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)
            || (IsInside(root, bare) && bare[Prefix(root).Length..].Split(Path.DirectorySeparatorChar).All(IsSafe));
    }

    private static string Prefix(string root) => Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

    // Both are full already (LocalPaths.Full, or safe segments joined to one that is).
    private static bool IsInside(string root, string candidate) => candidate.StartsWith(Prefix(root), StringComparison.OrdinalIgnoreCase);

    private static bool IsSafe(string segment)
    {
        if (segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' ') || segment.StartsWith('-')
            || segment.Contains('\\', StringComparison.Ordinal) || segment.Contains(':', StringComparison.Ordinal) || LocalPaths.IsDeceptive(segment))
        {
            return false;
        }

        var stem = segment.Split('.')[0].TrimEnd(' ');
        return !_devices.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }
}
