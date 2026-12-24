using System.Text.Json;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Search;

/// <summary>A place in a found file, as far as the answer has it.</summary>
/// <param name="Offset">Its first character, counted from the start of the file.</param>
/// <param name="Line">Its line, from 1, or null: not documented, so it may not be there.</param>
/// <param name="Snippet">The code there on one line, or null: as <paramref name="Line"/>.</param>
public sealed record CodeMatch(int Offset, int? Line, string? Snippet);

/// <summary>A file the search service found.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Path">Its path in the repository.</param>
/// <param name="Repository">The repository's name.</param>
/// <param name="RepositoryId">The id of a Git repository, or null when the answer has none.</param>
/// <param name="Branch">The first branch it was found on (<c>main</c>), or null.</param>
/// <param name="Web">Its page in the browser, or null when it is in no Git repository.</param>
/// <param name="Matches">Where in it, in the answer's order.</param>
public sealed record FoundFile(string Name, string Path, string Repository, Guid? RepositoryId, string? Branch, Uri? Web, IReadOnlyList<CodeMatch> Matches);

/// <summary>What one code search found.</summary>
/// <param name="Files">At most the number asked for; one without a name is left out.</param>
/// <param name="Received">How many results came, with those left out.</param>
/// <param name="Total">How many there are in all.</param>
/// <param name="Note">Why nothing was found, when the service says so, else null.</param>
public sealed record FoundCode(IReadOnlyList<FoundFile> Files, int Received, int Total, string? Note);

/// <summary>Searches the connected project's code, or one of its repositories: one request to the search service, which only reads.</summary>
public static class SearchCode
{
    /// <summary>What a 404 means: without the Code Search extension the resource is not there.</summary>
    public const string NotAvailable = "Code search is not available in this organisation: it may need the Code Search extension.";

    /// <param name="connection">The connection.</param>
    /// <param name="text">What to search for.</param>
    /// <param name="top">The most files.</param>
    /// <param name="withSnippets">Whether the code around each hit is asked for.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="only">The only repository to search, by its name; null for all of the project's.</param>
    public static async Task<FoundCode> RunAsync(ActiveConnection connection, string text, int top, bool withSnippets, CancellationToken cancellationToken, string? only = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var answer = await connection.Search.SearchCodeAsync(connection.Project, text, top, cancellationToken, withSnippets, only);
        var results = answer.Results ?? [];
        var files = new List<FoundFile>();
        foreach (var result in results.Take(top))
        {
            var path = SearchText.Plain(result.Path);
            var repository = SearchText.Plain(result.Repository?.Name);
            var name = SearchText.Plain(result.FileName);
            if (name.Length == 0)
            {
                name = path[(path.LastIndexOf('/') + 1)..];
            }

            if (name.Length == 0)
            {
                continue;
            }

            var branch = result.Versions is [var first, ..] && first.BranchName is { Length: > 0 } written ? GitRefs.Branch(written) : null;
            var web = SearchAddresses.File(connection, repository, result.Repository?.Type, path, branch);
            files.Add(new FoundFile(
                name,
                path,
                repository,
                web is not null && Guid.TryParse(result.Repository?.Id, out var id) ? id : null,
                branch,
                web,
                Places(result.Matches)));
        }

        return new FoundCode(files, results.Count, answer.Count ?? results.Count, SearchText.Note(answer.InfoCode));
    }

    // Only charOffset and length are documented. Whatever is missing or of another shape is left out, never an error.
    private static IReadOnlyList<CodeMatch> Places(JsonElement? matches)
    {
        if (matches is not { ValueKind: JsonValueKind.Object } areas
            || !areas.TryGetProperty("content", out var hits) || hits.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. hits.EnumerateArray()
            .Where(h => h.ValueKind == JsonValueKind.Object)
            .Select(h => (Offset: Number(h, "charOffset"), Line: Number(h, "line"), Snippet: Text(h, "codeSnippet")))
            .Where(h => h.Offset >= 0)
            .Select(h => new CodeMatch(h.Offset!.Value, h.Line > 0 ? h.Line : null, h.Snippet))];
    }

    private static int? Number(JsonElement of, string name) =>
        of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static string? Text(JsonElement of, string name) =>
        of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && SearchText.Plain(value.GetString()) is { Length: > 0 } text ? text : null;
}
