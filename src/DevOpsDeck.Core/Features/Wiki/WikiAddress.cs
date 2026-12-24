using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Which wiki of a project a link names.</summary>
public static class WikiLinkPlaces
{
    /// <summary>Whether <paramref name="wiki"/> is the one it names.</summary>
    public static bool Names(this WikiLink link, WikiSource wiki)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(wiki);
        return string.Equals(link.Wiki, wiki.Name, StringComparison.OrdinalIgnoreCase) || (Guid.TryParse(link.Wiki, out var id) && id == wiki.Id);
    }

    /// <summary>The place it leads to among <paramref name="wikis"/>, or null: a wiki or branch the project does not show.</summary>
    public static WikiPlace? PlaceIn(this WikiLink link, WikiList wikis)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(wikis);
        return WikiPlace.All(wikis).FirstOrDefault(p => link.Names(p.Wiki) && (link.Branch is null || string.Equals(link.Branch, p.Branch, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The same for a link followed from <paramref name="here"/>: one that names no branch stays on the branch being read when it
    /// is in the same wiki.
    /// </summary>
    public static WikiPlace? PlaceIn(this WikiLink link, WikiList wikis, WikiPlace? here)
    {
        ArgumentNullException.ThrowIfNull(link);
        return here is not null && link.Branch is null && link.Names(here.Wiki) ? here : link.PlaceIn(wikis);
    }

    /// <summary>Whether it leads to the page at <paramref name="path"/> of <paramref name="here"/>, on that branch.</summary>
    public static bool IsPage(this WikiLink link, WikiPlace here, string path)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(here);
        return link.Path == path && link.Names(here.Wiki) && (link.Branch is null || link.Branch == here.Branch);
    }
}

/// <summary>
/// The web addresses of wiki pages: built from the connection and names (each escaped as one segment or value), and read
/// back. The forms are in docs/agents/wiki.md.
/// </summary>
public static class WikiAddress
{
    /// <summary>A page: <c>{organisation}/{project}/_wiki/wikis/{wiki}?pagePath=…&amp;wikiVersion=GB{branch}#{heading}</c>.</summary>
    public static Uri? Page(ActiveConnection connection, string wiki, string pagePath, string? branch, string? anchor = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(wiki);
        ArgumentNullException.ThrowIfNull(pagePath);
        if (wiki.Trim().Trim('.').Length == 0)
        {
            return null;
        }

        var version = branch is { Length: > 0 } ? "&wikiVersion=GB" + Uri.EscapeDataString(branch) : string.Empty;
        var heading = anchor is { Length: > 0 } ? "#" + Uri.EscapeDataString(anchor) : string.Empty;
        return new Uri($"{connection.ProjectUrl}_wiki/wikis/{AdoPath.Segment(wiki)}?pagePath={Uri.EscapeDataString(pagePath)}{version}{heading}");
    }

    /// <summary>The page at <paramref name="path"/> of <paramref name="place"/>: by the wiki's name, or its id when the name cannot stand in an address.</summary>
    public static Uri Of(ActiveConnection connection, WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        var branch = place.Wiki.IsCode ? place.Branch : null;
        return Page(connection, place.Wiki.Name, path, branch) ?? Page(connection, place.Wiki.Id.ToString("D"), path, branch)!;
    }

    /// <summary>
    /// The path of a page (<c>/Guides/Set up</c>) from its file in the wiki's repository, or from a link that names it as
    /// one: the wiki's mapped folder and <c>.md</c> are taken off, a hyphen is a space and an escape (<c>%2D</c>) is its
    /// character, as Azure DevOps names wiki files.
    /// </summary>
    public static string PagePath(string file, string? mappedPath)
    {
        ArgumentNullException.ThrowIfNull(file);
        var path = "/" + file.TrimStart('/');
        var root = "/" + (mappedPath ?? string.Empty).Trim('/');
        if (root.Length > 1 && path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
        {
            path = path[root.Length..];
        }

        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^3];
        }

        return string.Join('/', path.Split('/').Select(s => Uri.UnescapeDataString(s.Replace('-', ' '))));
    }

    /// <summary>
    /// What <paramref name="uri"/> names of a wiki of <paramref name="connection"/>'s project, or null: another page, project
    /// or organisation, or a form that is not known (<see cref="ItemAddresses"/>).
    /// </summary>
    public static WikiLink? Read(ActiveConnection connection, Uri? uri)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ItemAddresses.Parse(connection.Organization, connection.Project, connection.ProjectId, uri) is { Scope: ItemAddressScope.ThisProject, Wiki: { } wiki } ? wiki : null;
    }

    /// <summary>
    /// The page at <paramref name="path"/> of <paramref name="place"/> as an item of <paramref name="connection"/>'s project: the
    /// one form of a page's reference, by the wiki's id, the branch and the path.
    /// </summary>
    public static ItemRef RefOf(ActiveConnection connection, WikiPlace place, string path)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(place);
        return connection.Item(WikiLink.ItemKind, new WikiLink(place.Wiki.Id.ToString("D"), path, null, place.Branch, null).ItemId);
    }

    /// <summary>
    /// The page <paramref name="link"/> names in that form as far as <paramref name="pages"/> knows its wiki and its path, without a
    /// request; else as the link writes it.
    /// </summary>
    public static ItemRef RefOf(ActiveConnection connection, WikiPages pages, WikiLink link)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(link);
        return pages.Wikis is { } wikis && link.PlaceIn(wikis) is { } place && (link.Path ?? (link.PageId is { } number ? pages.PathOf(place, number) : null)) is { } path
            ? RefOf(connection, place, pages.Written(place, path))
            : connection.Item(WikiLink.ItemKind, link.ItemId);
    }
}
