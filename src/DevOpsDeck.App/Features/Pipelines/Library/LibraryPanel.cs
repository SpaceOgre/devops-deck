using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>The heading of the Library's list; with several projects one for each, which it names.</summary>
public sealed record LibraryHeading(string Title, string Count, string? Project = null, bool HasGapAbove = false);

/// <summary>
/// The Pipelines page's Library view: the project's variable groups by name, a filter that also finds their variables, and
/// the selected group's pane. The list (<see cref="LibraryLists"/>) is leased only while the view is shown.
/// </summary>
public sealed partial class LibraryPanel : ObservableObject, IEntriesPanel
{
    /// <summary><c>--action select-group:12</c>: selects that variable group.</summary>
    public const string SelectAction = "select-group:";

    private readonly SyncEngine _sync;
    private readonly RowCache<int, LibraryRowViewModel> _rows = new();
    private readonly PaneFocus _panes;
    private readonly RowGroup<LibraryRowViewModel> _visible = [];
    private readonly ObservableCollection<object> _entries = [];
    private ConnectionShared<LibraryLists>.Lease? _lease;

    public LibraryPanel(ActiveConnection connection, AppServices services, PaneFocus panes)
    {
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        _panes = panes ?? throw new ArgumentNullException(nameof(panes));
        Entries = new(_entries);
        Detail = new LibraryDetailViewModel(this, services, panes, () => _visible);
        Detail.Selection.KeptLeft += OnKeptLeft;
        RefreshCommand = new RelayCommand(Refresh);
    }

    public ActiveConnection Connection { get; }

    /// <inheritdoc />
    public event EventHandler? RowsChanged;

    /// <summary>Whether it is one of several projects': its heading and notices then name its project.</summary>
    public bool NamesProject { get; init; }

    public LibraryDetailViewModel Detail { get; }

    /// <inheritdoc />
    public IRowSelection Selection => Detail.Selection;

    /// <inheritdoc />
    public bool IsBeside
    {
        get;
        set
        {
            field = value;
            _lease?.IsBeside = value;
        }
    }

    /// <inheritdoc />
    public DateTimeOffset? ReadAt => _lease?.Value.Source.LastUpdated;

    /// <inheritdoc />
    public bool IsReading => _lease?.Value.IsRefreshing == true;

    /// <summary>The heading, the rows and the notices, in scroll order.</summary>
    public ReadOnlyObservableCollection<object> Entries { get; }

    /// <summary>The rows shown, in order.</summary>
    public IReadOnlyList<LibraryRowViewModel> VisibleRows => _visible;

    /// <summary>The filter box: groups with every word in their name, or in a variable's name or value.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    public string Status => _lease?.Value.Status ?? string.Empty;

    public string? Error => _lease?.Value.Error;

    string? IEntriesPanel.Problem => Error;

    public IRelayCommand RefreshCommand { get; }

    public TimeProvider Clock => _sync.Time;

    /// <summary>The time rows are aged against.</summary>
    public DateTimeOffset Now => _sync.Time.GetUtcNow();

    /// <summary>Whether the view is shown: shown, it holds a lease on the list, which reads it; hidden, it gives it back.</summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = LibraryLists.Acquire(Connection, _sync);
                _lease.IsBeside = IsBeside;
                _lease.IsPageVisible = true;
                _lease.Value.ValueChanged += OnValueChanged;
                _lease.Value.PropertyChanged += OnListsChanged;
                Detail.Selection.IsShown = true;
                Apply(refreshed: true);
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.ValueChanged -= OnValueChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                _lease = null;
                lease.Dispose();
                Detail.Selection.IsShown = false;
            }

            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>Refresh and F5.</summary>
    public void Refresh() => _lease?.Value.RefreshAll();

    /// <summary>After a save: what the person may change is not asked again.</summary>
    public void RefreshAfterWrite() => _lease?.Value.RefreshNow();

    public Task WhenLoadedAsync() => _lease?.Value.WhenLoadedAsync() ?? Task.CompletedTask;

    public object? MoveSelection(int delta) => Detail.Selection.Move(delta);

    /// <summary><c>select-group:&lt;id&gt;</c>; else the pane's actions.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith(SelectAction, StringComparison.OrdinalIgnoreCase))
        {
            return Detail.StartAction(name);
        }

        if (!int.TryParse(name.AsSpan(SelectAction.Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !Groups.Any(g => g.Id == id))
        {
            return false;
        }

        if (_visible.All(r => r.Id != id))
        {
            // The palette names every group read, also one the filter hides.
            Filter = string.Empty;
        }

        Detail.Selection.SelectRow(_visible.First(r => r.Id == id));
        return true;
    }

    /// <summary>Every group read, whatever the filter hides: what the palette names.</summary>
    public IReadOnlyList<LibraryGroup> Groups => _list?.Groups ?? [];

    // What was read last. It stays while the view is hidden, so coming back shows it until the next read.
    private LibraryGroupList? _list;

    /// <summary>Lets go of every group read: they may not be seen any more.</summary>
    public void Forget()
    {
        IsPageVisible = false;
        _list = new([]);
        Apply(refreshed: false);
        _list = null;
        _entries.Clear();
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        Detail.Dispose();
    }

    partial void OnFilterChanged(string value)
    {
        Apply(refreshed: false);
        Detail.ShowVariables(VariablesChange.Filter);
    }

    private void OnValueChanged(object? sender, LibraryGroupList list) => Apply(refreshed: true);

    private void OnKeptLeft(object? sender, EventArgs e)
    {
        ShowEntries();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        Detail.RefreshRead();
    }

    // A group the person chose that a refresh took out (deleted, or no longer found by the filter) stays in its place, muted
    // and with the reason, so what they read and copy from is not exchanged for another. The filter they change themself lets
    // it go.
    private void Apply(bool refreshed)
    {
        _list = _lease?.Value.Value ?? _list;
        if (_list is not { } list)
        {
            return;
        }

        var (now, words) = (Now, LibraryRules.Words(Filter));
        var matching = list.Groups.Where(g => LibraryRules.Matches(g, words)).ToList();
        var rows = matching.Select(group =>
        {
            var row = _rows.Get(group.Id, id => new LibraryRowViewModel(id));
            row.Update(group, now);
            row.RecordFetch(_lease?.Value.Source.LastUpdated);
            return row;
        }).ToList();
        var selection = Detail.Selection;
        if (refreshed && _panes.IsDetailFocused)
        {
            // Someone in the pane reads its group, also when it was selected by itself.
            selection.Claim();
        }

        selection.Arrange(rows.Select(r => (object)r.Id), refreshed);
        selection.Fill(_visible, rows);
        _rows.Keep(list.Groups.Select(g => g.Id).Concat(selection.Kept is { } kept ? [kept.Id] : []));
        ShowEntries();
        selection.Keep();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? ProjectName => NamesProject ? Connection.Project : null;

    // The heading, which does not count a kept row, the rows and what there is to say.
    private void ShowEntries()
    {
        if (_list is not { } list)
        {
            return;
        }

        List<object> entries = [];
        if (_visible.Count > 0)
        {
            entries.Add(new LibraryHeading("Variable groups", _visible.Listed.ToString("N0", CultureInfo.InvariantCulture), ProjectName, IsBeside));
            entries.AddRange(_visible);
        }

        if (list.Truncated)
        {
            entries.Add(new EntriesNotice($"Showing the newest {LoadLibrary.MaxGroups.ToString("N0", CultureInfo.InvariantCulture)} variable groups.", ProjectName));
        }

        if (list.Groups.Count == 0)
        {
            entries.Add(new EntriesNotice("The project has no variable groups.", ProjectName));
        }
        else if (_visible.Listed == 0)
        {
            entries.Add(new EntriesNotice($"No variable group, variable or value matches \"{Filter.Trim()}\".", ProjectName));
        }

        KeyedListDiffer.Apply(_entries, entries, entry => entry);
    }
}
