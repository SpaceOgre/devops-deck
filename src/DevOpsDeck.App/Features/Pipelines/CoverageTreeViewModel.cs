using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// A row of the Coverage tab: a folder (its chevron, Enter, Right and Left open and close it) or a file or module (plain
/// text: Ctrl+C on the cursor copies its path). On the pane's link cursor (j/k walk the rows shown).
/// </summary>
public sealed partial class CoverageRow : ObservableObject, ICursorRow
{
    private readonly CoverageTreeViewModel _owner;

    internal CoverageRow(CoverageNode node, CoverageRow? parent, CoverageTreeViewModel owner)
    {
        Node = node;
        Parent = parent;
        _owner = owner;
    }

    public CoverageNode Node { get; }

    /// <summary>The folder it is in, or null at the top.</summary>
    public CoverageRow? Parent { get; }

    public string Name => Node.Name;

    /// <summary>Its path relative to the cut folder: what Ctrl+C copies.</summary>
    public string Path => Node.Path;

    public bool IsFolder => Node.IsFolder;

    public string CountText => Node.CountText;

    public string NotCoveredText => Node.NotCoveredText;

    public string PercentText => Node.PercentText;

    /// <summary>How deep it is: 0 at the top.</summary>
    [ObservableProperty]
    public partial int Depth { get; internal set; }

    /// <summary>A folder whose rows are shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClosedFolder))]
    public partial bool IsExpanded { get; internal set; }

    /// <summary>A folder whose rows are hidden (the closed chevron).</summary>
    public bool IsClosedFolder => IsFolder && !IsExpanded;

    /// <inheritdoc />
    [ObservableProperty]
    public partial bool IsCursor { get; set; }

    /// <inheritdoc />
    public string Key => "coverage:" + Node.Key;

    /// <summary>The row's tooltip: its path, and for a folder how many files it holds.</summary>
    public string ToolTip => IsFolder
        ? $"{Node.Path} · {(Node.Files == 1 ? "1 file" : $"{RunTestRules.Count(Node.Files)} files")} · {Node.PercentText} covered"
        : $"{Node.Path} · {Node.PercentText} covered (Ctrl+C copies the path)";

    /// <summary>Opens or closes the folder (its chevron, a click on its name, Enter on the cursor).</summary>
    [RelayCommand]
    private void Toggle() => _owner.Toggle(this);
}

/// <summary>
/// The Coverage tab's rows: <see cref="CoverageTree"/> laid out as the rows shown, with which folders are open (kept per
/// run by the caller) and the filter (path contains, ignoring case; it opens every folder down to the matches). Holds no
/// Avalonia types.
/// </summary>
public sealed partial class CoverageTreeViewModel : ObservableObject
{
    private readonly Dictionary<string, CoverageRow> _rows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closedWhileFiltering = new(StringComparer.Ordinal);
    private HashSet<string> _open = new(StringComparer.Ordinal);
    private Dictionary<string, bool>? _matches;

    /// <summary>The tree shown.</summary>
    public CoverageTree Tree { get; private set; } = CoverageTree.Empty;

    public bool HasFolders => Tree.FolderKeys.Count > 0;

    [RelayCommand]
    public void ExpandAll()
    {
        if (IsFiltering)
        {
            _closedWhileFiltering.Clear();
        }
        else
        {
            _open.UnionWith(Tree.FolderKeys);
        }

        Rebuild();
    }

    [RelayCommand]
    public void CollapseAll()
    {
        if (IsFiltering)
        {
            _closedWhileFiltering.UnionWith(_matches?.Where(entry => entry.Value).Select(entry => entry.Key) ?? []);
        }
        else
        {
            _open.Clear();
        }

        Rebuild();
    }

    /// <summary>The rows shown, top to bottom.</summary>
    public CoverageRowList Rows { get; private set; } = [];

    /// <summary>The filter: entries whose path contains it, ignoring case.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    /// <summary>The tree has entries (the filter box, header and rows are shown).</summary>
    public bool HasEntries => Tree.Entries > 0;

    /// <summary><c>Files by lines not covered, most first · 38 files</c>.</summary>
    public string Header => Tree.Header;

    /// <summary>The filter box's placeholder: files or modules.</summary>
    public string FilterPlaceholder => Tree.IsPaths ? "Filter files" : "Filter modules";

    /// <summary><c>No file matches "xyz".</c> while a filter matches nothing; else null.</summary>
    public string? NoMatchText => IsFiltering && Rows.Count == 0
        ? $"No {(Tree.IsPaths ? "file" : "module")} matches \"{Filter.Trim()}\"."
        : null;

    private bool IsFiltering => Filter.Trim().Length > 0;

    /// <summary>How many times every row was laid out again (tests: one per tree shown, never for a filter reset).</summary>
    internal int Rebuilds { get; private set; }

    /// <summary>The rows shown changed (the pane's link cursor follows).</summary>
    public event EventHandler? RowsChanged;

    /// <summary>
    /// Shows <paramref name="tree"/> with <paramref name="open"/> as its open folders (the caller's set, kept per run and
    /// changed as folders open and close; keys of folders the tree no longer has are dropped from it). The filter is kept
    /// (a refresh of the same run); <see cref="ResetFilter"/> clears it.
    /// </summary>
    public void Show(CoverageTree tree, HashSet<string> open)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(open);
        Tree = tree;
        _open = open;
        if (tree.Entries > 0)
        {
            open.IntersectWith(tree.FolderKeys);
        }

        _rows.Clear();
        _matches = null;
        OnPropertyChanged(nameof(Tree));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(HasFolders));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(FilterPlaceholder));
        Rebuild();
    }

    /// <summary>Clears the filter without laying the rows out again (another run is shown next, which does).</summary>
    public void ResetFilter()
    {
        _quiet = true;
        try
        {
            Filter = string.Empty;
        }
        finally
        {
            _quiet = false;
        }
    }

    private bool _quiet;

    partial void OnFilterChanged(string value)
    {
        _matches = null;
        _closedWhileFiltering.Clear();
        if (!_quiet)
        {
            Rebuild();
        }
    }

    /// <summary>Opens or closes a folder: only its rows are added or taken away.</summary>
    public void Toggle(CoverageRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsFolder)
        {
            return;
        }

        SetExpanded(row, !row.IsExpanded);
    }

    /// <summary>
    /// Right (+1) or Left (-1) on <paramref name="row"/>, as the file tree: Right opens a closed folder, then goes to its
    /// first row; Left closes an open folder, else goes to the folder it is in. Returns the row the cursor is on after
    /// it, or null where there is nowhere to go (the key is left to the focused control).
    /// </summary>
    public CoverageRow? Fold(CoverageRow row, int direction)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (direction > 0)
        {
            if (!row.IsFolder)
            {
                return null;
            }

            if (!row.IsExpanded)
            {
                SetExpanded(row, true);
                return row;
            }

            var index = Rows.IndexOf(row);
            return index >= 0 && index + 1 < Rows.Count && Rows[index + 1].Parent == row ? Rows[index + 1] : null;
        }

        if (row.IsFolder && row.IsExpanded)
        {
            SetExpanded(row, false);
            return row;
        }

        return row.Parent;
    }

    private void SetExpanded(CoverageRow row, bool expanded)
    {
        if (row.IsExpanded == expanded)
        {
            return;
        }

        if (IsFiltering)
        {
            if (expanded)
            {
                _closedWhileFiltering.Remove(row.Node.Key);
            }
            else
            {
                _closedWhileFiltering.Add(row.Node.Key);
            }
        }
        else if (expanded)
        {
            // Each folder of a chain: if the chain splits at a refresh, its folders stay open.
            _open.UnionWith(row.Node.FolderKeys);
        }
        else
        {
            _open.ExceptWith(row.Node.FolderKeys);
        }

        row.IsExpanded = expanded;
        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        // The folder's rows added or taken away in one change, however many there are.
        if (expanded)
        {
            var under = new List<CoverageRow>();
            foreach (var child in row.Node.Children)
            {
                Visit(child, row, row.Depth + 1, under);
            }

            Rows.InsertRange(index + 1, under);
        }
        else
        {
            var end = index + 1;
            while (end < Rows.Count && Rows[end].Depth > row.Depth)
            {
                end++;
            }

            Rows.RemoveRange(index + 1, end - index - 1);
        }

        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Rebuild()
    {
        var rows = new List<CoverageRow>();
        foreach (var root in Tree.Roots)
        {
            Visit(root, null, 0, rows);
        }

        // One new list (the view takes it in one go), not one change per row.
        Rebuilds++;
        Rows = new CoverageRowList(rows);
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(NoMatchText));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Visit(CoverageNode node, CoverageRow? parent, int depth, List<CoverageRow> into)
    {
        if (IsFiltering && !Matches(node))
        {
            return;
        }

        if (!_rows.TryGetValue(node.Key, out var row))
        {
            row = new CoverageRow(node, parent, this);
            _rows[node.Key] = row;
        }

        row.Depth = depth;
        row.IsExpanded = node.IsFolder && (IsFiltering ? !_closedWhileFiltering.Contains(node.Key) : _open.Contains(node.Key));
        into.Add(row);
        if (row.IsExpanded)
        {
            foreach (var child in node.Children)
            {
                Visit(child, row, depth + 1, into);
            }
        }
    }

    // A file matches when its path holds the filter; a folder when any row under it does.
    private bool Matches(CoverageNode node)
    {
        _matches ??= new Dictionary<string, bool>(StringComparer.Ordinal);
        if (_matches.TryGetValue(node.Key, out var known))
        {
            return known;
        }

        var text = Filter.Trim();
        var matches = node.IsFolder
            ? node.Children.Aggregate(false, (any, child) => Matches(child) || any)
            : node.Path.Contains(text, StringComparison.OrdinalIgnoreCase);
        _matches[node.Key] = matches;
        return matches;
    }
}

/// <summary>
/// The Coverage tab's rows: an observable list that adds or takes away a folder's rows in one change (one event however
/// many rows), so opening a folder of thousands of files is one update of the view.
/// </summary>
public sealed class CoverageRowList : ObservableRowList<CoverageRow>
{
    public CoverageRowList()
    {
    }

    public CoverageRowList(IEnumerable<CoverageRow> rows)
        : base(rows)
    {
    }

    /// <summary>How many change events it raised (tests).</summary>
    internal int Changes { get; private set; }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        Changes++;
        base.OnCollectionChanged(e);
    }
}
