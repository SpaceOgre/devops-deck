using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The work items and pull requests a comment suggests while <c>#</c> and <c>!</c> are typed: those the app holds, the ones
/// around the item first, then the running lists, then what a pane showed lately. Only <see cref="SearchAsync"/> asks Azure
/// DevOps, with the palette's own search. The item itself is left out, and so is another project's.
/// </summary>
/// <param name="connection">The project the comment is written in.</param>
/// <param name="own">The item the comment is on.</param>
/// <param name="links">Knows the types' colours; null: what is found has none.</param>
/// <param name="nearWorkItems">The work items around it.</param>
/// <param name="nearPullRequests">The open pull requests around it.</param>
public sealed class SuggestedItems(
    ActiveConnection connection,
    (MentionKind Kind, int Id) own,
    LinkedWorkItems? links,
    Func<IEnumerable<LinkedWorkItem>> nearWorkItems,
    Func<IEnumerable<MentionItem>> nearPullRequests) : IMentionItems
{
    /// <summary>The most work items a search gives.</summary>
    public const int MaxFound = PaletteSearch.MaxHits;

#pragma warning disable CS8524 // A new kind must say where it comes from.
    public IReadOnlyList<MentionItem> Held(MentionKind kind) =>
    [
        .. (kind switch
            {
                MentionKind.WorkItem => WorkItems(),
                MentionKind.PullRequest => nearPullRequests().Concat(SuggestedPullRequests.Held(connection)),
            })
            .Concat(ShownItems.For(connection).Of(kind))
            .Where(i => !IsOwn(kind, i.Shown.Id))
            .DistinctBy(i => i.Shown.Id),
    ];
#pragma warning restore CS8524

    public async Task<MentionSearch> SearchAsync(string words)
    {
        try
        {
            var found = await SearchWorkItems.RunAsync(connection, words, MaxFound, CancellationToken.None);
            var items = new List<MentionItem>();
            foreach (var (id, type, title, state) in found.Items)
            {
                if (!IsOwn(MentionKind.WorkItem, id))
                {
                    var known = links is null ? null : await links.KnownTypeAsync(type, CancellationToken.None);
                    var states = known?.States ?? [];
                    items.Add(new MentionItem(new MarkdownMention(
                        MentionKind.WorkItem, id, title, WorkItemRules.IconKey(type), HexColour.Parse(known?.Color),
                        state, WorkItemRules.ColourOf(states, state), WorkItemRules.Status(WorkItemRules.CategoryOf(states, state)))));
                }
            }

            return new MentionItemsFound(items, found.Total > found.Received ? "Azure DevOps found more. Type more of it to see others."
                : items.Count == 0 ? found.Note ?? "No work items found."
                : null);
        }
#pragma warning disable CA1031 // Any failure is said in the list: what is typed goes on.
        catch (Exception ex) when (ex is not OutOfMemoryException)
#pragma warning restore CA1031
        {
            return new MentionSearchFailed(PaletteSearch.Failure(WorkItemSearch.Source, ex));
        }
    }

    /// <summary>A pane shows <paramref name="row"/>: it is suggested from now on.</summary>
    internal static void Shown(ActiveConnection connection, WorkItemRowViewModel row)
    {
        if (row.Snapshot is { } item && IsOf(connection, item))
        {
            ShownItems.For(connection).Show(new MentionItem(new MarkdownMention(
                MentionKind.WorkItem, row.Id, row.Title, row.IconKey, row.TypeColour, row.State, row.StateColour, row.StateStatus)));
        }
    }

    // Mine, the team's sprint, then the backlog: each with the parents it shows.
    private IEnumerable<MentionItem> WorkItems()
    {
        IEnumerable<WorkItemList> lists = RunningWorkItems.Of(connection).Select(r => r.List);
        if (BacklogLists.Peek(connection)?.Value is { } backlog)
        {
            lists = lists.Append(backlog.AsWorkItems);
        }

        return nearWorkItems()
            .Concat(lists.SelectMany(l => l.Items.Concat(l.Parents).Select(i => LinkedWorkItem.Create(i, WorkItemRules.TypeOfOwn(l, i, connection.Project)))))
            .Where(i => IsOf(connection, i.Snapshot))
            .Select(i => new MentionItem(WorkItemMentions.ToMention(i)));
    }

    private bool IsOwn(MentionKind kind, int id) => (kind, id) == own;

    private static bool IsOf(ActiveConnection connection, WorkItemSnapshot item) => WorkItemRules.OtherProjectOf(item, connection.Project) is null;
}
