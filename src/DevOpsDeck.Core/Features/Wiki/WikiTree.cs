using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A row of the tree of pages.</summary>
/// <param name="Page">The page.</param>
/// <param name="Depth">How far in it stands: 0 for the first level.</param>
/// <param name="IsOpen">Whether the pages below it are shown.</param>
public sealed record WikiTreeRow(WikiPageRef Page, int Depth, bool IsOpen);

/// <summary>The rules of the tree of pages.</summary>
public static class WikiTree
{
    /// <summary>The most pages a search by title shows.</summary>
    public const int MaxFound = 50;

    /// <summary>The rows shown: each level in the wiki's order, and below an open page those of its level that were read.</summary>
    /// <param name="level">The pages directly below a path as read, or null.</param>
    /// <param name="open">The paths of the open pages.</param>
    public static IReadOnlyList<WikiTreeRow> Rows(Func<string, IReadOnlyList<WikiPageRef>?> level, IReadOnlySet<string> open)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(open);
        var rows = new List<WikiTreeRow>();
        Add(WikiClient.Root, 0);
        return rows;

        void Add(string path, int depth)
        {
            foreach (var page in level(path) ?? [])
            {
                var isOpen = page.HasSubPages && open.Contains(page.Path);
                rows.Add(new WikiTreeRow(page, depth, isOpen));
                if (isOpen)
                {
                    Add(page.Path, depth + 1);
                }
            }
        }
    }

    /// <summary>
    /// A level with the pages that were written and never saved: last on their own level, and the page above one can be opened,
    /// also when it was never saved itself.
    /// </summary>
    /// <param name="path">The path the level is below.</param>
    /// <param name="level">The level as read, or null.</param>
    /// <param name="unsaved">The paths of the new pages.</param>
    public static IReadOnlyList<WikiPageRef>? WithUnsaved(string path, IReadOnlyList<WikiPageRef>? level, IReadOnlyCollection<string> unsaved)
    {
        ArgumentNullException.ThrowIfNull(unsaved);

        // Below a page that is only here nothing was read, and nothing but such pages can be.
        level ??= unsaved.Contains(path) ? [] : null;
        if (level is null || unsaved.Count == 0)
        {
            return level;
        }

        bool HasBelow(string above) => unsaved.Any(u => WikiPageRef.ParentOf(u) == above);
        return
        [
            .. level.Select(p => p.HasSubPages || !HasBelow(p.Path) ? p : p with { HasSubPages = true }),
            .. unsaved.Where(u => WikiPageRef.ParentOf(u) == path && level.All(p => p.Path != u)).Order(StringComparer.CurrentCultureIgnoreCase).Select(u => new WikiPageRef(u, null, HasBelow(u))),
        ];
    }

    /// <summary>The paths above <paramref name="path"/>, the first level first: what must be open for its row to show.</summary>
    public static IReadOnlyList<string> Above(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var above = new List<string>();
        for (var parent = WikiPageRef.ParentOf(path); parent != WikiClient.Root; parent = WikiPageRef.ParentOf(parent))
        {
            above.Insert(0, parent);
        }

        return above;
    }

    /// <summary>
    /// The pages whose title or place holds every word of <paramref name="text"/>: those whose title starts with it, then
    /// those whose title has every word, then those found by the pages above them; else in the wiki's order.
    /// </summary>
    public static IReadOnlyList<WikiPageRef> Find(IReadOnlyList<WikiPageRef> pages, string text)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(text);
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var whole = string.Join(' ', words);
        return
        [
            .. pages
                .Where(p => words.All(w => p.Path.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .OrderBy(p => p.Title.StartsWith(whole, StringComparison.CurrentCultureIgnoreCase) ? 0
                    : words.All(w => p.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)) ? 1 : 2)
                .Take(MaxFound),
        ];
    }
}
