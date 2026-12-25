using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A text kept on this computer that the tree has no row for: its page's level is closed, or the page, its branch or its wiki is gone.</summary>
/// <param name="Place">Its wiki, as far as it is known.</param>
/// <param name="Page">Its page.</param>
/// <param name="Where">What the list says of its place.</param>
internal sealed record WikiKeptText(WikiPlace Place, WikiPageRef Page, string Where)
{
    /// <summary>The texts without a row, by path. One of another wiki or branch that can be chosen has its row there.</summary>
    /// <param name="shown">The paths of the tree's rows.</param>
    /// <param name="place">The wiki shown; null: none.</param>
    /// <param name="places">Every wiki that can be chosen.</param>
    /// <param name="drafts">The project's texts.</param>
    public static IReadOnlyList<WikiKeptText> Without(IReadOnlySet<string> shown, WikiPlace? place, IReadOnlyCollection<WikiPlace> places, IEnumerable<WikiDraft> drafts)
    {
        List<WikiKeptText> texts = [];
        foreach (var page in drafts.Select(d => d.Page).OrderBy(p => p.Path, StringComparer.CurrentCultureIgnoreCase))
        {
            var wiki = places.FirstOrDefault(p => p.Wiki.Id == page.WikiId)?.Wiki;
            var its = new WikiPlace(wiki ?? new WikiSource(page.WikiId, "A wiki that is not shown", false, Guid.Empty, "/", []), page.Branch);
            var isListed = places.Contains(its);
            if (isListed && (its != place || shown.Contains(page.Path)))
            {
                continue;
            }

            var itself = new WikiPageRef(page.Path, null, false);
            string[] from = isListed ? [] : [wiki is null ? its.Wiki.Name : $"branch {page.Branch}"];
            texts.Add(new(its, itself, string.Join(" / ", [.. from, .. itself.Above])));
        }

        return texts;
    }
}
