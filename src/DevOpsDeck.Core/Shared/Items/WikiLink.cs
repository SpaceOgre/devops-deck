using System.Globalization;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>A wiki page as its web address names it (<see cref="ItemAddress.Wiki"/>), and as an item's id does.</summary>
/// <param name="Wiki">The wiki's name or id.</param>
/// <param name="Path">The page's path, or null when the address has only its number, or names the wiki alone.</param>
/// <param name="PageId">The page's number, or null.</param>
/// <param name="Branch">The branch, or null when the address names none.</param>
/// <param name="Anchor">The heading it leads to, or null.</param>
public sealed record WikiLink(string Wiki, string? Path, int? PageId, string? Branch, string? Anchor)
{
    /// <summary>The item kind a wiki page is (<see cref="ItemRef.Kind"/>).</summary>
    public const string ItemKind = "wikipage";

    /// <summary>The page's action that scrolls to a heading, once it is read: <c>go-to:first-five-minutes</c>.</summary>
    public const string GoToAction = "go-to:";

    /// <summary>Whether it names a page, not a wiki alone.</summary>
    public bool NamesPage => Path is not null || PageId is not null;

    /// <summary>
    /// The page as an item's id: the wiki, the branch (empty without one) and the page's path or number, each escaped, so
    /// nothing in a name can be read as a part of an item's own writing. The heading is not part of it.
    /// </summary>
    public string ItemId =>
        $"{Uri.EscapeDataString(Wiki)}/{Uri.EscapeDataString(Branch ?? string.Empty)}/{Uri.EscapeDataString(Path ?? PageId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)}";

    /// <summary>The page's title when the path says it, else its number: <c>page 41</c>.</summary>
    public string Title => Path is { } path && path.TrimEnd('/') is { Length: > 0 } trimmed
        ? trimmed[(trimmed.LastIndexOf('/') + 1)..]
        : string.Create(CultureInfo.InvariantCulture, $"page {PageId}");

    /// <summary>Reads <see cref="ItemId"/>; null for any other text.</summary>
    public static WikiLink? OfItemId(string? id)
    {
        if (id?.Split('/') is not [{ Length: > 0 } wiki, var branch, { Length: > 0 } page])
        {
            return null;
        }

        var named = Uri.UnescapeDataString(page);
        var link = new WikiLink(Uri.UnescapeDataString(wiki), null, null, branch.Length == 0 ? null : Uri.UnescapeDataString(branch), null);
        return named.StartsWith('/') ? link with { Path = named }
            : ItemAddresses.IdOf(named) is { } number ? link with { PageId = number }
            : null;
    }
}
