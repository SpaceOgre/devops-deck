using System.Text.Json;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Search;

/// <summary>A wiki page the search service found.</summary>
/// <param name="Path">Its path in the wiki: <c>/How we work/On call</c>.</param>
/// <param name="Wiki">The wiki's name.</param>
/// <param name="WikiId">The wiki's id, or null when the answer has none.</param>
/// <param name="Branch">The branch it was found on, or null.</param>
/// <param name="Text">A part of its text that holds the words, on one line, or null: they are in its title alone.</param>
/// <param name="Words">Where in <paramref name="Text"/> they are.</param>
public sealed record FoundWikiPage(string Path, string Wiki, Guid? WikiId, string? Branch, string? Text, IReadOnlyList<CharRange> Words)
{
    /// <summary>Its title: the last part of its path.</summary>
    public string Title => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>What one wiki search found.</summary>
/// <param name="Pages">At most the number asked for; one without a name is left out.</param>
/// <param name="Received">How many results came, with those left out.</param>
/// <param name="Total">How many there are in all.</param>
/// <param name="Note">Why nothing was found, when the service says so, else null.</param>
public sealed record FoundWikiPages(IReadOnlyList<FoundWikiPage> Pages, int Received, int Total, string? Note);

/// <summary>Searches the pages of the connected project's wikis: one request to the search service, which only reads.</summary>
public static class SearchWikiPages
{
    /// <param name="connection">The connection.</param>
    /// <param name="text">What to search for.</param>
    /// <param name="top">The most pages.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static async Task<FoundWikiPages> RunAsync(ActiveConnection connection, string text, int top, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var answer = await connection.Search.SearchWikiAsync(connection.Project, text, top, cancellationToken);
        var results = answer.Results ?? [];
        var pages = new List<FoundWikiPage>();
        foreach (var result in results.Take(top))
        {
            var (found, words) = TextOf(result.Hits);
            var page = new FoundWikiPage(
                WikiAddress.PagePath(SearchText.Plain(result.Path), result.Wiki?.MappedPath),
                SearchText.Plain(result.Wiki?.Name),
                Guid.TryParse(result.Wiki?.Id, out var id) ? id : null,
                result.Wiki?.Version,
                found,
                words);
            if (page.Title.Length > 0)
            {
                pages.Add(page);
            }
        }

        return new FoundWikiPages(pages, results.Count, answer.Count ?? results.Count, SearchText.Note(answer.InfoCode));
    }

    // The best part of the text; one that says nothing, or an answer of another shape, is none.
    private static (string? Text, IReadOnlyList<CharRange> Words) TextOf(JsonElement? hits)
    {
        if (hits is not { ValueKind: JsonValueKind.Array } fields)
        {
            return (null, []);
        }

        foreach (var field in fields.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object
            && f.TryGetProperty("fieldReferenceName", out var name) && name.ValueKind == JsonValueKind.String && name.ValueEquals("content")))
        {
            if (!field.TryGetProperty("highlights", out var parts) || parts.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var part in parts.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.String))
            {
                if (SearchText.Marked(part.GetString()) is { Text.Length: > 0 } marked)
                {
                    return marked;
                }
            }
        }

        return (null, []);
    }
}
