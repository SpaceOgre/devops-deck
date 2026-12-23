namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// One row of the Coverage tab's tree: a folder (the sums of the files under it), a file or module, or a group (a
/// flavour, a measure) when the answer has several. Numbers are covered of total, all in one measure (lines or blocks).
/// </summary>
public sealed class CoverageNode
{
    /// <summary>What the row shows: a file's name, a folder chain (<c>Text/Folding/Unicode</c>), a module, a group.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The entry's path relative to the cut folder (<c>Sample.Shared/Text/Normaliser.cs</c>), '/' between folders; a
    /// module's name; a group's name. What Ctrl+C copies and the filter looks in.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// What tells the row apart across refreshes: the group, then the entry's whole path (the cut prefix included, so a
    /// change of the common prefix keeps it). A folder chain's is its deepest folder's.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// A folder row's folders, top to deepest (one, or each folder of a chain): what is kept open, so a chain that splits
    /// at a refresh keeps its folders open. Empty for a file.
    /// </summary>
    public IReadOnlyList<string> FolderKeys { get; init; } = [];

    /// <summary>A folder or a group (it has rows under it).</summary>
    public bool IsFolder { get; init; }

    /// <summary>Covered.</summary>
    public long Covered { get; init; }

    /// <summary>Total (a folder's is its files' sum).</summary>
    public long Total { get; init; }

    /// <summary>Not covered: what the rows are sorted by.</summary>
    public long NotCovered => Total - Covered;

    /// <summary>The rows under it, sorted (not covered, most first; then by name).</summary>
    public IReadOnlyList<CoverageNode> Children { get; init; } = [];

    /// <summary>How many file (or module) rows it holds: 1 for a file.</summary>
    public int Files { get; init; } = 1;

    /// <summary>Covered of total in whole tenths of a percent, rounded down (as the totals).</summary>
    public long Tenths => Total > 0 ? Covered * 1000 / Total : 0;

    /// <summary><c>72.3 %</c>.</summary>
    public string PercentText => RunTestRules.PercentText(Tenths);

    /// <summary><c>2,880 / 3,983</c>.</summary>
    public string CountText => $"{RunTestRules.Count(Covered)} / {RunTestRules.Count(Total)}";

    /// <summary><c>1,103</c>.</summary>
    public string NotCoveredText => RunTestRules.Count(NotCovered);
}

/// <summary>
/// A build's coverage entries as the Coverage tab shows them: a folder tree when the entries are source paths (a report's
/// files), else a flat list (modules); with several flavours or measures each is a top row over its own.
/// </summary>
/// <param name="Roots">The top rows, sorted.</param>
/// <param name="IsPaths">The entries are source paths: the rows are folders and files.</param>
/// <param name="Entries">How many file (or module) rows it holds: entries for the same file are one row.</param>
/// <param name="EntriesTotal">How many entries the answer had.</param>
public sealed record CoverageTree(IReadOnlyList<CoverageNode> Roots, bool IsPaths, int Entries, int EntriesTotal)
{
    /// <summary>How many of the answer's entries were used (fewer than <see cref="EntriesTotal"/> past the cap).</summary>
    public int EntriesKept { get; init; } = EntriesTotal;

    /// <summary>What the numbers count when every entry counts the same: <c>lines</c> or <c>blocks</c>; else null.</summary>
    public string? Measure { get; init; }

    /// <summary>Every folder's key (chains' inner folders too): the open state keeps only these.</summary>
    public IReadOnlySet<string> FolderKeys { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>No entries.</summary>
    public static CoverageTree Empty { get; } = new([], false, 0, 0);

    /// <summary>The header: <c>Files by lines not covered, most first · 38 files</c>, or <c>Modules …</c>.</summary>
    public string Header
    {
        get
        {
            var what = IsPaths ? "Files" : "Modules";
            var count = Entries == 1 ? $"1 {(IsPaths ? "file" : "module")}" : $"{RunTestRules.Count(Entries)} {what.ToLowerInvariant()}";
            var cut = EntriesTotal > EntriesKept
                ? $" (from the {RunTestRules.Count(EntriesKept)} entries with the most not covered, of {RunTestRules.Count(EntriesTotal)})"
                : string.Empty;
            var by = Measure is null ? "not covered" : $"{Measure} not covered";
            return $"{what} by {by}, most first · {count}{cut}";
        }
    }
}

/// <summary>The rules that turn coverage entries into the Coverage tab's tree (see docs/agents/run-logs-and-tests.md).</summary>
public static class CoverageTreeRules
{
    /// <summary>
    /// The most entries the tab holds (a report's answer is one entry per source file); past it, the ones with the most
    /// not covered, and the header says how many of how many.
    /// </summary>
    public const int MaxEntries = 20_000;

    /// <summary>The name of the group of entries without a flavour, when others have one.</summary>
    public const string NoFlavour = "No flavour";

    // Module files: a name ending in one is a module even with a folder in it (Company/Module.dll).
    private static readonly string[] _moduleExtensions = [".dll", ".exe", ".so", ".dylib"];

    /// <summary>
    /// The tree of <paramref name="entries"/> (each module's name as <see cref="CoverageNumber.Kind"/>, its flavour as
    /// <see cref="CoverageNumber.Flavour"/>, its measure as <see cref="CoverageNumber.Measure"/>).
    /// </summary>
    public static CoverageTree Build(IReadOnlyList<CoverageNumber> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return CoverageTree.Empty;
        }

        var kept = entries.Count > MaxEntries
            ? [.. entries.OrderByDescending(e => e.Total - e.Covered).ThenBy(e => e.Kind, StringComparer.Ordinal).Take(MaxEntries)]
            : entries;

        // A tree when at least half the entries are source paths; the others then sit at the top, never cut.
        var isPaths = kept.Count(e => IsSourcePath(e.Kind)) * 2 >= kept.Count;

        // Flavours and measures each on their own: lines and blocks are never summed together.
        var groups = kept.GroupBy(e => (e.Flavour, e.Measure)).ToList();
        var severalFlavours = groups.Select(g => g.Key.Flavour).Distinct(StringComparer.Ordinal).Count() > 1;
        var severalMeasures = groups.Select(g => g.Key.Measure).Distinct(StringComparer.Ordinal).Count() > 1;
        var folderKeys = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<CoverageNode> roots;
        if (groups.Count == 1)
        {
            roots = Rows(kept, isPaths, keyPrefix: string.Empty, folderKeys);
        }
        else
        {
            roots = Sorted(groups.Select(g =>
            {
                var flavour = g.Key.Flavour ?? NoFlavour;
                var measure = string.Concat(g.Key.Measure[..1].ToUpperInvariant(), g.Key.Measure[1..]);
                var name = severalFlavours && severalMeasures ? $"{flavour} · {g.Key.Measure}" : severalFlavours ? flavour : measure;

                // The key tells a flavour named like the label for none apart from that one.
                var key = $"g:{(g.Key.Flavour is null ? "-" : "=" + g.Key.Flavour)}|{g.Key.Measure}|";
                folderKeys.Add(key);
                return Folder(name, name, key, [key], Rows([.. g], isPaths, key, folderKeys));
            }));
        }

        var measures = kept.Select(e => e.Measure).Distinct(StringComparer.Ordinal).ToList();
        return new CoverageTree(roots, isPaths, roots.Sum(r => r.Files), entries.Count)
        {
            EntriesKept = kept.Count,
            Measure = measures is [var only] ? only : null,
            FolderKeys = folderKeys,
        };
    }

    /// <summary>A name with a '/' or a '\' in it.</summary>
    public static bool IsPath(string name) => name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal);

    /// <summary>
    /// A source file's path: a name with a folder in it (a '/' or a '\' and something besides them) that is not a module
    /// file (<c>.dll</c>, <c>.exe</c>, <c>.so</c>, <c>.dylib</c>).
    /// </summary>
    public static bool IsSourcePath(string name) =>
        IsPath(name) && Segments(name) is { Length: > 1 } parts
        && !_moduleExtensions.Any(x => parts[^1].EndsWith(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A path's parts, split at '/' and '\', empty parts dropped; a drive letter in upper case (<c>c:</c> and <c>C:</c>
    /// are one folder).
    /// </summary>
    public static string[] Segments(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] is [var letter, ':'] && char.IsAsciiLetter(letter))
            {
                parts[i] = parts[i].ToUpperInvariant();
            }
        }

        return parts;
    }

    /// <summary>
    /// How many leading folders every path shares (only folders: a file's own name is never cut). One path: all its
    /// folders. None shared: 0.
    /// </summary>
    public static int CommonFolders(IReadOnlyList<string[]> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return 0;
        }

        var common = paths.Min(p => p.Length - 1);
        for (var i = 0; i < common; i++)
        {
            var part = paths[0][i];
            if (paths.Any(p => !string.Equals(p[i], part, StringComparison.Ordinal)))
            {
                return i;
            }
        }

        return Math.Max(0, common);
    }

    // One group's rows: flat for modules (one row per name, the entries of a name summed); for paths the common folders of
    // the path entries cut, then a folder per remaining folder, the entries of one file summed; an entry that is no
    // source path sits at the top with its whole name.
    private static IReadOnlyList<CoverageNode> Rows(IReadOnlyList<CoverageNumber> entries, bool isPaths, string keyPrefix, HashSet<string> folderKeys)
    {
        if (!isPaths)
        {
            return Sorted(entries
                .GroupBy(e => e.Kind, StringComparer.Ordinal)
                .Select(g => File(g.Key, g.Key, $"{keyPrefix}m:{g.Key}", g.Sum(e => e.Covered), g.Sum(e => e.Total))));
        }

        var split = entries.Select(e => (Parts: IsSourcePath(e.Kind) ? Segments(e.Kind) : null, Entry: e)).ToList();
        var cut = CommonFolders([.. split.Where(s => s.Parts is not null).Select(s => s.Parts!)]);
        // Every path entry shares the cut folders: the shown root is the folder they lead to (its whole path kept for keys).
        var prefix = split.FirstOrDefault(s => s.Parts is not null).Parts is { } first ? string.Join('/', first.Take(cut)) : string.Empty;
        var root = new FolderBuilder(prefix);
        foreach (var (parts, entry) in split)
        {
            if (parts is null)
            {
                root.Add(entry.Kind, entry.Kind, entry);
                continue;
            }

            var folder = root;
            for (var i = cut; i < parts.Length - 1; i++)
            {
                folder = folder.Folder(parts[i]);
            }

            folder.Add(parts[^1], string.Join('/', parts), entry);
        }

        return Children(root, string.Empty, keyPrefix, folderKeys);
    }

    private static IReadOnlyList<CoverageNode> Children(FolderBuilder folder, string path, string keyPrefix, HashSet<string> folderKeys)
    {
        var rows = new List<CoverageNode>();
        foreach (var (name, file) in folder.Files)
        {
            rows.Add(File(name, path.Length == 0 ? name : $"{path}/{name}", $"{keyPrefix}f:{file.Whole}", file.Covered, file.Total));
        }

        foreach (var (name, child) in folder.Folders)
        {
            // A chain of folders with one folder each and no file is one row: a/b/c, kept open by each of its folders.
            var shown = name;
            var inner = child;
            var keys = new List<string> { $"{keyPrefix}d:{child.Whole}/" };
            while (inner.Files.Count == 0 && inner.Folders.Count == 1)
            {
                var (next, nextFolder) = inner.Folders.First();
                shown = $"{shown}/{next}";
                inner = nextFolder;
                keys.Add($"{keyPrefix}d:{inner.Whole}/");
            }

            folderKeys.UnionWith(keys);
            var full = path.Length == 0 ? shown : $"{path}/{shown}";
            rows.Add(Folder(shown, full, keys[^1], keys, Children(inner, full, keyPrefix, folderKeys)));
        }

        return Sorted(rows);
    }

    private static CoverageNode File(string name, string path, string key, long covered, long total) =>
        new() { Name = name, Path = path, Key = key, Covered = covered, Total = total };

    private static CoverageNode Folder(string name, string path, string key, IReadOnlyList<string> keys, IReadOnlyList<CoverageNode> children) => new()
    {
        Name = name,
        Path = path,
        Key = key,
        FolderKeys = keys,
        IsFolder = true,
        Children = children,
        Covered = children.Sum(c => c.Covered),
        Total = children.Sum(c => c.Total),
        Files = children.Sum(c => c.Files),
    };

    // Every level: not covered, most first; then by name, ignoring case, then exactly.
    private static IReadOnlyList<CoverageNode> Sorted(IEnumerable<CoverageNode> rows) =>
        [.. rows.OrderByDescending(r => r.NotCovered).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Name, StringComparer.Ordinal)];

    private sealed class FileSum(string whole)
    {
        public string Whole { get; } = whole;

        public long Covered { get; set; }

        public long Total { get; set; }
    }

    // A folder as it is built: Whole is its whole path from the answer's root ('/' between folders, the cut folders
    // included), so its key does not change when the common prefix does.
    private sealed class FolderBuilder(string whole)
    {
        public string Whole { get; } = whole;

        public Dictionary<string, FolderBuilder> Folders { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FileSum> Files { get; } = new(StringComparer.Ordinal);

        public FolderBuilder Folder(string name)
        {
            if (!Folders.TryGetValue(name, out var folder))
            {
                folder = new FolderBuilder(Whole.Length == 0 ? name : $"{Whole}/{name}");
                Folders[name] = folder;
            }

            return folder;
        }

        public void Add(string name, string whole, CoverageNumber entry)
        {
            if (!Files.TryGetValue(name, out var file))
            {
                file = new FileSum(whole);
                Files[name] = file;
            }

            file.Covered += entry.Covered;
            file.Total += entry.Total;
        }
    }
}
