using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What a comment on a work item and its long texts suggest while <c>@</c>, <c>#</c> and <c>!</c> are typed.</summary>
public static class WorkItemSuggestions
{
    /// <summary>What the long texts of a work item that does not exist yet suggest: the team, and the work items and pull requests that are held.</summary>
    public static MentionLookup OfNewItem(ActiveConnection connection, ISnapshotStore store, TimeProvider time, IAppLog log) =>
        MentionSources.For(connection, () => Task.FromResult<MentionSourceResult>(new MentionPeopleRead([])), log) with
        {
            Items = new SuggestedItems(connection, (MentionKind.WorkItem, 0), new LinkedWorkItems(connection, store, time), () => [], () => []),
        };

    /// <summary>
    /// Who it is assigned to and who commented, then the team; and the work items and pull requests that are held. Read from
    /// <paramref name="row"/> as it is when a mark is typed.
    /// </summary>
    internal static MentionLookup For(WorkItemRowViewModel? row, ActiveConnection connection, WorkItemPaneServices? services, IAppLog log) =>
        MentionSources.For(connection, () => Task.FromResult(People(row, connection)), log) with
        {
            Items = new SuggestedItems(
                connection,
                (MentionKind.WorkItem, row?.Id ?? 0),
                services is null ? null : new LinkedWorkItems(connection, services.Store, services.Time),
                () => [.. ParentOf(row, connection), .. row?.PaneData?.Children?.Select(c => c.Item) ?? [], .. row?.PaneData?.MentionedWorkItems ?? []],
                () => (row?.PaneData?.PullRequests ?? [])
                    .Where(p => p.State is LinkedPullRequestState.Active or LinkedPullRequestState.Draft)
                    .Select(p => SuggestedPullRequests.Of(
                        p.Id, p.PullRequest?.Title ?? string.Empty, p.PullRequest?.CreatedBy?.DisplayName, p.PullRequest?.CreatedBy?.Id, connection.UserId))),
        };

    // Until the discussion is read, those who commented are missing: asked again at the next @.
    private static MentionSourceResult People(WorkItemRowViewModel? row, ActiveConnection connection)
    {
        var discussion = row?.PaneData?.Discussion;
        var people = WorkItemMentionSources.People(row?.Snapshot, discussion?.Comments, connection.Descriptors);
        return discussion is null ? new MentionPeopleMissing(people, null) : new MentionPeopleRead(people);
    }

    // From the list that holds it, which knows its state's colour, else as the row has it.
    private static IEnumerable<LinkedWorkItem> ParentOf(WorkItemRowViewModel? row, ActiveConnection connection)
    {
        if (row?.ParentSnapshot is { } parent)
        {
            var (held, type) = WorkItemItemTab.Find(RunningWorkItems.Of(connection), parent.Id, connection.Project);
            yield return held is null ? LinkedWorkItem.Create(parent, null) with { TypeColour = row.ParentTypeColour } : LinkedWorkItem.Create(held, type);
        }
    }
}
