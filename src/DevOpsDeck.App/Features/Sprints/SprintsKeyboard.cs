using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The Sprints page's keys for the router (<see cref="PaneKeys"/>): one kind of row, the work item, so its keys
/// (<see cref="WorkItemKeyboard"/>: T next state, M assign to me, O open) act on the selection in either pane.
/// </summary>
public static class SprintsKeyboard
{
    /// <summary>The page's keys now: the selected work item and its kind.</summary>
    public static PaneKeyMap MapFor(SprintsViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        // The Plan view has no list beside a detail pane: only the side pane's keys are the router's.
        if (page.IsPlanView)
        {
            return new PaneKeyMap(null, null, []) { NoList = true };
        }

        var subject = page.SubjectName;
        return new PaneKeyMap(subject, subject is null ? null : WorkItemKeyboard.Kind, [WorkItemKeyboard.Kind]);
    }
}
