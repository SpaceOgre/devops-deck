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
/// The Sprints page's Backlog view: the team's stories in no sprint and those of the current and coming sprints, in
/// backlog order, each followed by its tasks and bugs (<see cref="BacklogRules"/>), with the page's scope and text filter
/// applied in memory, and the selected row in the Work items slice's detail pane (<see cref="Detail"/>), where Move to
/// sprint acts. Its list is leased only while the view is shown (<see cref="IsPageVisible"/>). After a move the groups
/// show it at once (<see cref="IWorkItemDetailHost.Moved"/>) and the refresh that follows confirms it; the selection
/// stays on the story, in its new group. A board shows one level: the requirement level, or with <see cref="LevelId"/> a
/// portfolio level's items in one list; <see cref="BacklogLevels"/> chooses which. No Avalonia types.
/// </summary>
public sealed partial class BacklogBoard : ObservableObject, IWorkItemDetailHost, IDisposable
{
    private readonly SyncEngine _sync;
    private readonly AppServices _services;
    private readonly TimeProvider _time;
    private readonly LinkedWorkItems _links;
    private readonly Dictionary<string, bool> _expanded = new(StringComparer.Ordinal);
    private readonly MovedOverlay _moved = new();
    private readonly ObservableRowList<object> _entries = [];

    // The stories whose tasks and bugs are shown: none at first (the team plans stories), kept while the page lives (through
    // refreshes, a switch to the Sprints view and back, and a move), never saved.
    private readonly HashSet<int> _openStories = [];
    private ConnectionShared<BacklogLists>.Lease? _lease;

    /// <summary>Raised with a group's key when its Plan button is pressed.</summary>
    public event EventHandler<string>? PlanRequested;

    private void OnPlanned(BacklogGroup group) => PlanRequested?.Invoke(this, group.Key);

    public BacklogBoard(ActiveConnection connection, AppServices services, IItemOpener? opener = null, string? levelId = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        LevelId = levelId;
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Opener = opener;
        _sync = services.Sync;
        _services = services;
        _time = services.Time;
        Entries = new(_entries);
        Detail = new WorkItemDetailViewModel(this, services.Actions, services.Launcher, services.Clipboard, VisibleRows)
        {
            Services = WorkItemPaneServices.For(connection, services),
        };
        _links = new LinkedWorkItems(connection, services.Sync.Store, services.Time);
        Detail.Selection.ReadKeptWith(services.Sync.Visibility, () => Lists?.Value, ReadKeptAsync);
        Detail.Selection.GoneReason = RowSelection.NoLongerListed;
        Detail.Selection.KeptLeft += OnKeptLeft;
        Detail.Selection.SelectionChanged += OnUserSelected;
        Detail.Selection.RowPicked += OnUserSelected;
    }

    /// <summary>Raised after the groups' rows changed and the selection was kept.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>The portfolio level shown, or null: the requirement level.</summary>
    public string? LevelId { get; }

    public ActiveConnection Connection { get; }

    public IItemOpener? Opener { get; }

    public WorkItemDetailViewModel Detail { get; }

    /// <summary>The backlog, then the current and coming sprints.</summary>
    public ObservableCollection<BacklogGroup> Groups { get; } = [];

    /// <summary>The headers and visible work items in scroll order, for the virtualized list.</summary>
    public ReadOnlyObservableCollection<object> Entries { get; }

    /// <summary>The backlog's lists while the view is shown; null while it is hidden.</summary>
    public BacklogLists? Lists => _lease?.Value;

    /// <summary>Everyone or Mine (the page's).</summary>
    [ObservableProperty]
    public partial SprintsScope Scope { get; set; }

    /// <summary>The page's text filter (title words or id).</summary>
    [ObservableProperty]
    public partial string? Text { get; set; }

    /// <summary>Whether a portfolio level's completed and removed items are listed too, in a group of their own; off at start.</summary>
    [ObservableProperty]
    public partial bool ShowsFinished { get; set; }

    /// <summary>The tick's text, by the level's own states (<c>Show approved and rejected</c>); null on the requirement level, or without such states.</summary>
    public string? FinishedText => Lists?.Value is { Level: not null } list && BacklogRules.FinishedWords(list) is { Length: > 0 } words ? $"Show {words}" : null;

    /// <summary>The count line of the requirement level, once loaded.</summary>
    [ObservableProperty]
    public partial string? CountText { get; private set; }

    /// <summary>The line when the stories or their children stopped at their cap, else null.</summary>
    public string? CutText => Lists?.Value switch
    {
        { MayHaveMore: true } => $"Showing the first {LoadBacklog.MaxStories.ToString(CultureInfo.InvariantCulture)} items in backlog order. The filter applies to these.",
        { ChildrenMayHaveMore: true } => $"Showing the first {LoadBacklog.MaxChildren.ToString(CultureInfo.InvariantCulture)} items under these: a move reads an item's children first.",
        _ => null,
    };

    /// <summary>The one line when the team's configuration has no requirement level, else null.</summary>
    public string? NoLevelText => Lists?.Value is { Backlog.RequirementTypes.Count: 0 }
        ? "The team's backlog configuration has no requirement level, so there is nothing to list."
        : null;

    public string? Error => Lists?.Error;

    public string Status => Lists?.Status ?? string.Empty;

    /// <summary>Whether the view is shown: shown, it holds a lease on the backlog's lists; hidden, it gives it back.</summary>
    public bool IsPageVisible
    {
        get => _lease is not null;
        set
        {
            if (value && _lease is null)
            {
                _lease = BacklogLists.Acquire(Connection, _sync, LevelId);
                _lease.Value.WithFinished = ShowsFinished;
                _lease.IsPageVisible = true;
                _lease.Value.Changed += OnListsChanged;
                _lease.Value.PropertyChanged += OnListsPropertyChanged;
                _moved.Restart(_lease.Value.Marks);
                _orders.Restart();
                Apply();
            }
            else if (!value && _lease is { } lease)
            {
                // A move still waiting out its pause is sent when the view is left.
                Drop = null;
                SendWaitingMove();
                lease.Value.Changed -= OnListsChanged;
                lease.Value.PropertyChanged -= OnListsPropertyChanged;
                StopNewStory();
                _lease = null;
                lease.Dispose();
            }

            Detail.IsPageVisible = value;
            Detail.Selection.IsShown = value;
            OnPropertyChanged(nameof(Lists));
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(Status));
            OnNewStoryChanged();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Sprint> TeamSprints => Lists?.Value?.Sprints ?? [];

    /// <summary>The rows in the order the view shows them (open groups only), for j/k.</summary>
    public IReadOnlyList<WorkItemRowViewModel> VisibleRows() => [.. Groups.SelectMany(g => g.Rows)];

    [RelayCommand]
    public void Refresh() => Lists?.RefreshAll();

    (DateTimeOffset? At, bool Failed) IWorkItemDetailHost.LastRead => (Lists?.Source.LastUpdated, Lists?.Source.LastError is not null);

    void IWorkItemDetailHost.RefreshNow() => ReadAgain();

    // After a write: the stories, not what the team's lists keep (F5 reads that too).
    private void ReadAgain() => Lists?.RefreshNow();

    // Move to sprint changes the story's group: a move within it that still waits goes first.
    Task IWorkItemDetailHost.BeforeMoveAsync() => HasUnsentMove ? FlushMovesAsync() : Task.CompletedTask;

    /// <summary>
    /// Shows a move before a read started after it confirms it (<see cref="MovedOverlay"/>), and opens the group the moved
    /// items land in, so the story stays selected there (a coming sprint's group is closed until opened).
    /// </summary>
    public void Moved(IReadOnlyList<MovedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _moved.Add(items, Lists?.Marks);
        foreach (var path in items.Select(i => i.IterationPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var sprint = TeamSprints.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
            _expanded[sprint is null ? BacklogRules.BacklogKey : BacklogRules.KeyOf(sprint)] = true;
        }

        Apply();
    }

    /// <summary>Completes once the backlog has loaded and the detail pane has read what it shows for the selection.</summary>
    public async Task WhenLoadedAsync()
    {
        await (Lists?.WhenLoadedAsync() ?? Task.CompletedTask);
        await _readingFinished;
        await Detail.Selection.KeptRead.Loaded;
        await Detail.WhenIdleAsync();
    }

    /// <summary>Opens or closes the story <paramref name="id"/>'s tasks and bugs; false when it is not a story with any shown.</summary>
    public bool SetStoryOpen(int id, bool open)
    {
        var group = GroupOfStory(id);
        if (group?.Rows.FirstOrDefault(r => r.Id == id && r.IsStoryHeader) is not { CanFold: true } story
            || (!open && story.IsFoldForced) || story.IsOpen == open)
        {
            return false;
        }

        if (open)
        {
            _openStories.Add(id);
        }
        else
        {
            // Closing the story of the selected task or bug selects the story first, so the selection never goes out of sight.
            if (Detail.Selected is { IsChild: true, Snapshot.ParentId: { } parent } && parent == id)
            {
                Detail.Selection.SelectRow(story);
            }

            _openStories.Remove(id);
        }

        var firstChild = group.Rows.IndexOf(story) + 1;
        var firstEntry = _entries.IndexOf(story) + 1;
        var previousCount = group.Rows.Count;
        group.UpdateRows(_openStories);
        if (Detail.Selection.Kept is not null)
        {
            // A kept row may stand among the story's tasks: the entries follow the group.
            FinishRowsChange();
            return true;
        }

        var change = group.Rows.Count - previousCount;
        if (open)
        {
            _entries.InsertRange(firstEntry, [.. group.Rows.Skip(firstChild).Take(change)]);
        }
        else
        {
            _entries.RemoveRange(firstEntry, -change);
        }

        NotifyRowsChanged();
        return true;
    }

    [RelayCommand]
    public void ExpandAll()
    {
        foreach (var group in Groups)
        {
            _expanded[group.Key] = group.IsExpanded = true;
            _openStories.UnionWith(group.FoldableStories);
        }

        UpdateAllFolds();
    }

    [RelayCommand]
    public void CollapseAll()
    {
        var selected = Detail.Selected;
        if (selected is { IsChild: true, Snapshot.ParentId: { } parent }
            && VisibleRows().FirstOrDefault(r => r.Id == parent && r.IsStoryHeader) is { IsFoldForced: false } story)
        {
            Detail.Selection.SelectRow(story);
        }

        foreach (var group in Groups)
        {
            _expanded[group.Key] = group.IsExpanded = group.HasMatches || (selected is not null && group.Rows.Contains(selected));
            _openStories.ExceptWith(group.FoldableStories);
        }

        UpdateAllFolds();
    }

    /// <summary>
    /// Left (-1) or Right (+1) in the list: Right opens the selected story, or on an open one goes to its first task or bug;
    /// Left closes it, or on a task or bug goes to its story. False when there is nothing to do, so the key stays the list's.
    /// </summary>
    public bool Fold(int direction)
    {
        if (Detail.Selected is not { } row)
        {
            return false;
        }

        var rows = VisibleRows();
        if (row.IsStoryHeader && row.CanFold)
        {
            if (direction > 0 && !row.IsOpen)
            {
                return SetStoryOpen(row.Id, true);
            }

            if (direction > 0)
            {
                var index = rows.ToList().IndexOf(row);
                if (index >= 0 && index + 1 < rows.Count && rows[index + 1].IsChild)
                {
                    Detail.Selection.SelectRow(rows[index + 1]);
                    return true;
                }

                return false;
            }

            return SetStoryOpen(row.Id, false);
        }

        if (direction < 0 && row is { IsChild: true, Snapshot.ParentId: { } parent }
            && rows.FirstOrDefault(r => r.Id == parent && r.IsStoryHeader) is { } story)
        {
            Detail.Selection.SelectRow(story);
            return true;
        }

        return false;
    }

    /// <summary>Opens the story of task or bug <paramref name="id"/> when it is hidden under it; false when there is none to open.</summary>
    public bool Reveal(int id)
    {
        if (Lists?.Value?.Children.FirstOrDefault(c => c.Id == id) is not { ParentId: { } parent } || !_openStories.Add(parent))
        {
            return false;
        }

        if (GroupOfStory(parent) is { } group)
        {
            group.UpdateRows(_openStories);
            FinishRowsChange();
        }

        return true;
    }

    /// <summary>Opens or closes the group <paramref name="key"/> (<c>--action backlog-group:&lt;sprint name|backlog&gt;</c>); false when there is none.</summary>
    public bool ToggleGroup(string name)
    {
        var group = Groups.FirstOrDefault(g => g.Title.Split(" · ")[0].Equals(name, StringComparison.OrdinalIgnoreCase));
        if (group is null)
        {
            return false;
        }

        group.Toggle();
        return true;
    }

    public void Dispose()
    {
        IsPageVisible = false;
        _disposed = true;
        Detail.Selection.KeptLeft -= OnKeptLeft;
        Detail.Dispose();
    }

    partial void OnScopeChanged(SprintsScope value) => Apply(keep: false);

    partial void OnTextChanged(string? value) => Apply(keep: false);

    // The read the tick asked for.
    private Task _readingFinished = Task.CompletedTask;

    // Turned on, they are read now; turned off, they go at once and the next read leaves them out.
    partial void OnShowsFinishedChanged(bool value)
    {
        if (Lists is { } lists)
        {
            lists.WithFinished = value;
            _readingFinished = value ? lists.Source.RefreshNowAsync() : Task.CompletedTask;
        }

        Apply(keep: false);
    }

    // The groups follow the list (with the moves not yet confirmed), the scope and the filter, updated in place by key. A
    // scope or filter the user changed (keep false) may replace the selected row; a read or a move does not.
    private void Apply(bool keep = true)
    {
        if (Lists is not { Value: { } read } lists)
        {
            return;
        }

        _lastRead = read;
        var list = WithMoves(ShowsFinished ? read : read with { Finished = null });
        var scope = Scope;
        var filter = SprintFilter.None with { Text = string.IsNullOrWhiteSpace(Text) ? null : Text };
        var filtered = !filter.IsEmpty;
        Func<WorkItemSnapshot, bool>? include = filtered || scope == SprintsScope.Mine
            ? item => SprintFilterRules.Matches(filter, scope, item)
            : null;
        var now = lists.AppliedAt;
        var rhythm = SprintRhythm.Of(lists.Connection.Profile);
        var sections = BacklogRules.Group(list, SprintPhaseRules.Today(_time), rhythm, include);
        var items = list.AsWorkItems;
        Detail.Selection.Arrange(sections.SelectMany(s => s.Entries).Select(e => (object)e.Item.Id), keep);
        KeyedListDiffer.ApplyRows(
            Groups,
            sections,
            group => group.Key,
            section => section.Key,
            key => new BacklogGroup(key, Detail.Selection, OnToggled, OnStoryToggled, OnPlanned, Connection.ItemProject),
            UpdateGroup);
        CountText = BacklogRules.CountText(sections);
        OnPropertyChanged(nameof(CutText));
        OnPropertyChanged(nameof(NoLevelText));
        OnPropertyChanged(nameof(FinishedText));
        OnNewStoryChanged();
        _openStory?.UpdateEnds(NewStoryRules.Ends(list));
        FinishRowsChange();
        SelectCreated();

        void UpdateGroup(BacklogGroup group, BacklogSection section) =>
            group.Update(section, list.Backlog, items, rhythm, now, scope, IsExpanded(section), filtered, _openStories, lists.Source.LastUpdated);
    }

    private void FinishRowsChange(bool bulkFold = false)
    {
        if (bulkFold)
        {
            _entries.ReplaceAll(HeadersAndRows());
        }
        else
        {
            ShowEntries();
        }
        NotifyRowsChanged();
    }

    private void ShowEntries() => KeyedListDiffer.Apply(_entries, HeadersAndRows(), entry => entry);

    private List<object> HeadersAndRows() => [.. Groups.SelectMany(group => group.Rows.Prepend<object>(group))];

    private void OnKeptLeft(object? sender, EventArgs e) => ShowEntries();

    private Task<Func<string?>> ReadKeptAsync(WorkItemRowViewModel row, CancellationToken cancellationToken) =>
        KeptWorkItem.ReadAsync(
            _links,
            row,
            Scope == SprintsScope.Mine,
            () => Lists?.Value?.AsWorkItems,
            (entry, list) =>
            {
                Groups.FirstOrDefault(g => g.Rows.Contains(row))?.ShowKept(row, entry, list, _time.GetUtcNow());
                Detail.RefreshLinks();
            },
            cancellationToken);

    private void NotifyRowsChanged()
    {
        _keeping = true;
        try
        {
            Detail.Selection.Keep();
        }
        finally
        {
            _keeping = false;
        }

        Detail.ActionsChanged();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsExpanded(BacklogSection section) =>
        _expanded.TryGetValue(section.Key, out var open) ? open : section.IsBacklog || section.IsCurrent;

    private void OnStoryToggled(WorkItemRowViewModel story) => SetStoryOpen(story.Id, !story.IsOpen);

    private BacklogGroup? GroupOfStory(int id) => Groups.FirstOrDefault(g => g.Rows.Any(r => r.Id == id && r.IsStoryHeader));

    private void UpdateAllFolds()
    {
        foreach (var group in Groups)
        {
            group.UpdateRows(_openStories, bulkFold: true);
        }

        FinishRowsChange(bulkFold: true);
    }

    private void OnToggled(BacklogGroup group)
    {
        _expanded[group.Key] = group.IsExpanded;
        group.UpdateRows(_openStories);
        FinishRowsChange();
    }

    // The moves sent since the last read, shown before the refresh confirms them.
    private BacklogList WithMoves(BacklogList list) => _moved.IsEmpty && _orders.IsEmpty
        ? list
        : list with
        {
            Stories = WithOrder([.. list.Stories.Select(_moved.Apply)]),
            Children = [.. list.Children.Select(_moved.Apply)],
        };

    private void OnListsChanged(object? sender, EventArgs e)
    {
        // A read started after the move: what it says replaces what the app showed meanwhile. One started before keeps it.
        if (Lists is { } lists)
        {
            _moved.OnApplied(lists.Marks);
            DropShownMoves(lists.Marks);
        }

        Apply();
    }

    private void OnListsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Status));
        Detail.Top.RefreshRead();
    }
}
