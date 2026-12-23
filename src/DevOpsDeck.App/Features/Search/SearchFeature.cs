using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Search;

/// <summary>
/// The code and wiki groups of the palette's search, one request each to the search service. A result opens in the
/// browser: the app has no place for a file or a wiki page. The work items group is the Work items slice's.
/// </summary>
public static class SearchFeature
{
    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddSearchSource(new PaletteSearchSource(
            "Code",
            "Icon.File",
            "Code",
            "All code results in the browser",
            ReadCodeAsync,
            (connection, text) => SearchText.Page(connection, text, "code"))
        {
            // Without the Code Search extension the resource is not there.
            Explain = error => error.Kind == AdoErrorKind.NotFound
                ? "Code search is not available in this organisation: it may need the Code Search extension."
                : null,
        });
        shell.AddSearchSource(new PaletteSearchSource(
            "Wiki pages",
            "Icon.FileText",
            "Wiki",
            "All wiki pages in the browser",
            ReadWikiAsync,
            (connection, text) => SearchText.Page(connection, text, "wiki")));
    }

    private static async Task<SearchAnswer> ReadCodeAsync(FeatureContext context, string text, CancellationToken cancellationToken)
    {
        var connection = context.RequireConnection();
        var answer = await connection.Search.SearchCodeAsync(connection.Project, text, PaletteSearch.MaxHits, cancellationToken);
        var all = SearchText.Page(connection, text, "code");
        var hits = new List<SearchHit>();
        foreach (var result in (answer.Results ?? []).Take(PaletteSearch.MaxHits))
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

            var web = SearchAddresses.File(connection, repository, result.Repository?.Type, path, result.Versions is [var first, ..] ? first.BranchName : null);
            var type = FileType.Of(name);
            hits.Add(new SearchHit(name, $"{repository} · {path}", type.Icon, null, null, web ?? all) { FileKind = type.Kind });
        }

        var received = answer.Results?.Count ?? 0;
        return new SearchAnswer(hits, answer.Count ?? received, received, SearchText.Note(answer.InfoCode));
    }

    private static async Task<SearchAnswer> ReadWikiAsync(FeatureContext context, string text, CancellationToken cancellationToken)
    {
        var connection = context.RequireConnection();
        var answer = await connection.Search.SearchWikiAsync(connection.Project, text, PaletteSearch.MaxHits, cancellationToken);
        var all = SearchText.Page(connection, text, "wiki");
        var hits = new List<SearchHit>();
        foreach (var result in (answer.Results ?? []).Take(PaletteSearch.MaxHits))
        {
            var pagePath = SearchAddresses.PagePath(SearchText.Plain(result.Path), result.Wiki?.MappedPath);
            var title = pagePath[(pagePath.LastIndexOf('/') + 1)..];
            if (title.Length == 0)
            {
                continue;
            }

            var wiki = SearchText.Plain(result.Wiki?.Name);
            var web = SearchAddresses.WikiPage(connection, wiki, pagePath, result.Wiki?.Version);
            hits.Add(new SearchHit(title, wiki, "Icon.FileText", null, null, web ?? all));
        }

        var received = answer.Results?.Count ?? 0;
        return new SearchAnswer(hits, answer.Count ?? received, received, SearchText.Note(answer.InfoCode));
    }
}
