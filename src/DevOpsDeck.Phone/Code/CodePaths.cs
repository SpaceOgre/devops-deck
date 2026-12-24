using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Shared.Connection;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.Phone.Code;

/// <summary>Paths in a repository: how they are written, their address in the browser, and what a README's links lead to.</summary>
public static partial class CodePaths
{
    // Where a link's address stands in the text is all that is read with it. The view parses the text for itself.
    private static readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
        .UsePreciseSourceLocation()
        .UsePipeTables()
        .UseYamlFrontMatter()
        .DisableHtml()
        .Build();

    /// <summary>A path with a slash first and none at the end; the root is <c>/</c>.</summary>
    public static string Folder(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return "/" + path.Trim('/');
    }

    /// <summary>The last part of a path, and what is before it without the slash at its start (empty: the root).</summary>
    public static (string Name, string Folder) Split(string path)
    {
        var bare = Folder(path)[1..];
        var slash = bare.LastIndexOf('/');
        return (bare[(slash + 1)..], slash < 0 ? string.Empty : bare[..slash]);
    }

    /// <summary>Whether a file of this name is shown under its folder's files.</summary>
    public static bool IsReadme(string name) =>
        string.Equals(name, "README.md", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "README.markdown", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The path that <paramref name="link"/>, written in a file of <paramref name="folder"/>, leads to; null for an address
    /// (<c>https:</c>, <c>mailto:</c>), for a place in the same text and for what leaves the repository.
    /// </summary>
    public static string? Target(string link, string folder)
    {
        ArgumentNullException.ThrowIfNull(link);
        var written = link.Split('#', '?')[0].Trim();
        if (written.Length == 0 || written.StartsWith("//", StringComparison.Ordinal) || written.Contains('\\', StringComparison.Ordinal) || Scheme().IsMatch(written))
        {
            return null;
        }

        var parts = written.StartsWith('/') ? [] : Folder(folder).Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var part in written.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return "/" + string.Join('/', parts);
    }

    /// <summary>
    /// <paramref name="markdown"/> with each link to a file or folder of the repository written as its address, which the
    /// app opens itself. Every other link, and every picture, stays as it was written. So does the whole of a text that
    /// cannot be parsed (nested too deep): the view then shows it as plain text.
    /// </summary>
    /// <param name="markdown">The text.</param>
    /// <param name="folder">The folder its file is in.</param>
    /// <param name="address">The address of a path, or null: then the link stays.</param>
    public static string WithLinks(string markdown, string folder, Func<string, Uri?> address)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(address);
        List<(SourceSpan Span, string Address)> found = [];
        MarkdownDocument document;
        try
        {
            document = Markdown.Parse(markdown, _pipeline);
        }
#pragma warning disable CA1031 // Any failure of the parser: as MarkdownView, which then falls back for itself.
        catch (Exception)
#pragma warning restore CA1031
        {
            return markdown;
        }

        foreach (var link in document.Descendants<LinkInline>().Where(l => l is { IsImage: false, IsAutoLink: false }))
        {
            // [text][1] has its address where 1 is defined; a definition that only a picture uses is not come to.
            var (span, url) = link.Reference is { } definition ? (definition.UrlSpan, definition.Url) : (link.UrlSpan, link.Url);
            if (url is not null && span.Length > 0 && span.End < markdown.Length && Target(url, folder) is { } path && address(path) is { } uri)
            {
                found.Add((span, uri.AbsoluteUri));
            }
        }

        foreach (var (span, uri) in found.DistinctBy(f => f.Span.Start).OrderByDescending(f => f.Span.Start))
        {
            // An address in angle brackets keeps them.
            var isFramed = markdown[span.Start] == '<';
            markdown = $"{markdown[..span.Start]}{(isFramed ? $"<{uri}>" : uri)}{markdown[(span.End + 1)..]}";
        }

        return markdown;
    }

    /// <summary>The page of <paramref name="path"/> on <paramref name="branch"/> in the browser; null without the repository's name.</summary>
    internal static Uri? Address(ActiveConnection connection, string? repository, string path, string branch) =>
        repository is null ? null : SearchAddresses.File(connection, repository, "git", path, branch);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*:")]
    private static partial Regex Scheme();
}
