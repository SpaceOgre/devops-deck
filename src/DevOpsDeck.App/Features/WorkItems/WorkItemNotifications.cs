using System.Globalization;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The slice's kind of notification, part of its public contract: a pure rule over a fresh list of my work items (no
/// request of its own), and the feed the shell's notification service subscribes to while it is on.
/// </summary>
/// <remarks>
/// <b>Assigned to me</b>: an item of my list (assigned to me, in the releasing, test or development sprint) whose key
/// <c>workitem:{id}</c> was not seen, last changed by someone else (<c>System.ChangedBy</c>: assigning it to myself, or
/// changing it last, never notifies me) and not more than <see cref="NotificationContext.MaxAge"/> ago. An item assigned
/// to me outside those sprints is not in the list, so it is never seen; one that enters them when a new sprint starts
/// counts only if it changed in the last day, and many at once become one summary. Assigned away and back within the
/// memory's 14 days does not notify again.
/// </remarks>
public static class WorkItemNotifications
{
    /// <summary>Work items newly assigned to me.</summary>
    public static NotificationResult Assigned(WorkItemList list, NotificationContext context)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(context);
        var present = new List<string>();
        var events = new List<NotificationEvent>();
        foreach (var item in list.Items.Where(i => i.IsMine))
        {
            var key = string.Create(CultureInfo.InvariantCulture, $"workitem:{item.Id}");
            present.Add(key);
            if (context.IsSeen(key) || !context.IsRecent(item.ChangedAt) || (context.Me is { } me && item.ChangedById == me))
            {
                continue;
            }

            events.Add(new NotificationEvent(
                NotificationKind.WorkItemAssigned,
                key,
                new ItemRef(WorkItemsFeature.ItemKind, item.Id.ToString(CultureInfo.InvariantCulture)),
                new NotificationText("Assigned to you", $"{item.Name} {item.Title}"),
                new NotificationText("Assigned to you", item.Name),
                item.ChangedAt ?? context.Now));
        }

        return new NotificationResult(present, events);
    }

    /// <summary>The feed, registered by <see cref="WorkItemsFeature"/>; a summary opens home.</summary>
    public static NotificationFeed Feed() => new(
        NotificationKind.WorkItemAssigned,
        MainWindowViewModel.HomePage,
        (connection, sync, _) =>
        {
            var lease = WorkItemLists.Acquire(connection, sync);
            return NotificationFeed.FromSource(lease, lease.Value.Source, Assigned);
        })
    {
        OtherPages = [SprintsFeature.PageKey],
        HomeBlock = HomeBlocks.WorkItems,
        Area = AccessArea.WorkItems,
    };
}
