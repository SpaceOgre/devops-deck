using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the pane's comment suggests while <c>@</c>, <c>#</c> and <c>!</c> are typed.</summary>
public sealed partial class WorkItemDetailViewModel
{
    // Who it is assigned to and who commented, then the team; and the work items and pull requests that are held. Read from
    // the item as it is when a mark is typed.
    private MentionLookup MentionLookup()
    {
        var row = Selected;
        var connection = _lists.Connection;
        return MentionSources.For(connection, () =>
        {
            var discussion = row?.PaneData?.Discussion;
            var people = WorkItemMentionSources.People(row?.Snapshot, discussion?.Comments, connection.Descriptors);

            // Until the discussion is read, those who commented are missing: asked again at the next @.
            return Task.FromResult<MentionSourceResult>(discussion is null ? new MentionPeopleMissing(people, null) : new MentionPeopleRead(people));
        }, _actions.Log) with
        {
            Items = new SuggestedItems(
                connection,
                (MentionKind.WorkItem, row?.Id ?? 0),
                Services is { } services ? new LinkedWorkItems(connection, services.Store, services.Time) : null,
                () => [.. ParentOf(row), .. row?.PaneData?.Children?.Select(c => c.Item) ?? [], .. row?.PaneData?.MentionedWorkItems ?? []],
                () => (row?.PaneData?.PullRequests ?? [])
                    .Where(p => p.State is LinkedPullRequestState.Active or LinkedPullRequestState.Draft)
                    .Select(p => SuggestedPullRequests.Of(
                        p.Id, p.PullRequest?.Title ?? string.Empty, p.PullRequest?.CreatedBy?.DisplayName, p.PullRequest?.CreatedBy?.Id, connection.UserId))),
        };
    }

    // From the list that holds it, which knows its state's colour, else as the row has it.
    private IEnumerable<LinkedWorkItem> ParentOf(WorkItemRowViewModel? row)
    {
        if (row?.ParentSnapshot is { } parent)
        {
            var (held, type) = WorkItemItemTab.Find(RunningWorkItems.Of(_lists.Connection), parent.Id, _lists.Connection.Project);
            yield return held is null ? LinkedWorkItem.Create(parent, null) with { TypeColour = row.ParentTypeColour } : LinkedWorkItem.Create(held, type);
        }
    }
}
