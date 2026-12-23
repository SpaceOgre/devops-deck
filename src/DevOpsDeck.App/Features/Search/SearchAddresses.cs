using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Search;

/// <summary>
/// The web pages of a found file and wiki page, on the organisation's own host, built from the connection and the names in
/// the answer (each escaped as one path segment or query value), never from an address the answer carries.
/// </summary>
public static class SearchAddresses
{
    /// <summary>
    /// A file: <c>{organisation}/{project}/_git/{repository}?path=…&amp;version=GB{branch}</c>. Null when the answer does not
    /// name a Git repository and a path (the caller then links the search page).
    /// </summary>
    public static Uri? File(ActiveConnection connection, string repository, string? repositoryType, string path, string? branch)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(path);
        if (repository.Trim().Trim('.').Length == 0
            || path.Length == 0
            || (repositoryType is { Length: > 0 } && !string.Equals(repositoryType, "git", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var version = branch is { Length: > 0 }
            ? "&version=GB" + Uri.EscapeDataString(GitRefs.Branch(branch))
            : string.Empty;
        return new Uri($"{connection.ProjectUrl}_git/{AdoPath.Segment(repository)}?path={Uri.EscapeDataString(path)}{version}");
    }

    /// <summary>
    /// The path of a wiki page (<c>/Guides/Set up</c>) from its file in the wiki's repository: the wiki's mapped folder and
    /// <c>.md</c> are taken off, a hyphen is a space and an escape (<c>%2D</c>) is its character, as Azure DevOps names
    /// wiki files.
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

    /// <summary>A wiki page: <c>{organisation}/{project}/_wiki/wikis/{wiki}?pagePath=…&amp;wikiVersion=GB{branch}</c>.</summary>
    public static Uri? WikiPage(ActiveConnection connection, string wiki, string pagePath, string? branch)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        ArgumentNullException.ThrowIfNull(pagePath);
        if (wiki.Trim().Trim('.').Length == 0)
        {
            return null;
        }

        var version = branch is { Length: > 0 } ? "&wikiVersion=GB" + Uri.EscapeDataString(branch) : string.Empty;
        return new Uri($"{connection.ProjectUrl}_wiki/wikis/{AdoPath.Segment(wiki)}?pagePath={Uri.EscapeDataString(pagePath)}{version}");
    }
}
