using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// One relevant sprint on the Sprints page, headed as on home (<c>Sprint 23 · test · 5 days left</c>), with the team's
/// rows in it: each story and its tasks and bugs, then the items without a story. Rows are diffed in place by id.
/// </summary>
public sealed partial class SprintGroup(
    Guid sprintId, RowSelection<WorkItemRowViewModel> selection, ISet<(Guid SprintId, int StoryId)> collapsed, Action<WorkItemRowViewModel> toggleStory, Guid? project = null) : ObservableObject
{
    private Dictionary<int, WorkItemRowViewModel> _rowsById = [];
    private ILookup<int, WorkItemRowViewModel> _children = Array.Empty<WorkItemRowViewModel>().ToLookup(row => row.Id);

    public Guid SprintId { get; } = sprintId;

    public RowGroup<WorkItemRowViewModel> Rows { get; } = [];

    /// <summary>The sprint the rows were grouped by.</summary>
    internal SprintInPhase? Sprint { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>
    /// The header's count: the rows that are this sprint's items and match the scope and filters (a story shown only as
    /// the header of matching children, or heading children from another sprint, is left out).
    /// </summary>
    [ObservableProperty]
    public partial string Count { get; private set; } = "0";

    /// <summary>The line in place of the rows when the sprint has none in the scope, else null.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    public void Update(WorkItemSection section, WorkItemList list, DateTimeOffset now, SprintsScope scope, bool filteringItems, DateTimeOffset? fetchedAt = null, bool bulkFold = false)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(list);
        var sprint = section.Sprint;
        Sprint = sprint;
        Title = sprint.Title;
        var previous = _rowsById;
        var rows = new List<WorkItemRowViewModel>(section.Entries.Count);
        _rowsById = new(section.Entries.Count);
        foreach (var entry in section.Entries)
        {
            var id = entry.Item.Id;
            var row = previous.GetValueOrDefault(id) ?? Rows.FirstOrDefault(r => r.Id == id) ?? new WorkItemRowViewModel(id, project);
            row.Update(entry, sprint, list, now, WorkItemRowStyle.Team);
            row.RecordFetch(fetchedAt);
            _rowsById.Add(id, row);
            rows.Add(row);
        }

        _children = rows.Where(row => row.IsChild).ToLookup(row => row.Snapshot!.ParentId!.Value);
        var visible = new List<WorkItemRowViewModel>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var canFold = row.IsStoryHeader && _children.Contains(row.Id);
            var forced = canFold && (filteringItems || (scope == SprintsScope.Mine && section.Entries[index].IsContext));
            row.SetFold(canFold, canFold && (forced || !collapsed.Contains((SprintId, row.Id))), forced, toggleStory);
            if (!row.IsChild || StoryOf(row)?.IsOpen == true)
            {
                visible.Add(row);
            }
        }

        if (bulkFold)
        {
            Rows.ReplaceAll(selection.WithKept(Rows, visible));
        }
        else
        {
            selection.Fill(Rows, visible);
        }
        selection.Kept?.SetFold(false, false, false, toggleStory);
        Count = CountOf(section).ToString(CultureInfo.InvariantCulture);
        EmptyText = Rows.Count > 0
            ? null
            : scope == SprintsScope.Mine ? "Nothing is assigned to you in this sprint." : "Nothing is planned in this sprint.";
    }

    internal WorkItemRowViewModel? StoryOf(WorkItemRowViewModel row) =>
        row.Snapshot?.ParentId is { } parent && _rowsById.GetValueOrDefault(parent) is { IsStoryHeader: true } story ? story : null;

    internal IEnumerable<WorkItemRowViewModel> ChildrenOf(WorkItemRowViewModel story) => _children[story.Id];

    internal IReadOnlyList<WorkItemRowViewModel> SetStoryOpen(WorkItemRowViewModel story, bool open)
    {
        var firstChild = Rows.IndexOf(story) + 1;
        var children = _children[story.Id].ToArray();
        story.SetFold(story.CanFold, open, story.IsFoldForced, toggleStory);
        if (open)
        {
            collapsed.Remove((SprintId, story.Id));
            Rows.InsertRange(firstChild, children);
        }
        else
        {
            collapsed.Add((SprintId, story.Id));
            Rows.RemoveRange(firstChild, children.Length);
        }

        return children;
    }

    /// <summary>The rows a group's header counts: its own items that are not only context.</summary>
    public static int CountOf(WorkItemSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        return section.Entries.Count(e => !e.IsContext
            && string.Equals(e.Item.IterationPath, section.Sprint.Sprint.Path, StringComparison.OrdinalIgnoreCase));
    }
}
