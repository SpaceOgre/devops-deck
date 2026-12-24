using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Features.Wiki;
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
            Explain = error => error.Kind == AdoErrorKind.NotFound ? SearchCode.NotAvailable : null,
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
        var found = await SearchCode.RunAsync(connection, text, PaletteSearch.MaxHits, withSnippets: false, cancellationToken);
        var all = SearchText.Page(connection, text, "code");
        var hits = new List<SearchHit>();
        foreach (var file in found.Files)
        {
            var type = FileType.Of(file.Name);
            hits.Add(new SearchHit(file.Name, $"{file.Repository} · {file.Path}", type.Icon, null, null, file.Web ?? all) { FileKind = type.Kind });
        }

        return new SearchAnswer(hits, found.Total, found.Received, found.Note);
    }

    private static async Task<SearchAnswer> ReadWikiAsync(FeatureContext context, string text, CancellationToken cancellationToken)
    {
        var connection = context.RequireConnection();
        var answer = await connection.Search.SearchWikiAsync(connection.Project, text, PaletteSearch.MaxHits, cancellationToken);
        var all = SearchText.Page(connection, text, "wiki");
        var hits = new List<SearchHit>();
        foreach (var result in (answer.Results ?? []).Take(PaletteSearch.MaxHits))
        {
            var pagePath = WikiAddress.PagePath(SearchText.Plain(result.Path), result.Wiki?.MappedPath);
            var title = pagePath[(pagePath.LastIndexOf('/') + 1)..];
            if (title.Length == 0)
            {
                continue;
            }

            var wiki = SearchText.Plain(result.Wiki?.Name);
            var web = WikiAddress.Page(connection, wiki, pagePath, result.Wiki?.Version);
            hits.Add(new SearchHit(title, wiki, "Icon.FileText", null, null, web ?? all));
        }

        var received = answer.Results?.Count ?? 0;
        return new SearchAnswer(hits, answer.Count ?? received, received, SearchText.Note(answer.InfoCode));
    }
}
