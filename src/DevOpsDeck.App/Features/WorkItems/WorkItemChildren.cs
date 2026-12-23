using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// A child of the selected work item as the pane lists it, a link on the pane's link cursor: its type's icon in the
/// type's colour, title, id, state and assignee's avatar. A click or Enter opens it beside, Ctrl+click or Shift+Enter in
/// the browser.
/// </summary>
/// <param name="Item">The child, with its icon and colours.</param>
/// <param name="Assignee">Who it is assigned to, or null.</param>
public sealed record WorkItemChild(LinkedWorkItem Item, PersonKey? Assignee)
{
    public ItemRef Ref => Item.Ref;

    /// <summary>The assignee's name, or <c>Unassigned</c>.</summary>
    public string AssigneeText => Assignee?.Name ?? "Unassigned";

    /// <summary>The row's tooltip and accessible name.</summary>
    public string ToolTip => $"{Item.Snapshot.Name}: {Item.Title} ({Item.State}, {AssigneeText}). Opens beside; Ctrl+click opens it in the browser.";

    public static WorkItemChild Of(WorkItemSnapshot item, WorkItemTypeStates? type) =>
        new(LinkedWorkItem.Create(item, type), PersonOf(item));

    /// <summary>The assignee of <paramref name="item"/> as an avatar shows them, or null when unassigned.</summary>
    public static PersonKey? PersonOf(WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.AssignedTo is { Length: > 0 } name
            ? new PersonKey(item.AssignedToId?.ToString("D"), name, false, item.AssignedToDescriptor)
            : null;
    }
}

/// <summary>
/// The children of the selected work item, by the ids its links list: each one a running list holds (my work items,
/// then the team's: no request) from there, the rest read in one <c>workitemsbatch</c> through
/// <see cref="LinkedWorkItems"/> (plus a states and a type call per type not read in the last day). In the order the
/// links list them; a child Azure DevOps does not return (deleted, not readable) is left out.
/// </summary>
public static class LoadWorkItemChildren
{
    public static async Task<IReadOnlyList<WorkItemChild>> RunAsync(
        ActiveConnection connection,
        IReadOnlyList<int> ids,
        LinkedWorkItems reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(reader);
        if (ids.Count == 0)
        {
            return [];
        }

        var found = new Dictionary<int, WorkItemChild>();
        foreach (var list in RunningWorkItems.Of(connection).Select(r => r.List))
        {
            foreach (var item in list.Items.Concat(list.Parents).Where(i => ids.Contains(i.Id) && !found.ContainsKey(i.Id)))
            {
                found[item.Id] = WorkItemChild.Of(item, WorkItemRules.TypeOfOwn(list, item, connection.Project));
            }
        }

        var missing = ids.Where(id => !found.ContainsKey(id)).Distinct().ToList();
        if (missing.Count > 0)
        {
            foreach (var (item, type) in await reader.LoadWithStatesAsync(missing, cancellationToken))
            {
                found[item.Id] = WorkItemChild.Of(item, type);
            }
        }

        return [.. ids.Distinct().Where(found.ContainsKey).Select(id => found[id])];
    }
}
