using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// What the addresses in a wiki page mean: another page by its path (from the root, or from the page's own folder, with or
/// without <c>.md</c>), a picture or a file of the wiki's repository. Each becomes the absolute web address on the
/// organisation's host, so what is a link, and what is sent the token, is decided by the same rules as in any other text.
/// </summary>
/// <param name="connection">The project.</param>
/// <param name="place">The wiki the page is in.</param>
/// <param name="page">The page the text is of.</param>
/// <param name="hasPage">Whether the wiki has a page at a path, or null when that is not known (<see cref="WikiPages.HasPage"/>).</param>
public sealed class WikiLinks(ActiveConnection connection, WikiPlace place, WikiPageRef page, Func<string, bool?>? hasPage = null) : IMarkdownAddresses
{
    public string? Resolve(string url, bool isImage)
    {
        ArgumentNullException.ThrowIfNull(url);
        var written = url.Trim();
        if (written.Length == 0 || written.StartsWith('#'))
        {
            return written;
        }

        // Another scheme is judged by the rule for every text. "//host/x" names a host, not a path of the wiki.
        if (written.StartsWith("//", StringComparison.Ordinal) || written.StartsWith('\\'))
        {
            return null;
        }

        if (HasScheme(written))
        {
            return written;
        }

        var hash = written.IndexOf('#', StringComparison.Ordinal);
        var anchor = hash < 0 ? null : Uri.UnescapeDataString(written[(hash + 1)..]);
        var path = hash < 0 ? written : written[..hash];
        if (path.IndexOf('?', StringComparison.Ordinal) is var query and >= 0)
        {
            anchor ??= AnchorIn(path[(query + 1)..]);
            path = path[..query];
        }

        if (path.Length == 0)
        {
            return null;
        }

        if (isImage || IsAttachment(path))
        {
            return File(Uri.UnescapeDataString(path), isImage);
        }

        return PageAt(path) is { } target && !IsFile(path, target)
            ? WikiAddress.Page(connection, place.Wiki.Name, target, place.Branch, anchor)?.AbsoluteUri
            : File(Uri.UnescapeDataString(path), isImage: false);
    }

    // The heading as Azure DevOps writes it into an address: ?anchor=first-steps.
    private static string? AnchorIn(string query) => query.Split('&')
        .Where(p => p.StartsWith("anchor=", StringComparison.OrdinalIgnoreCase) && p.Length > "anchor=".Length)
        .Select(p => Uri.UnescapeDataString(p["anchor=".Length..].Replace('+', ' ')))
        .FirstOrDefault();

    private string? File(string path, bool isImage)
    {
        // Beside the page's own file, when it says where that is; the attachments are at the root.
        var own = page.File is { } file ? WikiFiles.InRepository(place.Wiki, file) : null;
        var folder = own is null ? null : own[..own.LastIndexOf('/')];
        if (folder is null && !path.StartsWith('/'))
        {
            return null;
        }

        if (WikiFiles.Join(folder ?? string.Empty, path) is not { } full)
        {
            return null;
        }

        full = path.StartsWith('/') ? WikiFiles.InRepository(place.Wiki, full) : full;
        return isImage ? WikiFiles.Picture(connection, place, full) : WikiFiles.Web(connection, place, full);
    }

    // The path of the page a link leads to when it is one; null when it leads out of the wiki. A page's path has no "." or
    // "..", so those are worked out before its names are read as Azure DevOps writes files.
    private string? PageAt(string path) =>
        WikiFiles.Join(FolderOf(page.Path), path) is { } full && full != "/"
            ? WikiAddress.PagePath(full, path.StartsWith('/') ? place.Wiki.MappedPath : null)
            : null;

    // The folder in the form a link writes it, so that PagePath reads it back to the same names.
    private static string FolderOf(string pagePath) => string.Join('/', WikiPageRef.ParentOf(pagePath).Split('/').Select(s => Uri.EscapeDataString(s).Replace("-", "%2D", StringComparison.Ordinal)));

    private static bool HasScheme(string url)
    {
        var colon = url.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && char.IsAsciiLetter(url[0]) && url.AsSpan(0, colon).IndexOfAny('/', '?', '#') < 0
            && url.AsSpan(0, colon).IndexOfAnyExcept(_schemeChars) < 0;
    }

    private static readonly System.Buffers.SearchValues<char> _schemeChars =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+-.");

    private static bool IsAttachment(string path) =>
        path.Contains(WikiFiles.Attachments, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(WikiFiles.Attachments[1..], StringComparison.OrdinalIgnoreCase);

    // A page's title may end as a file's name does ("Node.js", "v2.8"). The pages that were read decide; without them an ending
    // that titles do not have is a file's, and one they may have is a page's.
    private bool IsFile(string path, string target)
    {
        var isDocument = Ends(path, _documents);
        return (isDocument || Ends(path, _sources)) && (hasPage?.Invoke(target) is { } known ? !known : isDocument);
    }

    private static bool Ends(string path, string[] endings) => endings.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] _documents =
        [".png", ".jpg", ".jpeg", ".gif", ".svg", ".webp", ".pdf", ".zip", ".docx", ".xlsx", ".pptx", ".csv", ".txt"];

    private static readonly string[] _sources = [".json", ".xml", ".yml", ".yaml", ".ps1", ".sql", ".cs", ".js", ".ts", ".html"];
}
