using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// The checks a path passes before the disk is asked anything about it, when its text was written by someone else (a
/// <c>.git</c> file, a link, a pull request): asking about a network path makes Windows connect to that server, and may
/// offer it the user's credentials. Links are followed one hop at a time by their text, each hop checked before anything
/// is asked about what it names.
/// </summary>
public static class LocalPaths
{
    private const int MaxHops = 40;

    /// <summary>Folders as the user writes them, compared: either slash and a trailing one the same, case ignored on Windows.</summary>
    public static IEqualityComparer<string> SameFolder { get; } = new FolderComparer();

    /// <summary>A UNC, device or NT object path: <c>\\server\share</c>, <c>\\?\…</c>, <c>\\.\…</c>, <c>\??\…</c>, in either slash.</summary>
    public static bool IsNetwork(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return (path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/') || path.StartsWith(@"\??\", StringComparison.Ordinal);
    }

    /// <summary>
    /// <paramref name="path"/> made full and free of <c>.</c> and <c>..</c> by its text alone, against
    /// <paramref name="baseFolder"/> when it is relative. Never <c>Path.GetFullPath</c>: on Windows that asks the disk about
    /// a path holding <c>~</c>, through any link on the way. Throws <see cref="ArgumentException"/> for a path it cannot make
    /// full (relative without a base, or <c>C:name</c>).
    /// </summary>
    public static string Full(string path, string? baseFolder = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var text = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(text))
        {
            if (baseFolder is null || (Path.IsPathRooted(text) && text[0] != Path.DirectorySeparatorChar))
            {
                throw new ArgumentException("Not a full path.", nameof(path));
            }

            text = Path.IsPathRooted(text)
                ? Path.Join(Path.TrimEndingDirectorySeparator(Path.GetPathRoot(baseFolder)!), text)
                : Path.Join(baseFolder, text);
            text = text.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        }

        var root = Path.GetPathRoot(text) ?? string.Empty;
        var segments = new List<string>();
        foreach (var segment in text[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }
            }
            else if (segment != ".")
            {
                segments.Add(segment);
            }
        }

        return segments.Count == 0 ? root : Path.Join(root, string.Join(Path.DirectorySeparatorChar, segments));
    }

    /// <summary>
    /// Whether a segment other than <c>.</c> and <c>..</c> ends in a dot or a space. Windows drops those from a name, but not
    /// from one behind <c>\\?\</c>, so a check and the open after it could look at two different files.
    /// </summary>
    public static bool HasTrimmedName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path[(Path.GetPathRoot(path)?.Length ?? 0)..]
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Any(s => s is not ("." or "..") && s[^1] is '.' or ' ');
    }

    /// <summary>
    /// Whether <c>..</c> comes after a name. Off Windows that goes up from where the name leads, a link followed, not back
    /// over it as <see cref="Full"/> reads it.
    /// </summary>
    public static bool StepsBackFromAName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipWhile(s => s is "." or "..").Contains("..");
    }

    /// <summary>
    /// <paramref name="full"/> with every link on the way to it resolved, from the drive or share down, so two names of one
    /// file can be compared. False when a link leads where <see cref="Reachable"/> would not go.
    /// </summary>
    public static bool TryResolveLinks(ICheckoutFiles files, string full, string linked, out string resolved)
    {
        resolved = string.Empty;
        return (!IsNetwork(full) || OnSameShare(full, linked))
            && Walk(files, Path.GetPathRoot(full) ?? string.Empty, full, target => !IsNetwork(target) || OnSameShare(target, linked), null, out resolved);
    }

    /// <summary>Text that can make a name read as another: control, format (direction marks) and line separators.</summary>
    public static bool IsDeceptive(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsControl(rune)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A path read from inside <c>.git</c>, made full and safe to ask about: not on the network (unless the linked folder
    /// <paramref name="linked"/> is on that same share), also through any link on the way. The raw text is checked first,
    /// since making a path full can itself ask the disk.
    /// </summary>
    public static bool TryFromGit(ICheckoutFiles files, string raw, string baseFolder, string linked, out string full)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(raw);
        full = string.Empty;
        // A network text on another share than the linked folder's goes no further, wherever that folder is.
        if ((IsNetwork(raw) && !OnSameShare(raw, linked)) || (OperatingSystem.IsWindows() && HasTrimmedName(raw)))
        {
            return false;
        }

        var path = Full(raw, baseFolder);
        if (!Reachable(files, path, linked))
        {
            return false;
        }

        full = path;
        return true;
    }

    /// <summary>Whether <paramref name="full"/> and every link on the way to it stay off the network (or on the linked folder's share).</summary>
    public static bool Reachable(ICheckoutFiles files, string full, string linked) =>
        (!IsNetwork(full) || OnSameShare(full, linked))
        && Follow(files, linked, full, target => !IsNetwork(target) || OnSameShare(target, linked));

    /// <summary>
    /// Walks <paramref name="full"/> from the deepest folder it shares with <paramref name="trusted"/>, following each
    /// link by its text. False at the first target <paramref name="allowed"/> refuses, before anything is asked about it,
    /// and after <see cref="MaxHops"/> hops (a loop).
    /// </summary>
    public static bool Follow(ICheckoutFiles files, string trusted, string full, Func<string, bool> allowed, string? alsoTrusted = null) =>
        Walk(files, trusted, full, allowed, alsoTrusted, out _);

    private static bool Walk(
        ICheckoutFiles files, string trusted, string full, Func<string, bool> allowed, string? alsoTrusted, out string reached)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(trusted);
        ArgumentNullException.ThrowIfNull(full);
        ArgumentNullException.ThrowIfNull(allowed);
        reached = string.Empty;
        if (OperatingSystem.IsWindows() && HasTrimmedName(full))
        {
            return false;
        }

        var hops = 0;
        var (at, pending) = Split(trusted, full);
        while (pending.Count > 0)
        {
            var next = Path.Join(at, pending.Dequeue());
            if (files.LinkTarget(next) is not { } target)
            {
                at = next;
                continue;
            }

            // The text first: a relative target is made full against the link's folder, never a network one.
            if (++hops > MaxHops || (IsNetwork(target) && !allowed(target))
                || (OperatingSystem.IsWindows() ? HasTrimmedName(target) : StepsBackFromAName(target)))
            {
                return false;
            }

            var resolved = Full(target, at);
            if (!allowed(resolved))
            {
                return false;
            }

            var within = alsoTrusted is not null && IsSameOrInside(alsoTrusted, resolved) ? alsoTrusted : trusted;
            var (start, inside) = Split(within, resolved);
            foreach (var segment in pending)
            {
                inside.Enqueue(segment);
            }

            (at, pending) = (start, inside);
        }

        reached = at;
        return true;
    }

    private sealed class FolderComparer : IEqualityComparer<string>
    {
        private static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        public bool Equals(string? x, string? y) => x is null || y is null ? x == y : Comparer.Equals(Normalise(x), Normalise(y));

        public int GetHashCode(string obj) => Comparer.GetHashCode(Normalise(obj));

        private static string Normalise(string folder)
        {
            var path = OperatingSystem.IsWindows() ? folder.Replace('/', '\\') : folder;
            return Path.TrimEndingDirectorySeparator(path);
        }
    }

    private static (string Start, Queue<string> Segments) Split(string trusted, string full)
    {
        var start = Path.TrimEndingDirectorySeparator(trusted);
        while (start is not null && !IsSameOrInside(start, full))
        {
            start = Path.GetDirectoryName(start);
        }

        start ??= Path.GetPathRoot(full) ?? string.Empty;
        var rest = full.Length > start.Length ? full[start.Length..] : string.Empty;
        return (start, new Queue<string>(rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)));
    }

    private static bool IsSameOrInside(string folder, string path) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path.Length == folder.Length || Path.EndsInDirectorySeparator(folder) || path[folder.Length] == Path.DirectorySeparatorChar);

    private static bool OnSameShare(string path, string linked) =>
        IsNetwork(path) && IsNetwork(linked)
        && !path.StartsWith(@"\??\", StringComparison.Ordinal)
        && Path.GetPathRoot(path) is { Length: > 0 } share
        && string.Equals(Path.TrimEndingDirectorySeparator(share), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(linked) ?? string.Empty), StringComparison.OrdinalIgnoreCase);
}
