using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Sprints page's list: the team's work items in the relevant sprints (the Work items slice's
/// <see cref="TeamWorkItemLists"/>), one <see cref="SprintGroup"/> per sprint, with the <see cref="Scope"/> and
/// <see cref="Filter"/> applied in memory, and the selected row in the Work items slice's detail pane
/// (<see cref="Detail"/>). The team's list is leased only while the page is shown (<see cref="IsPageVisible"/>): hidden,
/// it polls nothing. Once a refresh, a scope or a filter change is applied, the groups and rows are updated in place by
/// id and the selection is kept (a row a filter hides gives way to the first one; one that left on a refresh stays as the kept row). No Avalonia types.
/// </summary>
public sealed partial class SprintBoard : ObservableObject, IWorkItemDetailHost, IDisposable
{
    private readonly MovedOverlay _moved = new();
    private readonly SyncEngine _sync;
    private readonly LinkedWorkItems _links;
    private readonly ObservableRowList<object> _entries = [];
    private readonly HashSet<(Guid SprintId, int StoryId)> _collapsedStories = [];
    private ConnectionShared<TeamWorkItemLists>.Lease? _lease;

    /// <param name="connection">The active connection.</param>
    /// <param name="services">The app's services.</param>
    /// <param name="opener">Opens the detail pane's links beside (the window's navigator); null: in the browser.</param>
    public SprintBoard(ActiveConnection connection, AppServices services, IItemOpener? opener = null)
    {
        Opener = opener;
        ArgumentNullException.ThrowIfNull(services);
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _sync = services.Sync;
        Entries = new(_entries);
        Detail = new WorkItemDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, VisibleRows)
        {
            Services = WorkItemPaneServices.For(connection, services),
        };
        _links = new LinkedWorkItems(connection, services.Sync.Store, services.Time);
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists?.Value, ReadKeptAsync);
        Detail.Selection.GoneReason = RowSelection.NoLongerListed;
        Detail.Selection.KeptLeft += OnKeptLeft;
    }

    /// <summary>Raised after the groups' rows changed (a refresh, scope or filter) and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    public ActiveConnection Connection { get; }

    /// <summary>Opens the detail pane's links beside; null: in the browser.</summary>
    public IItemOpener? Opener { get; }

    public WorkItemDetailViewModel Detail { get; }

    /// <summary>The relevant sprints shown, in order releasing, test, development.</summary>
    public ObservableCollection<SprintGroup> Groups { get; } = [];

    /// <summary>The headers and visible work items in scroll order.</summary>
    public ReadOnlyObservableCollection<object> Entries { get; }

    /// <summary>The team's list while the page is shown; null while it is hidden.</summary>
    public TeamWorkItemLists? Lists => _lease?.Value;

    /// <summary>Everyone or Mine.</summary>
    [ObservableProperty]
    public partial SprintsScope Scope { get; set; }

    /// <summary>The filters, applied in memory.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    public partial SprintFilter Filter { get; set; } = SprintFilter.None;

    /// <summary>Whether a filter is set (the scope is not a filter).</summary>
    public bool IsFiltered => !Filter.IsEmpty;

    /// <summary>The one line in place of the groups when the filters hide every row, else null.</summary>
    public string? NoMatchText => IsFiltered && Lists?.Value is not null && Groups.All(g => g.Rows.Count == 0)
        ? "No work item matches the filters."
        : null;

    /// <summary>The line when the team's list stopped at its cap, else null.</summary>
    public string? CutText => Lists?.Value?.MayHaveMore == true
        ? $"Showing the team's first {LoadWorkItems.MaxTeamItems.ToString(CultureInfo.InvariantCulture)} work items by id. Filters apply to these."
        : null;

    /// <summary>Whether the list has loaded and no sprint is shown.</summary>
    public bool ShowNoSprints => Lists?.Value is not null && Lists.Sprints.Count == 0;

    public string? NoSprintText => Lists is { } lists ? SprintRhythm.Of(lists.Connection.Profile).NoSprintText : null;

    public string? Error => Lists?.Error;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>The loaded list and its sprints, for the filter pickers' values.</summary>
    public SprintFilterChoices Choices() => SprintFilterRules.Choices(Lists?.Value, Lists?.Sprints ?? []);

    /// <summary>
    /// Whether the page is shown: shown, the board holds a lease on the team's list (the first lease starts it, polling on
    /// its visible interval); hidden, it gives it back, so the list stops unless another page holds one.
    /// </summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = TeamWorkItemLists.Acquire(Connection, _sync);
                _lease.IsPageVisible = true;
                _lease.Value.Changed += OnListsChanged;
                _lease.Value.PropertyChanged += OnListsPropertyChanged;
                _moved.Restart(_lease.Value.Marks);
                Apply();
            }
            else if (!value && _lease is { } lease)
            {
                lease.Value.Changed -= OnListsChanged;
                lease.Value.PropertyChanged -= OnListsPropertyChanged;
                _lease = null;
                lease.Dispose();
            }

            Detail.IsPageVisible = value;
            Detail.Selection.IsShown = value;
            OnPropertyChanged(nameof(Lists));
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(Status));
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Sprint> TeamSprints => Lists?.TeamSprints ?? [];

    /// <summary>
    /// Shows a move (Move to sprint) before a read confirms it: the moved items take their new iteration and revision
    /// until a read that started after the move is applied (<see cref="MovedOverlay"/>).
    /// </summary>
    public void Moved(IReadOnlyList<MovedItem> items)
    {
        _moved.Add(items, Lists?.Marks);
        Apply();
    }

    /// <summary>The rows in the order the page shows them, for j/k.</summary>
    public IReadOnlyList<WorkItemRowViewModel> VisibleRows() => [.. Groups.SelectMany(g => g.Rows)];

    public bool Fold(int direction)
    {
        if (Detail.Selected is not { } row || GroupOf(row) is not { } group)
        {
            return false;
        }

        if (direction > 0 && row.IsOpen && group.ChildrenOf(row).FirstOrDefault() is { } child)
        {
            Detail.Selection.SelectRow(child);
            return true;
        }

        if (direction < 0 && row.IsChild && group.StoryOf(row) is { } story)
        {
            Detail.Selection.SelectRow(story);
            return true;
        }

        return SetStoryOpen(group, row, direction > 0);
    }

    [RelayCommand]
    public void ExpandAll() => SetAllStories(open: true);

    [RelayCommand]
    public void CollapseAll() => SetAllStories(open: false);

    private void SetAllStories(bool open)
    {
        var changed = false;
        foreach (var group in Groups)
        {
            foreach (var story in group.Rows.Where(row => row.CanFold && !row.IsFoldForced && row.IsOpen != open))
            {
                if (open)
                {
                    _collapsedStories.Remove((group.SprintId, story.Id));
                }
                else
                {
                    _collapsedStories.Add((group.SprintId, story.Id));
                }

                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        if (!open && Detail.Selected is { IsChild: true } child && GroupOf(child) is { } parentGroup
            && parentGroup.StoryOf(child) is { IsFoldForced: false } parent)
        {
            Detail.Selection.SelectRow(parent);
        }

        Apply(bulkFold: true);
    }

    [RelayCommand]
    public void Refresh() => Lists?.RefreshAll();

    /// <summary>
    /// The team's backlog settings have arrived (<see cref="TeamBacklog.ReadAsync"/>): the rows are grouped again from the
    /// list already read, so a Sprint line that waited for the backlog iteration is right without a new request.
    /// </summary>
    public void BacklogSettingsRead() => Apply();

    (DateTimeOffset? At, bool Failed) IWorkItemDetailHost.LastRead => (Lists?.Source.LastUpdated, Lists?.Source.LastError is not null);

    void IWorkItemDetailHost.RefreshNow() => Lists?.RefreshNow();

    /// <summary>Completes once the team's list has loaded (at once while the page is hidden).</summary>
    /// <summary>Completes once the team's list has loaded and the detail pane has read what it shows for the selection.</summary>
    public async Task WhenLoadedAsync()
    {
        await (Lists?.WhenLoadedAsync() ?? Task.CompletedTask);
        await Detail.Selection.KeptRead.Loaded;
        await Detail.WhenIdleAsync();
    }

    public void Dispose()
    {
        IsPageVisible = false;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        Detail.Dispose();
    }

    partial void OnScopeChanged(SprintsScope value) => Apply(keep: false);

    partial void OnFilterChanged(SprintFilter value) => Apply(keep: false);

    // The groups follow the list, the scope and the filters, updated in place by id. A scope or filter the user changed
    // (keep false) may replace the selected row; nothing else does.
    private void Apply(bool bulkFold = false, bool keep = true)
    {
        if (Lists is not { Value: { } read } lists)
        {
            return;
        }

        var list = WithMoves(read);
        var scope = Scope;
        var filter = Filter;
        var sections = WorkItemRules.Group(list, lists.Sprints, item => SprintFilterRules.Matches(filter, scope, item), TeamBacklog.Known(Connection)?.BacklogIterationPath,
                type => TeamBacklog.IsStory(Connection, type))
            .Where(s => SprintFilterRules.ShowsSprint(filter, s.Sprint.Sprint.Name))
            .Where(s => !IsFiltered || s.Entries.Count > 0)
            .ToList();
        var selection = Detail.Selection;
        selection.Arrange(sections.SelectMany(s => s.Entries).Select(e => (object)e.Item.Id), keep);
        var keptIn = selection.Kept is { } kept ? GroupOf(kept) : null;
        var now = lists.AppliedAt;
        var filteringItems = !(filter with { Sprint = null }).IsEmpty;
        KeyedListDiffer.Apply(
            Groups,
            KeptWorkItem.WithSprint(sections, keptIn?.Sprint, keptIn is null ? 0 : Groups.IndexOf(keptIn)),
            group => group.SprintId,
            section => section.Sprint.Sprint.Id,
            section =>
            {
                var group = new SprintGroup(section.Sprint.Sprint.Id, selection, _collapsedStories, ToggleStory, Connection.ItemProject);
                group.Update(section, list, now, scope, filteringItems, lists.Source.LastUpdated);
                return group;
            },
            (group, section) => group.Update(section, list, now, scope, filteringItems, lists.Source.LastUpdated, bulkFold));
        if (bulkFold)
        {
            _entries.ReplaceAll(HeadersAndRows());
        }
        else
        {
            KeyedListDiffer.Apply(_entries, HeadersAndRows(), entry => entry);
        }
        OnPropertyChanged(nameof(NoMatchText));
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(ShowNoSprints));
        OnPropertyChanged(nameof(NoSprintText));
        Detail.Selection.Keep();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<object> HeadersAndRows() => [.. Groups.SelectMany(group => group.Rows.Prepend<object>(group))];

    // The sprint kept only for that row goes with it.
    private void OnKeptLeft(object? sender, EventArgs e)
    {
        if (Lists is { } lists && Groups.FirstOrDefault(g => g.Rows.Count == 0 && (IsFiltered || lists.Sprints.All(s => s.Sprint.Id != g.SprintId))) is { } gone)
        {
            _ = Groups.Remove(gone);
        }

        KeyedListDiffer.Apply(_entries, HeadersAndRows(), entry => entry);
    }

    private Task<Func<string?>> ReadKeptAsync(WorkItemRowViewModel row, CancellationToken cancellationToken) =>
        KeptWorkItem.ReadAsync(
            _links,
            row,
            Scope == SprintsScope.Mine,
            () => Lists?.Value,
            (entry, list) =>
            {
                if (GroupOf(row) is { Sprint: { } sprint })
                {
                    row.Update(entry, sprint, list, _sync.Time.GetUtcNow(), WorkItemRowStyle.Team);
                    row.RecordFetch(_sync.Time.GetUtcNow());
                    Detail.RefreshLinks();
                }
            },
            cancellationToken);

    private SprintGroup? GroupOf(WorkItemRowViewModel row) => Groups.FirstOrDefault(group => group.Rows.Contains(row));

    private void ToggleStory(WorkItemRowViewModel row)
    {
        if (GroupOf(row) is { } group)
        {
            SetStoryOpen(group, row, !row.IsOpen);
        }
    }

    private bool SetStoryOpen(SprintGroup group, WorkItemRowViewModel story, bool open)
    {
        if (!story.CanFold || story.IsFoldForced || story.IsOpen == open)
        {
            return false;
        }

        if (!open && Detail.Selected is { } selected && group.ChildrenOf(story).Contains(selected))
        {
            Detail.Selection.SelectRow(story);
        }

        if (Detail.Selection.Kept is not null)
        {
            // A kept row may stand among the story's tasks: the groups are laid out again around it.
            _ = open ? _collapsedStories.Remove((group.SprintId, story.Id)) : _collapsedStories.Add((group.SprintId, story.Id));
            Apply();
            return true;
        }

        var firstChild = _entries.IndexOf(story) + 1;
        var children = group.SetStoryOpen(story, open);
        if (open)
        {
            _entries.InsertRange(firstChild, children);
        }
        else
        {
            _entries.RemoveRange(firstChild, children.Count);
        }

        Detail.Selection.Keep();
        return true;
    }

    // A read started after a move holds it, or not: either way it is the truth now. A read started before keeps the overlay.
    private void OnListsChanged(object? sender, EventArgs e)
    {
        if (Lists is { } lists)
        {
            _moved.OnApplied(lists.Marks);
        }

        Apply();
    }

    private WorkItemList WithMoves(WorkItemList list) => _moved.IsEmpty
        ? list
        : list with
        {
            Items = [.. list.Items.Select(_moved.Apply)],
            Parents = [.. list.Parents.Select(_moved.Apply)],
        };

    private void OnListsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();
    }
}
