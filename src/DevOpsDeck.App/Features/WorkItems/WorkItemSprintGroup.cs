using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// One relevant sprint in the work item list, with its phase and its rows (stories, their tasks and bugs, then items
/// that stand alone). Part of the slice's public contract. Rows are diffed in place by id.
/// </summary>
public sealed partial class WorkItemSprintGroup(Guid sprintId, WorkItemDetailViewModel detail, Guid? project = null) : ObservableObject
{
    public Guid SprintId { get; } = sprintId;

    /// <summary>The selection every group's list binds to.</summary>
    public WorkItemDetailViewModel Detail { get; } = detail;

    public RowGroup<WorkItemRowViewModel> Rows { get; } = [];

    /// <summary>The sprint the rows were grouped by.</summary>
    internal SprintInPhase? Sprint { get; private set; }

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>The whole header: <c>Sprint 23 · test · 5 days left</c>, without phases <c>Sprint 23, 5 days left</c>.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>What the header says after the sprint's name: <c>test · 5 days left</c>, without phases <c>5 days left</c>.</summary>
    [ObservableProperty]
    public partial string AfterName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial SprintPhase? Phase { get; private set; }

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The number of my items (story headers that are not mine and a kept row left out), for the header's count.</summary>
    public string Count => Rows.Count(r => r is { Snapshot.IsMine: true, IsKept: false }).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public void Update(WorkItemSection section, WorkItemList list, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(section);
        var sprint = section.Sprint;
        Sprint = sprint;
        Name = sprint.Sprint.Name;
        Phase = sprint.Phase;
        Title = sprint.Title;
        AfterName = sprint.Beside;
        var known = Rows.ToDictionary(row => row.Id);
        var rows = new List<WorkItemRowViewModel>(section.Entries.Count);
        foreach (var entry in section.Entries)
        {
            var row = known.GetValueOrDefault(entry.Item.Id) ?? new WorkItemRowViewModel(entry.Item.Id, project);
            row.Update(entry, sprint, list, now);
            rows.Add(row);
        }

        Detail.Selection.Fill(Rows, rows);
        CountAgain();
    }

    internal void CountAgain()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Count));
    }
}
