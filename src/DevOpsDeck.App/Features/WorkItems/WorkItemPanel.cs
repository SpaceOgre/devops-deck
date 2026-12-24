using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// My work items grouped by sprint and story, and the selected one: the slice's public contract for any page that
/// shows them. Shown with <see cref="WorkItemSections"/> (the groups) and <see cref="WorkItemDetailView"/> (bound to
/// <see cref="Detail"/>); <see cref="WorkItemKeyboard"/> maps the keys.
/// </summary>
public sealed partial class WorkItemPanel : ObservableObject, IDisposable
{
    /// <summary><c>--action</c> name: selects the first work item (for a screenshot of its detail pane).</summary>
    public const string SelectAction = "select-work-item";

    private readonly ConnectionShared<WorkItemLists>.Lease _lease;
    private readonly LinkedWorkItems _links;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public WorkItemPanel(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        _lease = WorkItemLists.Acquire(connection, services.Sync);
        Lists = _lease.Value;
        _links = new LinkedWorkItems(connection, services.Sync.Store, services.Time);
        Detail = new WorkItemDetailViewModel(new WorkItemDetailHostWithOpener(Lists, opener), services.Actions, services.Launcher, services.Clipboard, VisibleRows)
        {
            Services = WorkItemPaneServices.For(connection, services),
        };
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists.Source.Value, ReadKeptAsync);
        Detail.Selection.KeptLeft += OnKeptLeft;
        Lists.Changed += OnListsChanged;
        Lists.PropertyChanged += OnListsPropertyChanged;
        ApplySections();
    }

    /// <summary>Raised after a refresh changed the groups or their rows.</summary>
    public event EventHandler? RowsChanged;

    public WorkItemLists Lists { get; }

    public WorkItemDetailViewModel Detail { get; }

    /// <summary>The relevant sprints in order releasing, test, development, each with its rows.</summary>
    public ObservableCollection<WorkItemSprintGroup> Groups { get; } = [];

    /// <summary>
    /// Whether the panel selects the first row by itself (and again when the selected row goes). The home page turns
    /// it off: it keeps one selection across pull requests and work items.
    /// </summary>
    public bool AutoSelect
    {
        get => Detail.Selection.AutoSelect;
        set => Detail.Selection.AutoSelect = value;
    }

    /// <summary>Whether the list has loaded and no sprint is shown.</summary>
    public bool ShowNoSprints => Lists.Value is not null && Groups.Count == 0;

    public string NoSprintText => Sprints.SprintRhythm.Of(Lists.Connection.Profile).NoSprintText;

    public string? Error => Lists.Error;

    public string Status => Lists.Status;

    /// <summary>Whether the page is shown: the list polls faster while any page showing it is.</summary>
    public bool IsPageVisible
    {
        get => _lease.IsPageVisible;
        set
        {
            _lease.IsPageVisible = value;
            Detail.IsPageVisible = value;
            Detail.Selection.IsShown = value;
        }
    }

    /// <summary>Whether the page shows this project beside another that comes first on it (<see cref="ProjectPace"/>).</summary>
    public bool IsBeside
    {
        get => _lease.IsBeside;
        set => _lease.IsBeside = value;
    }

    /// <summary>Whether nothing is known of the list yet: never read or stored, and no failure says why. Beside another project it may wait for its turn.</summary>
    public bool IsUnread => Lists.Source.LastUpdated is null && Error is null;

    /// <summary>The rows in the order the page shows them, for j/k.</summary>
    public IReadOnlyList<WorkItemRowViewModel> VisibleRows() => [.. Groups.SelectMany(g => g.Rows)];

    [RelayCommand]
    public void Refresh() => Lists.RefreshAll();

    /// <summary>Completes once the list has loaded and the detail pane has read what it shows for the selection.</summary>
    public async Task WhenLoadedAsync()
    {
        await Lists.WhenLoadedAsync();
        await Detail.Selection.KeptRead.Loaded;
        await Detail.WhenIdleAsync();
    }

    /// <summary>Whether <paramref name="name"/> is the panel's own selecting action, not a work item action.</summary>
    public static bool IsSelectAction(string name) => string.Equals(name, SelectAction, StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts a work item action on the selection, or <see cref="SelectAction"/>.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsSelectAction(name))
        {
            return Detail.StartAction(name);
        }

        if (VisibleRows() is not [var first, ..])
        {
            return false;
        }

        Detail.Selection.SelectRow(first);
        return true;
    }

    public void Dispose()
    {
        Lists.Changed -= OnListsChanged;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        Lists.PropertyChanged -= OnListsPropertyChanged;
        Detail.Dispose();
        _lease.Dispose();
    }

    private void OnListsChanged(object? sender, EventArgs e) => ApplySections();

    private void ApplySections()
    {
        if (Lists.Value is not { } list)
        {
            return;
        }

        var now = Lists.AppliedAt;
        var selection = Detail.Selection;
        selection.Arrange(Lists.Sections.SelectMany(s => s.Entries).Select(e => (object)e.Item.Id), refreshed: true);
        var keptIn = selection.Kept is { } kept ? Groups.FirstOrDefault(g => g.Rows.Contains(kept)) : null;
        KeyedListDiffer.ApplyRows(
            Groups,
            KeptWorkItem.WithSprint(Lists.Sections, keptIn?.Sprint, keptIn is null ? 0 : Groups.IndexOf(keptIn)),
            group => group.SprintId,
            section => section.Sprint.Sprint.Id,
            id => new WorkItemSprintGroup(id, Detail, Lists.Connection.ItemProject),
            (group, section) => group.Update(section, list, now));
        foreach (var row in Groups.SelectMany(group => group.Rows).Where(row => !ReferenceEquals(row, selection.Kept)))
        {
            row.RecordFetch(Lists.Source.LastUpdated);
        }

        OnPropertyChanged(nameof(ShowNoSprints));
        Detail.Selection.Keep();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnKeptLeft(object? sender, EventArgs e)
    {
        var shown = Lists.Sections.Select(s => s.Sprint.Sprint.Id).ToHashSet();
        if (Groups.FirstOrDefault(g => !shown.Contains(g.SprintId)) is { } gone)
        {
            _ = Groups.Remove(gone);
            OnPropertyChanged(nameof(ShowNoSprints));
        }

        foreach (var group in Groups)
        {
            group.CountAgain();
        }
    }

    private Task<Func<string?>> ReadKeptAsync(WorkItemRowViewModel row, CancellationToken cancellationToken) =>
        KeptWorkItem.ReadAsync(
            _links,
            row,
            mineOnly: true,
            () => Lists.Value,
            (entry, list) =>
            {
                if (Groups.FirstOrDefault(g => g.Rows.Contains(row)) is { Sprint: { } sprint })
                {
                    row.Update(entry, sprint, list, Lists.Now);
                    row.RecordFetch(Lists.Now);
                    Detail.RefreshLinks();
                }
            },
            cancellationToken);

    private void OnListsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();
    }
}
