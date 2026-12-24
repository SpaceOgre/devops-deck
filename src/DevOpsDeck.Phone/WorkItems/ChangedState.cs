using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Sprints;

namespace DevOpsDeck.Phone.WorkItems;

/// <summary>
/// The state that Azure DevOps answered a work item has now. Every page that shows the item puts it in what it read before, until
/// it reads again: none shows the old state beside one that has the new.
/// </summary>
/// <param name="Id">The work item's number.</param>
/// <param name="Rev">Its revision.</param>
/// <param name="State">The state's name.</param>
/// <param name="Category">Its category.</param>
/// <param name="Colour">Its colour, or null.</param>
internal sealed record ChangedState(int Id, int Rev, string State, WorkItemStateCategory Category, HexColour? Colour)
{
    internal static ChangedState Of(int id, int rev, string state, IReadOnlyList<WorkItemState> states) =>
        new(id, rev, state, WorkItemRules.CategoryOf(states, state), WorkItemRules.ColourOf(states, state));

    internal WorkItemSnapshot In(WorkItemSnapshot item) => item.Id == Id ? item with { Rev = Rev, State = State } : item;

    internal LinkedWorkItem In(LinkedWorkItem item) =>
        item.Id == Id ? item with { Snapshot = In(item.Snapshot), StateColour = Colour, StateStatus = WorkItemRules.Status(Category) } : item;

    internal WorkItemRow In(WorkItemRow row) => row.Id != Id ? row : row with
    {
        State = State,
        Status = WorkItemRules.Status(Category),
        StateColour = Colour?.ToString(),
        IsStarted = row.IsStarted is null ? null : Category is WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved,
    };

    /// <summary>My work items: one that is done is none of them any more.</summary>
    internal IReadOnlyList<WorkItemRow> InMine(IReadOnlyList<WorkItemRow> rows) =>
        [.. rows.Where(r => r.Id != Id || Category is not (WorkItemStateCategory.Completed or WorkItemStateCategory.Removed)).Select(In)];

    internal IReadOnlyList<WorkItemRow> In(IReadOnlyList<WorkItemRow> rows) => [.. rows.Select(In)];

    internal SprintItems In(SprintItems items) => items with
    {
        List = In(items.List),
        Elsewhere = items.Elsewhere is { } elsewhere ? In(elsewhere) : null,
        Backlog = items.Backlog is { } backlog
            ? backlog with { Stories = In(backlog.Stories), Children = In(backlog.Children), Parents = backlog.Parents is { } parents ? In(parents) : null }
            : null,
    };

    internal WorkItemFamily In(WorkItemFamily family) => family with { Parent = family.Parent is { } parent ? In(parent) : null, Children = In(family.Children), Counted = In(family.Counted) };

    internal VersionContents In(VersionContents contents) =>
        contents with { Groups = [.. contents.Groups.Select(g => g with { Head = In(g.Head), Children = [.. g.Children.Select(In)] })] };

    private WorkItemList In(WorkItemList list) => list with { Items = In(list.Items), Parents = In(list.Parents) };

    private IReadOnlyList<WorkItemSnapshot> In(IReadOnlyList<WorkItemSnapshot> items) => [.. items.Select(In)];
}
