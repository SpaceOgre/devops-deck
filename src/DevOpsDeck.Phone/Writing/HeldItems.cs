using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Search;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The work items and pull requests that a comment suggests: those the app holds, the ones around the item first, then the
/// lists, then what is open. Only <see cref="SearchAsync"/> asks Azure DevOps, with the request of the search. The item itself
/// is left out, and so is another project's.
/// </summary>
/// <param name="workItem">The work item the comment is on, or null.</param>
/// <param name="pullRequest">The pull request it is on, or null.</param>
/// <param name="lists">The lists of My work.</param>
/// <param name="sprints">The sprints that were read.</param>
/// <param name="opened">The pages that are open.</param>
/// <param name="searches">Makes the search of this comment, the first time one is wanted.</param>
/// <param name="me">The signed-in user, who may be known only after the first list.</param>
internal sealed class HeldItems(
    WorkItemPage? workItem, PullRequestPage? pullRequest, PhoneLists lists, SprintsPage sprints,
    Func<(IEnumerable<WorkItemPage> WorkItems, IEnumerable<PullRequestPage> PullRequests)> opened, Func<SearchPage> searches, Func<Guid?> me) : IMentionItems
{
    private SearchPage? _search;

    public IReadOnlyList<MentionItem> Held(MentionKind kind) =>
        [.. (kind == MentionKind.WorkItem ? WorkItems() : PullRequests()).DistinctBy(i => i.Shown.Id)];

    public async Task<MentionSearch> SearchAsync(string words)
    {
        var search = _search ??= searches();
        search.Type(words);
        await search.AskAsync();
        return search.Found is { Trouble: null, Value: { } found }
            ? new MentionItemsFound([.. found.Rows.Where(r => r.Id != workItem?.Id).Select(Of)], found.HasMore ? "Azure DevOps found more. Type more of it to see others." : found.Words)
            : new MentionSearchFailed(search.Found.Trouble?.Text ?? "The search was stopped before it had an answer. Try again.");
    }

    /// <summary>The comment is on no screen any more.</summary>
    internal void Close() => _search?.Close();

    private IEnumerable<MentionItem> WorkItems() =>
        (workItem?.Near ?? pullRequest?.Near.Items ?? []).Select(WorkItemRow.Of)
            .Concat(lists.WorkItems.Value ?? [])
            .Concat(sprints.All())
            .Concat(opened().WorkItems.Where(p => p is { Read.Value: not null, OtherProject: null }).Select(p => p.Shown).OfType<WorkItemRow>())
            .Where(r => r.Id != workItem?.Id)
            .Select(Of);

    private IEnumerable<MentionItem> PullRequests()
    {
        var linked = (workItem?.PullRequests.Value ?? [])
            .Where(p => p is { Browser: null, State: "Active" or "Draft" })
            .Select(p => lists.Row(p.Id) is { } row ? Of(row) : Of(p.Id, p.Title, null, null));
        return linked
            .Concat((pullRequest?.Near.PullRequests ?? []).Select(Of))
            .Concat((lists.ToReview.Value ?? []).Concat(lists.Created.Value ?? []).Select(Of))
            .Concat(opened().PullRequests.Select(p => p.Details.Value?.Snapshot).OfType<PullRequestSnapshot>().Where(p => p.State == PullRequestState.Active).Select(Of))
            .Where(i => i.Shown.Id != pullRequest?.Id);
    }

    private static MentionItem Of(WorkItemRow row) => new(new MarkdownMention(
        MentionKind.WorkItem, row.Id, row.Title, row.Icon, HexColour.Parse(row.TypeColour), row.State, HexColour.Parse(row.StateColour), row.Status));

    private MentionItem Of(PullRequestRow row) => Of(row.Id, row.Title, row.Author, row.AuthorId);

    private MentionItem Of(PullRequestSnapshot pr) => Of(pr.Id, pr.Title, pr.Author, pr.AuthorId);

    private MentionItem Of(int id, string title, string? author, string? authorId) => new(
        new MarkdownMention(MentionKind.PullRequest, id, title, "Icon.PullRequest", null, null, null, StatusKind.Neutral),
        author, me() is { } user && App.Shared.People.PersonKey.IsSame(authorId, user));
}
