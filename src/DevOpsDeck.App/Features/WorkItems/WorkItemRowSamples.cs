using DevOpsDeck.App.Features.Sprints;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One invented work item row and the style it is drawn in.</summary>
/// <param name="Row">The row.</param>
/// <param name="Case">What it shows, for a test's message.</param>
public sealed record WorkItemRowSampleRow(WorkItemRowViewModel Row, string Case);

/// <summary>
/// Invented work items for the gallery's "Work item rows" section and <c>WorkItemRowLayoutTests</c>: no real
/// organisation, project or person. Each one shows a case the row must handle, in this order: a team story with its
/// children's progress and two environment badges, its task with three environment badges and a long title (indented
/// under it), an unassigned bug under it, a story that is not mine as home shows it (the assignee, no progress), and a
/// task of mine with nothing on its second line but its state.
/// </summary>
public static class WorkItemRowSamples
{
    /// <summary>The time the samples' ages are counted from.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private static readonly Sprint _sprint = new(Guid.Parse("5a3c1e00-0000-4000-8000-000000005123"), "Sprint 23", @"Sample\Sprint 23",
        new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero));

    private static readonly SprintInPhase _phase = new(_sprint, SprintPhase.Test, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 18), 5);

    private static readonly IReadOnlyList<WorkItemState> _states =
    [
        new("New", WorkItemStateCategory.Proposed, "b2b2b2"),
        new("Active", WorkItemStateCategory.InProgress, "007acc"),
        new("Resolved", WorkItemStateCategory.Resolved, "ff9d00"),
        new("Ready to verify", WorkItemStateCategory.Resolved, "fbd144"),
        new("Closed", WorkItemStateCategory.Completed, "339933"),
    ];

    private static readonly IReadOnlyList<WorkItemTypeStates> _types =
    [
        new("User Story", _states, "009CCC", WorkItemTypeStates.CurrentVersion),
        new("Task", _states, "F2CB1D", WorkItemTypeStates.CurrentVersion),
        new("Bug", _states, "CC293D", WorkItemTypeStates.CurrentVersion),
    ];

    /// <summary>Fresh rows in the gallery's order (see the class summary).</summary>
    public static IReadOnlyList<WorkItemRowSampleRow> Rows()
    {
        var story = Item(5201, "User Story", "Export the quarterly statements as PDF", "Active", "Kim Sample", hoursAgo: 3, isMine: false) with
        {
            Deployed = [Field("Test", "v3.1.0"), Field("Prod", "v3.1.0")],
        };
        var task = Item(5202, "Task", "Lay out the statement's totals table so that long tenant names and currency columns wrap instead of overflowing the page", "Closed",
            "Alex Example", hoursAgo: 26, isMine: true, parent: 5201) with
        {
            Deployed = [Field("Test", "v3.1.0"), Field("Prod", "v3.1.0"), Field("Demo", "v3.0.2")],
        };
        var bug = Item(5203, "Bug", "Page numbers restart on every statement", "New", assignedTo: null, hoursAgo: 0.5, isMine: false, parent: 5201);
        var otherStory = Item(5210, "User Story", "Remind customers of unpaid invoices", "Ready to verify", "Robin Sample", hoursAgo: 50, isMine: false);
        var mine = Item(5211, "Task", "Write the reminder e-mail template", "Active", "Alex Example", hoursAgo: 1, isMine: true, parent: 5210);
        var list = new WorkItemList([_sprint], [story, task, bug, otherStory, mine], [], _types);
        return
        [
            new(Row(new WorkItemEntry(story, WorkItemRowKind.Story), list, WorkItemRowStyle.Team), "a team story with progress and environments"),
            new(Row(new WorkItemEntry(task, WorkItemRowKind.Child), list, WorkItemRowStyle.Team), "a task with three environments and a long title"),
            new(Row(new WorkItemEntry(bug, WorkItemRowKind.Child), list, WorkItemRowStyle.Team), "an unassigned bug"),
            new(Row(new WorkItemEntry(otherStory, WorkItemRowKind.Story), list, WorkItemRowStyle.Mine), "a story not mine on home"),
            new(Row(new WorkItemEntry(mine, WorkItemRowKind.Child), list, WorkItemRowStyle.Mine), "a task of mine on home: its assignee as on the Sprints page"),
        ];
    }

    private static WorkItemRowViewModel Row(WorkItemEntry entry, WorkItemList list, WorkItemRowStyle style)
    {
        var row = new WorkItemRowViewModel(entry.Item.Id);
        row.Update(entry, _phase, list, Now, style);
        return row;
    }

    private static DeployedField Field(string environment, string value) =>
        new(environment, $"Custom.On{environment}", value, environment switch { "Test" => "#E07B39", "Prod" => "#3FA34D", _ => "#2BA39A" });

    private static WorkItemSnapshot Item(int id, string type, string title, string state, string? assignedTo, double hoursAgo, bool isMine, int? parent = null) => new(
        Id: id,
        Rev: 1,
        Type: type,
        Title: title,
        State: state,
        AssignedToId: assignedTo is null ? null : Guid.Parse($"7b1d2e00-0000-4000-8000-0000000052{id % 100:00}"),
        AssignedTo: assignedTo,
        IterationPath: _sprint.Path,
        ParentId: parent,
        ChangedAt: Now.AddHours(-hoursAgo),
        Description: string.Empty,
        IsMine: isMine);
}
