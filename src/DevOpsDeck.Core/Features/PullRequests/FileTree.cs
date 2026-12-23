namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A folder of a pull request's changed files, as the file tree shows it. A chain of folders that each hold one folder
/// and no file is one folder here (<c>services/orders/src</c>), as VS Code and Azure DevOps show it.
/// </summary>
public sealed class FileTreeFolder
{
    private readonly List<FileTreeFolder> _folders = [];
    private readonly List<ChangedFile> _files = [];

    internal FileTreeFolder(string path, string name, FileTreeFolder? parent)
    {
        Path = path;
        Name = name;
        Parent = parent;
    }

    /// <summary>The folder's path from the repository's root, without a leading <c>/</c> (<c>src/Export</c>); empty for the root.</summary>
    public string Path { get; internal set; }

    /// <summary>What the row says: the folder's name, or a chain of names joined by <c>/</c>.</summary>
    public string Name { get; internal set; }

    /// <summary>The folder it is in; null for the root.</summary>
    public FileTreeFolder? Parent { get; }

    /// <summary>How deep it is: 0 for a folder of the root (the root itself is not shown).</summary>
    public int Depth { get; internal set; }

    /// <summary>Its folders, by name (ignoring case).</summary>
    public IReadOnlyList<FileTreeFolder> Folders => _folders;

    /// <summary>Its files, by name (ignoring case).</summary>
    public IReadOnlyList<ChangedFile> Files => _files;

    /// <summary>How many files are under it, at any depth.</summary>
    public int FileCount { get; internal set; }

    internal List<FileTreeFolder> FolderList => _folders;

    internal List<ChangedFile> FileList => _files;
}

/// <summary>One row of the tree as shown: a folder or a file, at a depth.</summary>
/// <param name="Depth">0 for what sits in the repository's root.</param>
/// <param name="Folder">The folder, or null on a file's row.</param>
/// <param name="File">The file, or null on a folder's row.</param>
public readonly record struct FileTreeEntry(int Depth, FileTreeFolder? Folder, ChangedFile? File)
{
    /// <summary>The row's key: <c>d:src/Export</c> for a folder, <c>f:/src/Export/Retry.cs</c> for a file.</summary>
    public string Key => Folder is { } folder ? FileTree.FolderKey(folder.Path) : FileTree.FileKey(File!.Path);
}

/// <summary>What sits under a folder: its files, those with unresolved threads (counted by thread), and those viewed.</summary>
public readonly record struct FileTreeTotals(int Files, int Unresolved, int Viewed);

/// <summary>
/// The changed files of a pull request as a tree of folders, built from their paths: folders first, then files, each by
/// name (ignoring case), as VS Code and Azure DevOps list them; folder chains compacted (<see cref="FileTreeFolder"/>).
/// Which folders are collapsed is not the tree's: <see cref="Visible"/> takes it. No Avalonia types.
/// </summary>
public sealed class FileTree
{
    /// <summary>
    /// Up to this many files every folder starts expanded; with more, every folder starts collapsed except those that
    /// hold the open (or first) file (<see cref="InitialCollapsed"/>). 200 files expanded is about 250 rows: a few
    /// screens to scroll, still faster than opening folders one by one; past that the folders are the overview.
    /// </summary>
    public const int ExpandedUpTo = 200;

    private readonly Dictionary<string, FileTreeFolder> _byPath;
    private readonly Dictionary<string, FileTreeFolder> _folderOfFile;

    private FileTree(FileTreeFolder root, List<ChangedFile> files, Dictionary<string, FileTreeFolder> byPath, Dictionary<string, FileTreeFolder> folderOfFile)
    {
        Root = root;
        Files = files;
        _byPath = byPath;
        _folderOfFile = folderOfFile;
    }

    /// <summary>A tree without files.</summary>
    public static FileTree Empty { get; } = Build([]);

    /// <summary>The repository's root (not shown as a row).</summary>
    public FileTreeFolder Root { get; }

    /// <summary>Every file in the tree's order (depth first, folders first): the order F8 and "3 of 9" follow.</summary>
    public IReadOnlyList<ChangedFile> Files { get; }

    /// <summary>Every folder shown (compacted), in the tree's order.</summary>
    public IEnumerable<FileTreeFolder> Folders => Walk(Root).Skip(1);

    /// <summary>The key of a folder's row.</summary>
    public static string FolderKey(string path) => "d:" + path;

    /// <summary>The key of a file's row.</summary>
    public static string FileKey(string path) => "f:" + path;

    /// <summary>
    /// Builds the tree of <paramref name="files"/> (a path listed twice is taken once: the first). Folder chains with one
    /// folder and no file are one folder.
    /// </summary>
    public static FileTree Build(IEnumerable<ChangedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var root = new FileTreeFolder(string.Empty, string.Empty, null);
        var nodes = new Dictionary<string, FileTreeFolder>(StringComparer.Ordinal) { [string.Empty] = root };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (!seen.Add(file.Path))
            {
                continue;
            }

            var folder = root;
            var path = string.Empty;
            foreach (var part in file.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                path = path.Length == 0 ? part : path + "/" + part;
                if (!nodes.TryGetValue(path, out var child))
                {
                    child = new FileTreeFolder(path, part, folder);
                    folder.FolderList.Add(child);
                    nodes[path] = child;
                }

                folder = child;
            }

            folder.FileList.Add(file);
        }

        Compact(root);
        var byPath = new Dictionary<string, FileTreeFolder>(StringComparer.Ordinal);
        var folderOfFile = new Dictionary<string, FileTreeFolder>(StringComparer.Ordinal);
        var ordered = new List<ChangedFile>();
        Finish(root, -1, byPath, folderOfFile, ordered);
        return new FileTree(root, ordered, byPath, folderOfFile);
    }

    /// <summary>The folder (as shown) with <paramref name="path"/>, or null.</summary>
    public FileTreeFolder? FolderAt(string path) => _byPath.GetValueOrDefault(path);

    /// <summary>The folder (as shown) that holds the file at <paramref name="path"/>: the root for a file in the root; null when not in the tree.</summary>
    public FileTreeFolder? FolderOf(string path) => _folderOfFile.GetValueOrDefault(path);

    /// <summary>The folders (as shown) that hold the file at <paramref name="path"/>, outermost first; none when not in the tree.</summary>
    public IReadOnlyList<FileTreeFolder> AncestorsOf(string path)
    {
        var list = new List<FileTreeFolder>();
        for (var folder = FolderOf(path); folder is { Parent: not null }; folder = folder.Parent)
        {
            list.Add(folder);
        }

        list.Reverse();
        return list;
    }

    /// <summary>
    /// Which folders start collapsed: none up to <see cref="ExpandedUpTo"/> files; beyond, every folder except those
    /// that hold <paramref name="openPath"/> (the open file, else the first in the tree's order).
    /// </summary>
    public HashSet<string> InitialCollapsed(string? openPath)
    {
        var collapsed = new HashSet<string>(StringComparer.Ordinal);
        if (Files.Count <= ExpandedUpTo)
        {
            return collapsed;
        }

        var keep = AncestorsOf(openPath is not null && FolderOf(openPath) is not null ? openPath : Files[0].Path).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var folder in Folders)
        {
            if (!keep.Contains(folder.Path))
            {
                collapsed.Add(folder.Path);
            }
        }

        return collapsed;
    }

    /// <summary>
    /// The rows shown, in order. A folder in <paramref name="collapsed"/> shows without its contents. With
    /// <paramref name="include"/>, only the files it accepts show, with the folders that hold them (a folder with none
    /// left is left out); with <paramref name="expandAll"/> (a filter typed) every folder shows its contents.
    /// </summary>
    public IReadOnlyList<FileTreeEntry> Visible(IReadOnlySet<string> collapsed, Func<ChangedFile, bool>? include = null, bool expandAll = false)
    {
        ArgumentNullException.ThrowIfNull(collapsed);
        var rows = new List<FileTreeEntry>();
        var kept = include is null ? null : Keeps(Root, include, new Dictionary<FileTreeFolder, bool>());
        AddRows(Root, collapsed, include, kept, expandAll, rows);
        return rows;
    }

    /// <summary>
    /// What is under each folder (by path; the root under the empty path): its files, its unresolved threads and its
    /// viewed files, from <paramref name="unresolved"/> and <paramref name="viewed"/>.
    /// </summary>
    public IReadOnlyDictionary<string, FileTreeTotals> Totals(Func<ChangedFile, int> unresolved, Func<ChangedFile, bool> viewed)
    {
        ArgumentNullException.ThrowIfNull(unresolved);
        ArgumentNullException.ThrowIfNull(viewed);
        var totals = new Dictionary<string, FileTreeTotals>(StringComparer.Ordinal);
        Sum(Root, unresolved, viewed, totals);
        return totals;
    }

    /// <summary>The words of a filter: split on white space, empty when none.</summary>
    public static string[] Words(string? filter) =>
        string.IsNullOrWhiteSpace(filter) ? [] : filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether every word is somewhere in the file's path (or its path before a rename), ignoring case.</summary>
    public static bool Matches(ChangedFile file, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(words);
        foreach (var word in words)
        {
            if (!file.Path.Contains(word, StringComparison.OrdinalIgnoreCase)
                && file.OriginalPath?.Contains(word, StringComparison.OrdinalIgnoreCase) != true)
            {
                return false;
            }
        }

        return true;
    }

    // A folder (not the root) that holds one folder and no file takes that folder's place, name joined: repeatedly.
    private static void Compact(FileTreeFolder folder)
    {
        for (var i = 0; i < folder.FolderList.Count; i++)
        {
            var child = folder.FolderList[i];
            while (child.FileList.Count == 0 && child.FolderList.Count == 1)
            {
                var only = child.FolderList[0];
                var merged = new FileTreeFolder(only.Path, child.Name + "/" + only.Name, folder);
                merged.FolderList.AddRange(only.FolderList.Select(f => Reparent(f, merged)));
                merged.FileList.AddRange(only.FileList);
                child = merged;
            }

            folder.FolderList[i] = child;
            Compact(child);
        }
    }

    // A folder moved under a merged one keeps everything but its parent.
    private static FileTreeFolder Reparent(FileTreeFolder folder, FileTreeFolder parent)
    {
        var moved = new FileTreeFolder(folder.Path, folder.Name, parent);
        moved.FolderList.AddRange(folder.FolderList.Select(f => Reparent(f, moved)));
        moved.FileList.AddRange(folder.FileList);
        return moved;
    }

    // Sorts, sets depths and counts, and records every folder and file, in the tree's order.
    private static void Finish(FileTreeFolder folder, int depth, Dictionary<string, FileTreeFolder> byPath, Dictionary<string, FileTreeFolder> folderOfFile, List<ChangedFile> ordered)
    {
        folder.Depth = depth;
        folder.FolderList.Sort((a, b) => CompareNames(a.Name, b.Name));
        folder.FileList.Sort((a, b) => CompareNames(a.Name, b.Name));
        byPath[folder.Path] = folder;
        var count = folder.FileList.Count;
        foreach (var child in folder.FolderList)
        {
            Finish(child, depth + 1, byPath, folderOfFile, ordered);
            count += child.FileCount;
        }

        foreach (var file in folder.FileList)
        {
            folderOfFile[file.Path] = folder;
            ordered.Add(file);
        }

        folder.FileCount = count;
    }

    private static int CompareNames(string a, string b)
    {
        var ignoringCase = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        return ignoringCase != 0 ? ignoringCase : string.CompareOrdinal(a, b);
    }

    private static IEnumerable<FileTreeFolder> Walk(FileTreeFolder folder)
    {
        yield return folder;
        foreach (var child in folder.Folders)
        {
            foreach (var inner in Walk(child))
            {
                yield return inner;
            }
        }
    }

    // Whether a folder holds a file the filter keeps (memoised for the walk).
    private static Dictionary<FileTreeFolder, bool> Keeps(FileTreeFolder folder, Func<ChangedFile, bool> include, Dictionary<FileTreeFolder, bool> memo)
    {
        var any = folder.Files.Any(include);
        foreach (var child in folder.Folders)
        {
            Keeps(child, include, memo);
            any |= memo[child];
        }

        memo[folder] = any;
        return memo;
    }

    private static void AddRows(
        FileTreeFolder folder, IReadOnlySet<string> collapsed, Func<ChangedFile, bool>? include, Dictionary<FileTreeFolder, bool>? kept, bool expandAll, List<FileTreeEntry> rows)
    {
        foreach (var child in folder.Folders)
        {
            if (kept is not null && !kept[child])
            {
                continue;
            }

            rows.Add(new FileTreeEntry(child.Depth, child, null));
            if (expandAll || !collapsed.Contains(child.Path))
            {
                AddRows(child, collapsed, include, kept, expandAll, rows);
            }
        }

        foreach (var file in folder.Files)
        {
            if (include is null || include(file))
            {
                rows.Add(new FileTreeEntry(folder.Depth + 1, null, file));
            }
        }
    }

    private static FileTreeTotals Sum(FileTreeFolder folder, Func<ChangedFile, int> unresolved, Func<ChangedFile, bool> viewed, Dictionary<string, FileTreeTotals> totals)
    {
        var files = folder.Files.Count;
        var threads = folder.Files.Sum(unresolved);
        var seen = folder.Files.Count(viewed);
        foreach (var child in folder.Folders)
        {
            var inner = Sum(child, unresolved, viewed, totals);
            files += inner.Files;
            threads += inner.Unresolved;
            seen += inner.Viewed;
        }

        var total = new FileTreeTotals(files, threads, seen);
        totals[folder.Path] = total;
        return total;
    }
}
