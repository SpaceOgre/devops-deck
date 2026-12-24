using DevOpsDeck.App.Shared.Actions;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Which state a work item can move to, and which moves ask first: the same in the desktop app and on the phone.</summary>
public static class WorkItemStateRules
{
    /// <summary>Whether <paramref name="item"/> can move to <paramref name="target"/>.</summary>
    public static ActionAvailability Check(WorkItemSnapshot item, IReadOnlyList<WorkItemState> states, string? target)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(states);
        if (states.Count == 0)
        {
            return ActionAvailability.Unavailable($"The states of {item.Type} are not loaded yet.");
        }

        if (target is null)
        {
            return ActionAvailability.Unavailable($"{item.State} is the last state of {item.Type}.");
        }

        if (string.Equals(target, item.State, StringComparison.OrdinalIgnoreCase))
        {
            return ActionAvailability.Unavailable($"It is already {item.State}.");
        }

        return Named(states, target) is not null
            ? ActionAvailability.Available
            : ActionAvailability.Unavailable($"{item.Type} has no state {target}.");
    }

    /// <summary>
    /// Whether a move to <paramref name="target"/> asks first: a completed state (Closed, Done) or a removed one, and a
    /// state whose category the app does not know (it could be either). Only a move to a
    /// proposed, in-progress or resolved state is direct.
    /// </summary>
    public static bool AsksFirst(WorkItemState target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Category is not (WorkItemStateCategory.Proposed or WorkItemStateCategory.InProgress or WorkItemStateCategory.Resolved);
    }

    /// <summary>The state called <paramref name="name"/> (ignoring case), or null when the type does not list it: then no way back to it is known.</summary>
    public static WorkItemState? Named(IReadOnlyList<WorkItemState> states, string name) =>
        states.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
}
