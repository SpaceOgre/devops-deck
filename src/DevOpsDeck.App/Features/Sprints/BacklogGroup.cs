using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// One group of the Backlog view (the backlog, or a current or coming sprint): its header, whether it is open, and its
/// rows while open. Rows are diffed in place by id.
/// </summary>
public sealed partial class BacklogGroup(
    string key, RowSelection<WorkItemRowViewModel> selection, Action<BacklogGroup> toggled, Action<WorkItemRowViewModel> storyToggled, Action<BacklogGroup>? planned = null, Guid? project = null) : ObservableObject
{
    private SectionContent? _content;

    public string Key { get; } = key;

    public RowGroup<WorkItemRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The number of stories it holds that match the scope and the filter; on a portfolio level with what they are (<c>5 open</c>).</summary>
    [ObservableProperty]
    public partial string Count { get; private set; } = "0";

    /// <summary>Whether its rows are shown: the backlog and the current sprints are, the coming ones not until opened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    public partial bool IsExpanded { get; set; }

    /// <summary>The header button's text, for screen readers and the tooltip: <c>Hide the items of Sprint 25</c>.</summary>
    public string ToggleText => IsExpanded ? $"Hide the items of {Name}" : $"Show the items of {Name}";

    /// <summary>The group's name without its dates or phase: <c>Backlog</c>, <c>Sprint 25</c>.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>The line in place of the rows when the group is open and holds none, else null.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>Whether the group is a current or coming sprint, which Plan can open.</summary>
    [ObservableProperty]
    public partial bool CanPlan { get; private set; }

    /// <summary>The Plan button's text for screen readers and the tooltip.</summary>
    public string PlanText => $"Plan {Name}: open the Plan view with it on the right";

    /// <summary>Opens the Plan view with this sprint on the right.</summary>
    [RelayCommand]
    public void Plan() => planned?.Invoke(this);

    /// <summary>Opens or closes the group.</summary>
    [RelayCommand]
    public void Toggle()
    {
        IsExpanded = !IsExpanded;
        toggled(this);
    }

    /// <summary>
    /// Applies a section from a new read or filter and updates its rows.
    /// </summary>
    public void Update(
        BacklogSection section,
        TeamBacklog backlog,
        WorkItemList items,
        SprintRhythm rhythm,
        DateTimeOffset now,
        SprintsScope scope,
        bool isExpanded,
        bool isFiltered,
        IReadOnlySet<int> open,
        DateTimeOffset? fetchedAt = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(rhythm);
        Title = section.Title;
        Name = section.IsBacklog && !section.IsLevel ? "the backlog" : section.Name;
        OnPropertyChanged(nameof(ToggleText));
        CanPlan = !section.IsBacklog && !section.IsUndated;
        OnPropertyChanged(nameof(PlanText));
        var note = section.CountNote is { Length: > 0 } words && char.IsLetter(words[0]) ? $" {words}" : section.CountNote;
        Count = string.Create(CultureInfo.InvariantCulture, $"{section.Count}{note}");
        IsExpanded = isExpanded;
        _content = new(section, backlog, items, now, scope, isFiltered,
            SprintPhaseRules.Relevant(items.Sprints, DateOnly.FromDateTime(now.UtcDateTime), rhythm.WithoutReleasing), fetchedAt);
        UpdateRows(open, updateContent: true);
    }

    internal IEnumerable<int> FoldableStories => _content?.Section.Entries
        .Where(entry => entry.Kind == WorkItemRowKind.Child && entry.Item.ParentId.HasValue)
        .Select(entry => entry.Item.ParentId!.Value) ?? [];

    internal bool HasMatches => _content is { IsFiltered: true, Section.Entries.Count: > 0 };

    internal void UpdateRows(IReadOnlySet<int> open, bool updateContent = false, bool bulkFold = false)
    {
        if (_content is not { } content)
        {
            return;
        }

        var (section, backlog, items, now, scope, isFiltered, relevant, fetchedAt) = content;
        var shownRows = IsExpanded ? BacklogRules.Rows(section.Entries, open, isFiltered) : [];
        var existing = Rows.ToDictionary(row => row.Id);
        IReadOnlyList<WorkItemRowViewModel> rows = [.. shownRows.Select(shown =>
        {
            if (!existing.TryGetValue(shown.Entry.Item.Id, out var row))
            {
                return Create(shown);
            }

            Update(row, shown);
            return row;
        })];
        if (bulkFold || !IsExpanded)
        {
            // Closing the group is the user's own change: a kept row goes with the others.
            Rows.ReplaceAll(IsExpanded ? selection.WithKept(Rows, rows) : rows);
        }
        else
        {
            selection.Fill(Rows, rows);
        }

        WorkItemRowViewModel Create(BacklogRow shown)
        {
            var row = new WorkItemRowViewModel(shown.Entry.Item.Id, project);
            Show(row, shown);
            return row;
        }

        void Update(WorkItemRowViewModel row, BacklogRow shown)
        {
            if (updateContent)
            {
                Show(row, shown);
            }
            else if (row.IsOpen != shown.IsOpen)
            {
                row.SetFold(shown.CanFold, shown.IsOpen, shown.IsForced, storyToggled);
            }
        }

        string? Note(WorkItemEntry entry) => section.IsLevel ? BacklogRules.ParentNote(entry.Item, items)
            : section.IsBacklog ? BacklogRules.IterationNote(entry.Item, backlog) : null;
        void Show(WorkItemRowViewModel row, BacklogRow shown)
        {
            row.UpdateListed(shown.Entry, WorkItemRules.SprintLine(shown.Entry.Item.IterationPath, relevant, items.Sprints, backlog.BacklogIterationPath), items, now, WorkItemRowStyle.Team, Note(shown.Entry));
            row.RecordFetch(fetchedAt);
            if (!section.IsLevel)
            {
                // A portfolio level lists no children, so its rows need no room for a chevron.
                row.SetFold(shown.CanFold, shown.IsOpen, shown.IsForced, storyToggled);
            }
        }

        EmptyText = !IsExpanded || section.Entries.Count > 0 || Rows.Count > 0
            ? null
            : isFiltered ? "Nothing here matches the filter."
            : scope == SprintsScope.Mine ? "Nothing here is assigned to you."
            : section.IsLevel ? section.Key == BacklogRules.BacklogKey ? "Nothing open has a place here yet." : "None."
            : section.IsBacklog ? "Nothing is waiting on the backlog." : "Nothing is planned in this sprint yet.";
    }

    /// <summary>Shows the kept row as read by id; it has no tasks to open here.</summary>
    internal void ShowKept(WorkItemRowViewModel row, WorkItemEntry entry, WorkItemList list, DateTimeOffset now)
    {
        if (_content is { } content)
        {
            row.UpdateListed(entry, WorkItemRules.SprintLine(entry.Item.IterationPath, content.Relevant, list.Sprints, content.Backlog.BacklogIterationPath), list, now, WorkItemRowStyle.Team);
            row.RecordFetch(now);
            if (!content.Section.IsLevel)
            {
                row.SetFold(false, false, false, storyToggled);
            }
        }
    }

    private sealed record SectionContent(
        BacklogSection Section, TeamBacklog Backlog, WorkItemList Items, DateTimeOffset Now,
        SprintsScope Scope, bool IsFiltered, IReadOnlyList<SprintInPhase> Relevant, DateTimeOffset? FetchedAt);
}
