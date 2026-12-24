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

/// <summary>The heading of the Library's list.</summary>
public sealed record LibraryHeading(string Title, string Count);

/// <summary>
/// The Pipelines page's Library view: the project's variable groups by name, a filter that also finds their variables, and
/// the selected group's pane. The list (<see cref="LibraryLists"/>) is leased only while the view is shown.
/// </summary>
public sealed partial class LibraryPanel : ObservableObject, IDisposable
{
    /// <summary><c>--action select-group:12</c>: selects that variable group.</summary>
    public const string SelectAction = "select-group:";

    private readonly SyncEngine _sync;
    private readonly RowCache<int, LibraryRowViewModel> _rows = new();
    private readonly ObservableCollection<LibraryRowViewModel> _visible = [];
    private readonly ObservableCollection<object> _entries = [];
    private ConnectionShared<LibraryLists>.Lease? _lease;

    public LibraryPanel(ActiveConnection connection, AppServices services, PaneFocus panes)
    {
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        Entries = new(_entries);
        Detail = new LibraryDetailViewModel(this, services, panes, () => _visible);
        RefreshCommand = new RelayCommand(Refresh);
    }

    public ActiveConnection Connection { get; }

    public LibraryDetailViewModel Detail { get; }

    /// <summary>The heading, the rows and the notices, in scroll order.</summary>
    public ReadOnlyObservableCollection<object> Entries { get; }

    /// <summary>The rows shown, in order.</summary>
    public IReadOnlyList<LibraryRowViewModel> VisibleRows => _visible;

    /// <summary>The filter box: groups with every word in their name, or in a variable's name or value.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    public string Status => _lease?.Value.Status ?? string.Empty;

    public string? Error => _lease?.Value.Error;

    public IRelayCommand RefreshCommand { get; }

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
                _lease.IsPageVisible = true;
                _lease.Value.ValueChanged += OnValueChanged;
                _lease.Value.PropertyChanged += OnListsChanged;
                Apply();
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.ValueChanged -= OnValueChanged;
                lease.Value.PropertyChanged -= OnListsChanged;
                _lease = null;
                lease.Dispose();
            }

            OnListsChanged(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>Refresh and F5.</summary>
    public void Refresh() => _lease?.Value.RefreshNow();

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

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Dispose();
    }

    partial void OnFilterChanged(string value)
    {
        Apply();
        Detail.ShowVariables(keepCursor: true);
    }

    private void OnValueChanged(object? sender, LibraryGroupList list) => Apply();

    private void OnListsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        Detail.RefreshRead();
    }

    private void Apply()
    {
        _list = _lease?.Value.Value ?? _list;
        if (_list is not { } list)
        {
            return;
        }

        var (now, words) = (Now, LibraryRules.Words(Filter));
        var matching = list.Groups.Where(g => LibraryRules.Matches(g, words)).ToList();
        KeyedListDiffer.ApplyRows(
            _visible,
            matching,
            r => r.Id,
            g => g.Id,
            id => _rows.Get(id, i => new LibraryRowViewModel(i)),
            (row, group) =>
            {
                row.Update(group, now);
                row.RecordFetch(_lease?.Value.Source.LastUpdated);
            });
        _rows.Keep(list.Groups.Select(g => g.Id));

        List<object> entries = [];
        if (matching.Count > 0)
        {
            entries.Add(new LibraryHeading("Variable groups", matching.Count.ToString("N0", CultureInfo.InvariantCulture)));
            entries.AddRange(_visible);
        }

        if (list.Truncated)
        {
            entries.Add(new PipelineListNotice($"Showing the newest {LoadLibrary.MaxGroups.ToString("N0", CultureInfo.InvariantCulture)} variable groups."));
        }

        if (list.Groups.Count == 0)
        {
            entries.Add(new PipelineListNotice("The project has no variable groups."));
        }
        else if (matching.Count == 0)
        {
            entries.Add(new PipelineListNotice($"No variable group, variable or value matches \"{Filter.Trim()}\"."));
        }

        KeyedListDiffer.Apply(_entries, entries, entry => entry);
        Detail.Selection.Keep();
    }
}
