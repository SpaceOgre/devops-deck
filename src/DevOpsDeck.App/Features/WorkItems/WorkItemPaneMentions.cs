using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the texts of a work item's pane can mention: reads what nothing else holds, and shows what is known.</summary>
internal sealed class WorkItemPaneMentions(WorkItemDetailViewModel pane, IWorkItemDetailHost lists, ActionPipeline actions, WorkItemMentions mentions)
{
    // Once the texts and the discussion are in: the work items they mention that nothing holds (one batch) and the
    // people nothing names (one identities read). Each at most once per row and revision.
    internal void Start(WorkItemRowViewModel row, WorkItemPaneData data)
    {
        Show(row);
        if (pane.Services is not { } services || data.Details is not { } details || data.Discussion is not { } discussion || !ReferenceEquals(row, pane.Selected))
        {
            return;
        }

        var connection = lists.Connection;
        var texts = TextsOf(details, discussion);
        if (data.MentionedWorkItems is null && !pane.MentionedWorkItems.IsLoading)
        {
            var known = mentions.KnownWorkItems.ToHashSet();
            var reader = new LinkedWorkItems(connection, services.Store, services.Time);
            pane.MentionedWorkItems.Start(async ct =>
            {
                var ids = (await Task.Run(() => WorkItemMentions.Ids(texts), ct)).WorkItems.Where(id => !known.Contains(id)).ToList();
                return ids.Count == 0 ? [] : await reader.LoadAsync(ids, ct);
            }, items =>
            {
                data.MentionedWorkItems = items;
                Show(row);
            }, "Could not load the mentioned work items");
        }

        if (!data.PeopleRead && !pane.MentionedPeople.IsLoading)
        {
            var known = PeopleOf(row).Ids.ToList();
            pane.MentionedPeople.Start(async ct =>
            {
                var mentioned = (await Task.Run(() => WorkItemMentions.Ids(texts), ct)).People;
                return await Shared.People.MentionedPeople.ReadAsync(connection, mentioned, known, actions.Log, ct);
            }, _ =>
            {
                data.PeopleRead = true;
                Show(row);
            }, "Could not load the names of the mentioned people");
        }
    }

    private static List<string> TextsOf(WorkItemDetails details, WorkItemDiscussion discussion) =>
        [details.Description.Markdown, .. details.Sections.Select(s => s.Text.Markdown), .. discussion.Comments.Select(c => c.Text.Markdown)];

    // The people the selected item carries, at no cost: its assignee and the comments' authors.
    private static Shared.People.MentionedPeople PeopleOf(WorkItemRowViewModel? row)
    {
        var people = new Shared.People.MentionedPeople();
        if (row?.Snapshot is { } item)
        {
            people.Add(WorkItemChild.PersonOf(item));
        }

        foreach (var comment in row?.PaneData?.Discussion?.Comments ?? [])
        {
            people.Add(comment.Author);
        }

        return people;
    }

    // What the texts can mention now: the parent, the children, what the running lists hold, the work items read by id;
    // and the people the item carries, the signed-in user and the people read by id.
    internal void Show(WorkItemRowViewModel? row)
    {
        if (!ReferenceEquals(row, pane.Selected))
        {
            return;
        }

        var connection = lists.Connection;
        var items = new List<LinkedWorkItem>();
        foreach (var list in RunningWorkItems.Of(connection).Select(r => r.List))
        {
            items.AddRange(list.Items.Concat(list.Parents).Select(i => LinkedWorkItem.Create(
                i,
                WorkItemRules.TypeOfOwn(list, i, connection.Project))));
        }

        items.AddRange(row?.PaneData?.Children?.Select(c => c.Item) ?? []);
        items.AddRange(row?.PaneData?.MentionedWorkItems ?? []);
        if (row is not null)
        {
            SuggestedItems.Shown(connection, row);
        }

        mentions.Show(items, PeopleOf(row).ToList(connection));
    }
}
