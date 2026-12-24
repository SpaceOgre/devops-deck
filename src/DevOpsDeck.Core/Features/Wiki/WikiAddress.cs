using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A wiki page as its web address names it.</summary>
/// <param name="Wiki">The wiki's name or id.</param>
/// <param name="Path">The page's path, or null when the address has only its number, or names the wiki alone.</param>
/// <param name="PageId">The page's number, or null.</param>
/// <param name="Branch">The branch, or null when the address names none.</param>
/// <param name="Anchor">The heading it leads to, or null.</param>
public sealed record WikiLink(string Wiki, string? Path, int? PageId, string? Branch, string? Anchor)
{
    /// <summary>Whether <paramref name="wiki"/> is the one it names.</summary>
    public bool Names(WikiSource wiki)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        return string.Equals(Wiki, wiki.Name, StringComparison.OrdinalIgnoreCase) || (Guid.TryParse(Wiki, out var id) && id == wiki.Id);
    }

    /// <summary>The place it leads to among <paramref name="wikis"/>, or null: a wiki or branch the project does not show.</summary>
    public WikiPlace? PlaceIn(WikiList wikis)
    {
        ArgumentNullException.ThrowIfNull(wikis);
        return WikiPlace.All(wikis).FirstOrDefault(p => Names(p.Wiki) && (Branch is null || string.Equals(Branch, p.Branch, StringComparison.Ordinal)));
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
    /// The page <paramref name="uri"/> names in a wiki of the connected project, or null: another page, project or
    /// organisation, or a form that is not known. <c>_wiki/wikis/{wiki}</c> with <c>pagePath</c>, or followed by the page's
    /// number and any name.
    /// </summary>
    public static WikiLink? Read(ActiveConnection connection, Uri? uri)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (uri is not { IsAbsoluteUri: true } || !connection.Organization.Owns(uri))
        {
            return null;
        }

        var path = uri.AbsolutePath[connection.Organization.BaseUri.AbsolutePath.Length..];
        if (path.Contains("%2f", StringComparison.OrdinalIgnoreCase) || path.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (parts is not [var project, var area, var wikis, var wiki, .. var rest]
            || !Is(area, "_wiki")
            || !Is(wikis, "wikis")
            || !(Is(project, connection.Project) || (Guid.TryParse(project, out var id) && id != Guid.Empty && id == connection.ProjectId)))
        {
            return null;
        }

        var query = QueryOf(uri);
        var branch = query.GetValueOrDefault("wikiVersion");
        if (branch is not null && !branch.StartsWith("GB", StringComparison.Ordinal))
        {
            // A tag or a commit: the app reads branches.
            return null;
        }

        var anchor = uri.Fragment.Length > 1 ? Uri.UnescapeDataString(uri.Fragment[1..]) : query.GetValueOrDefault("anchor")?.TrimStart('#');
        var link = new WikiLink(wiki, null, null, branch?[2..], string.IsNullOrEmpty(anchor) ? null : anchor);
        return rest switch
        {
            [] => link with { Path = query.GetValueOrDefault("pagePath") is { Length: > 0 } page ? "/" + page.Trim('/') : null },
            [var number, ..] when rest.Count <= 2 && ItemAddresses.IdOf(number) is { } pageId => link with { PageId = pageId },
            _ => null,
        };
    }

    private static Dictionary<string, string> QueryOf(Uri uri)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                values.TryAdd(Uri.UnescapeDataString(pair[..equals]), Uri.UnescapeDataString(pair[(equals + 1)..]));
            }
        }

        return values;
    }

    private static bool Is(string part, string name) => string.Equals(part, name, StringComparison.OrdinalIgnoreCase);
}
