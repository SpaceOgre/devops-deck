using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The selected pull request's changed files as a collapsible tree (<see cref="FileTree"/>), on the Files tab and beside
/// an open diff: the rows shown (<see cref="Rows"/>, updated in place by key, so a view keeps its containers), the
/// folders collapsed (the pane's memory holds them per pull request), a filter, Hide viewed and the viewed marks. It is
/// the detail pane's links while it has the keys: j/k (and Up/Down) walk the rows, Enter opens a file's diff or toggles a
/// folder, Shift+Enter opens a file in the browser, Left/Right collapse and expand (the view sends them), Esc clears the
/// filter, then gives the keys back. No Avalonia types.
/// </summary>
public sealed partial class FileTreeViewModel : ObservableObject, IPaneLinks
{
    private readonly Dictionary<string, FileRow> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileFolderRow> _folders = new(StringComparer.Ordinal);
    private readonly Func<ChangedFile, FileRow> _createFile;
    private readonly Action<IReadOnlyList<ChangedFile>, bool> _setViewed;
    private readonly Func<FileRow, Task> _openInBrowser;
    private HashSet<string> _collapsed = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, FileTreeTotals> _totals = new Dictionary<string, FileTreeTotals>();
    private string? _currentKey;

    /// <param name="createFile">Makes a file's row (with the pane's commands).</param>
    /// <param name="setViewed">Marks files viewed or not (the pane writes the marks).</param>
    /// <param name="openInBrowser">Opens a file's diff in the browser (Shift+Enter).</param>
    public FileTreeViewModel(Func<ChangedFile, FileRow> createFile, Action<IReadOnlyList<ChangedFile>, bool> setViewed, Func<FileRow, Task> openInBrowser)
    {
        _createFile = createFile ?? throw new ArgumentNullException(nameof(createFile));
        _setViewed = setViewed ?? throw new ArgumentNullException(nameof(setViewed));
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
    }

    /// <summary>Whether files can be marked viewed (a pull request's files; one commit's cannot): the view hides the boxes.</summary>
    public bool MarksViewed { get; init; } = true;

    /// <summary>The rows shown, in order.</summary>
    public ObservableRowList<FileTreeRow> Rows { get; } = [];

    /// <summary>The tree shown.</summary>
    public FileTree Tree { get; private set; } = FileTree.Empty;

    /// <summary>The viewed marks of the selected pull request.</summary>
    public FileViewedMarks Viewed { get; } = new();

    /// <summary>Every file's row in the tree's order (filtered or collapsed ones too): F8, "3 of 9", <c>open-file:3</c>.</summary>
    public IReadOnlyList<FileRow> FileRows { get; private set; } = [];

    /// <summary>The filter typed: every word anywhere in the path, ignoring case.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltering), nameof(MatchText), nameof(NoMatchText))]
    public partial string? FilterText { get; set; }

    /// <summary>Whether a filter is typed.</summary>
    public bool IsFiltering => FileTree.Words(FilterText).Length > 0;

    /// <summary>Viewed files are left out (folders with nothing left too).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HideViewedText), nameof(MatchText), nameof(NoMatchText))]
    public partial bool HideViewed { get; set; }

    public string HideViewedText => HideViewed ? "Show the viewed files again" : "Hide the files marked viewed (they stay marked)";

    /// <summary>How many files the tree shows while filtered (<c>12 of 1000 files</c>), or null.</summary>
    [ObservableProperty]
    public partial string? MatchText { get; private set; }

    /// <summary>The line in place of the rows when the filter (or Hide viewed) leaves none, or null.</summary>
    [ObservableProperty]
    public partial string? NoMatchText { get; private set; }

    /// <summary>The path of the file whose diff is open (marked in the tree, its folders kept open), or null.</summary>
    public string? OpenPath { get; private set; }

    /// <summary>How many files are viewed (and unchanged since).</summary>
    [ObservableProperty]
    public partial int ViewedCount { get; private set; }

    /// <summary>The row under the cursor, or null.</summary>
    public FileTreeRow? Current => _currentKey is null ? null : Rows.FirstOrDefault(r => r.Key == _currentKey);

    /// <summary>The view brings a row into view (the open file, the cursor).</summary>
    public event EventHandler<FileTreeRow>? ScrollRequested;

    /// <summary>The view gives the keyboard back to the diff (Esc in the tree beside it).</summary>
    public event EventHandler? BackRequested;

    /// <summary>Esc in the tree with nothing to clear: what the pane does (the tree beside a diff gives the keys to the diff).</summary>
    public Func<bool>? Back { get; set; }

    public int Count => Rows.Count;

    /// <summary>Whether there is a file to show (the view shows the tree only then).</summary>
    public bool HasFiles => Tree.Files.Count > 0;

    /// <summary>
    /// Shows <paramref name="files"/> with the folders in <paramref name="collapsed"/> collapsed (the set is kept and
    /// changed in place); without a set, the tree's first state (<see cref="FileTree.InitialCollapsed"/>, keeping
    /// <paramref name="openPath"/>'s folders open). The same paths again (a refresh) keep their rows; the cursor stays on
    /// its row while it shows. Gives the set used.
    /// </summary>
    public HashSet<string> Show(IReadOnlyList<ChangedFile> files, HashSet<string>? collapsed, string? openPath = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        Tree = FileTree.Build(files);
        _collapsed = collapsed ?? Tree.InitialCollapsed(openPath ?? OpenPath);
        var rows = new List<FileRow>(Tree.Files.Count);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Tree.Files)
        {
            if (!_files.TryGetValue(file.Path, out var row) || row.File != file)
            {
                row = _createFile(file);
                _files[file.Path] = row;
            }

            keep.Add(file.Path);
            rows.Add(row);
        }

        foreach (var gone in _files.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _files.Remove(gone);
        }

        FileRows = rows;
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in Tree.Folders)
        {
            folders.Add(folder.Path);
            if (_folders.TryGetValue(folder.Path, out var existing))
            {
                existing.Folder = folder;
                existing.Depth = folder.Depth;
            }
            else
            {
                _folders[folder.Path] = new FileFolderRow(folder, Toggle, f => ToggleViewedOf(f));
            }
        }

        foreach (var gone in _folders.Keys.Where(k => !folders.Contains(k)).ToList())
        {
            _folders.Remove(gone);
        }

        if (OpenPath is not null && Tree.FolderOf(OpenPath) is null)
        {
            OpenPath = null;
        }

        Rebuild();
        return _collapsed;
    }

    /// <summary>Every row goes (another pull request, before its files are read).</summary>
    public void Clear()
    {
        _files.Clear();
        _folders.Clear();
        _collapsed = new HashSet<string>(StringComparer.Ordinal);
        _currentKey = null;
        OpenPath = null;
        Viewed.Clear();
        FilterText = null;
        Tree = FileTree.Empty;
        FileRows = [];
        Rows.Clear();
        Rebuild();
    }

    /// <summary>The unresolved threads per file path, from the threads read.</summary>
    public void SetUnresolved(IReadOnlyDictionary<string, int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        foreach (var row in _files.Values)
        {
            row.UnresolvedThreads = counts.GetValueOrDefault(row.Path);
        }

        UpdateTotals();
    }

    /// <summary>The viewed marks read from the store, in place of those held.</summary>
    public void SetViewedMarks(IEnumerable<ViewedFileMark> marks)
    {
        Viewed.Replace(marks);
        ViewedChanged();
    }

    /// <summary>The marks changed (a file marked or cleared): the rows, the counts and Hide viewed follow.</summary>
    public void ViewedChanged()
    {
        foreach (var row in _files.Values)
        {
            row.Viewed = Viewed.StateOf(row.File);
        }

        if (HideViewed)
        {
            Rebuild();
        }
        else
        {
            UpdateTotals();
        }
    }

    /// <summary>
    /// The file whose diff is open: marked, its folders expanded, and the cursor and the view brought to it; null when no
    /// diff is open.
    /// </summary>
    public void SetOpen(string? path)
    {
        OpenPath = path;
        foreach (var row in _files.Values)
        {
            row.IsOpen = path is not null && row.Path == path;
        }

        if (path is null || Tree.FolderOf(path) is null)
        {
            return;
        }

        var opened = false;
        foreach (var folder in Tree.AncestorsOf(path))
        {
            opened |= _collapsed.Remove(folder.Path);
        }

        if (opened)
        {
            Rebuild();
        }

        MoveCursorTo(FileTree.FileKey(path));
    }

    /// <summary>Collapses or expands a folder (its chevron, a click on its row, Enter on it).</summary>
    public void Toggle(FileFolderRow folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        SetExpanded(folder, !folder.IsExpanded);
        MoveCursorTo(folder.Key, scroll: false);
    }

    /// <summary>Left: collapses the folder under the cursor, else goes to its folder; false when there is nowhere to go.</summary>
    public bool CollapseCurrent()
    {
        switch (Current)
        {
            case FileFolderRow { IsExpanded: true } folder when !IsFiltering:
                SetExpanded(folder, false);
                return true;
            case FileFolderRow folder:
                return GoToParent(folder.Folder.Parent);
            case FileRow file:
                return GoToParent(Tree.FolderOf(file.Path));
            default:
                return false;
        }
    }

    /// <summary>Right: expands the folder under the cursor, else goes to its first row; false on a file.</summary>
    public bool ExpandCurrent()
    {
        if (Current is not FileFolderRow folder)
        {
            return false;
        }

        if (!folder.IsExpanded)
        {
            SetExpanded(folder, true);
            return true;
        }

        return Move(1);
    }

    public bool CanFoldAll => !IsFiltering && Rows.Any(row => row is FileFolderRow);

    /// <summary>Expands every folder.</summary>
    [RelayCommand]
    public void ExpandAll()
    {
        if (!IsFiltering && _collapsed.RemoveWhere(EffectiveFolders().Contains) > 0)
        {
            Rebuild(bulkFold: true);
        }
    }

    /// <summary>Collapses every folder (the open file's stay open).</summary>
    [RelayCommand]
    public void CollapseAll()
    {
        if (IsFiltering)
        {
            return;
        }

        var keep = OpenPath is null ? [] : Tree.AncestorsOf(OpenPath).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var folders = EffectiveFolders();
        folders.ExceptWith(keep);
        if (folders.IsSubsetOf(_collapsed))
        {
            return;
        }

        var parent = Current switch
        {
            FileFolderRow folder => folder.Folder.Parent,
            FileRow file => Tree.FolderOf(file.Path),
            null => null,
        };
        _collapsed.UnionWith(folders);
        Rebuild(bulkFold: true);
        if (Current is null)
        {
            var visible = Rows.OfType<FileFolderRow>().Select(folder => folder.Folder.Path).ToHashSet(StringComparer.Ordinal);
            for (; parent is not null; parent = parent.Parent)
            {
                if (visible.Contains(parent.Path))
                {
                    MoveCursorTo(FileTree.FolderKey(parent.Path), scroll: false);
                    break;
                }
            }
        }
    }

    private HashSet<string> EffectiveFolders() => (HideViewed
        ? Tree.Visible(new HashSet<string>(StringComparer.Ordinal), Includes, expandAll: true)
            .Select(entry => entry.Folder).OfType<FileTreeFolder>()
        : Tree.Folders).Select(folder => folder.Path).ToHashSet(StringComparer.Ordinal);

    /// <summary>Clears the filter (Esc in the box).</summary>
    public void ClearFilter() => FilterText = null;

    [RelayCommand]
    private void ToggleHideViewed() => HideViewed = !HideViewed;

    /// <summary>Marks the file under the cursor (or <paramref name="file"/>) viewed or not; false without one.</summary>
    public bool ToggleViewed(FileRow? file)
    {
        if (file is null || !MarksViewed)
        {
            return false;
        }

        _setViewed([file.File], !file.IsViewed);
        return true;
    }

    /// <summary>The cursor's file, or the cursor's folder's files: Shift+V in the tree.</summary>
    public bool ToggleViewedAtCursor() => Current switch
    {
        FileRow file => ToggleViewed(file),
        FileFolderRow folder => ToggleViewedOf(folder),
        null => false,
    };

    /// <summary>The next file after <paramref name="path"/> (in the tree's order, round) that is not viewed, or null.</summary>
    public FileRow? NextNotViewed(string? path)
    {
        var files = FileRows;
        if (files.Count == 0)
        {
            return null;
        }

        var at = path is null ? -1 : files.ToList().FindIndex(f => f.Path == path);
        for (var i = 1; i <= files.Count; i++)
        {
            var file = files[(at + i + files.Count) % files.Count];
            if (!file.IsViewed && (at < 0 || i < files.Count))
            {
                return file;
            }
        }

        return null;
    }

    public bool Move(int delta)
    {
        if (Rows.Count == 0)
        {
            return false;
        }

        var index = Current is { } current ? Rows.IndexOf(current) : -1;
        var next = index < 0 ? (delta >= 0 ? 0 : Rows.Count - 1) : Math.Clamp(index + delta, 0, Rows.Count - 1);
        MoveCursorTo(Rows[next].Key);
        return true;
    }

    public bool OpenCurrent()
    {
        switch (Current)
        {
            case FileRow file:
                file.Open.Execute(file);
                return true;
            case FileFolderRow folder:
                Toggle(folder);
                return true;
            default:
                return false;
        }
    }

    public bool OpenCurrentInBrowser()
    {
        if (Current is not FileRow file)
        {
            return OpenCurrent();
        }

        _ = _openInBrowser(file);
        return true;
    }

    bool IPaneLinks.Fold(int direction) => direction < 0 ? CollapseCurrent() : ExpandCurrent();

    bool IPaneLinks.Back()
    {
        if (IsFiltering)
        {
            FilterText = null;
            return true;
        }

        if (Back?.Invoke() == true)
        {
            BackRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    /// <summary>Puts the cursor on <paramref name="row"/> (a click), without opening it.</summary>
    public void PutCursor(FileTreeRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        MoveCursorTo(row.Key, scroll: false);
    }

    partial void OnFilterTextChanged(string? value) => Rebuild();

    partial void OnHideViewedChanged(bool value) => Rebuild();

    private bool ToggleViewedOf(FileFolderRow folder)
    {
        var shown = FilesUnder(folder.Folder).Where(Includes).ToList();
        if (shown.Count == 0 || !MarksViewed)
        {
            return false;
        }

        _setViewed(shown, !shown.All(Viewed.IsViewed));
        return true;
    }

    private static IEnumerable<ChangedFile> FilesUnder(FileTreeFolder folder) =>
        folder.Files.Concat(folder.Folders.SelectMany(FilesUnder));

    private bool GoToParent(FileTreeFolder? folder)
    {
        if (folder is not { Parent: not null } || !_folders.ContainsKey(folder.Path))
        {
            return false;
        }

        MoveCursorTo(FileTree.FolderKey(folder.Path));
        return true;
    }

    private void SetExpanded(FileFolderRow folder, bool expanded)
    {
        if (expanded)
        {
            _collapsed.Remove(folder.Folder.Path);
        }
        else
        {
            _collapsed.Add(folder.Folder.Path);
        }

        Rebuild();
    }

    private bool Includes(ChangedFile file)
    {
        var words = FileTree.Words(FilterText);
        return (words.Length == 0 || FileTree.Matches(file, words)) && (!HideViewed || !Viewed.IsViewed(file));
    }

    // The rows shown from the tree, the collapsed folders, the filter and Hide viewed, applied in place by key.
    private void Rebuild(bool bulkFold = false)
    {
        var words = FileTree.Words(FilterText);
        Func<ChangedFile, bool>? include = words.Length == 0 && !HideViewed ? null : Includes;
        var entries = Tree.Visible(_collapsed, include, expandAll: words.Length > 0);
        var current = _currentKey;
        if (bulkFold)
        {
            Rows.ReplaceAll([.. entries.Select(RowOf)]);
        }
        else
        {
            KeyedListDiffer.Apply<FileTreeRow, FileTreeEntry, string>(
                Rows,
                entries,
                r => r.Key,
                e => e.Key,
                RowOf,
                (row, entry) => row.Depth = entry.Depth);

            // A file that changed under the same path has a new row: it takes the old one's place.
            for (var i = 0; i < entries.Count; i++)
            {
                var row = RowOf(entries[i]);
                if (!ReferenceEquals(Rows[i], row))
                {
                    Rows[i] = row;
                }
            }
        }
        foreach (var folder in _folders.Values)
        {
            folder.IsExpanded = words.Length > 0 || !_collapsed.Contains(folder.Folder.Path);
        }

        if (current is not null && !Rows.Any(r => r.Key == current))
        {
            _currentKey = null;
        }

        foreach (var row in Rows)
        {
            row.IsCursor = row.Key == _currentKey;
        }

        var shown = include is null ? Tree.Files.Count : Tree.Files.Count(include);
        MatchText = include is null ? null
            : string.Create(CultureInfo.InvariantCulture, $"{shown} of {Tree.Files.Count} files");
        NoMatchText = include is not null && shown == 0 && Tree.Files.Count > 0
            ? words.Length > 0 ? "No changed file matches the filter." : "Every file is viewed."
            : null;
        UpdateTotals();
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(CanFoldAll));
    }

    private FileTreeRow RowOf(FileTreeEntry entry)
    {
        FileTreeRow row = entry.Folder is { } folder ? _folders[folder.Path] : _files[entry.File!.Path];
        row.Depth = entry.Depth;
        return row;
    }

    private void UpdateTotals()
    {
        _totals = Tree.Totals(f => _files.TryGetValue(f.Path, out var row) ? row.UnresolvedThreads : 0, Viewed.IsViewed);
        foreach (var folder in _folders.Values)
        {
            folder.Totals = _totals.GetValueOrDefault(folder.Folder.Path);
        }

        ViewedCount = _totals.GetValueOrDefault(string.Empty).Viewed;
    }

    private void MoveCursorTo(string key, bool scroll = true)
    {
        _currentKey = key;
        FileTreeRow? target = null;
        foreach (var row in Rows)
        {
            row.IsCursor = row.Key == key;
            if (row.IsCursor)
            {
                target = row;
            }
        }

        if (target is null)
        {
            _currentKey = null;
            return;
        }

        if (scroll)
        {
            ScrollRequested?.Invoke(this, target);
        }

        OnPropertyChanged(nameof(Current));
    }
}
