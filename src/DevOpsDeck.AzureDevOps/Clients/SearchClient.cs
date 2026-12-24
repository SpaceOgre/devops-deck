using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Searches one project's work items, code and wiki pages with Microsoft's documented Search API on the search service
/// (<see cref="AdoOrganization.SearchUri"/>, sent by <see cref="AdoHttp.PostSearchAsync{T}"/>): the third exception to
/// the rule that the credential goes only to the organisation's own host. A POST that
/// reads: it changes nothing. Nothing else may use it.
/// </summary>
public sealed class SearchClient(AdoHttp http)
{
    /// <summary>The largest answer read.</summary>
    public const long MaxResponseBytes = 4 * 1024 * 1024;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>Work items of <paramref name="project"/> matching <paramref name="text"/>, at most <paramref name="top"/>.</summary>
    public Task<WorkItemSearchResponse> SearchWorkItemsAsync(string project, string text, int top, CancellationToken cancellationToken) =>
        SendAsync(AdoSearchKind.WorkItems, "System.TeamProject", project, text, top, AdoJsonContext.Default.WorkItemSearchResponse, cancellationToken);

    /// <summary>
    /// Files of <paramref name="project"/> matching <paramref name="text"/>, at most <paramref name="top"/>; with the code around
    /// each hit when asked for, and only of the repository named <paramref name="repository"/> when one is given.
    /// </summary>
    public Task<CodeSearchResponse> SearchCodeAsync(string project, string text, int top, CancellationToken cancellationToken, bool withSnippets = false, string? repository = null) =>
        SendAsync(AdoSearchKind.Code, "Project", project, text, top, AdoJsonContext.Default.CodeSearchResponse, cancellationToken, withSnippets ? true : null, repository);

    /// <summary>Wiki pages of <paramref name="project"/> matching <paramref name="text"/>, at most <paramref name="top"/>.</summary>
    public Task<WikiSearchResponse> SearchWikiAsync(string project, string text, int top, CancellationToken cancellationToken) =>
        SendAsync(AdoSearchKind.Wiki, "Project", project, text, top, AdoJsonContext.Default.WikiSearchResponse, cancellationToken);

    private Task<T> SendAsync<T>(
        AdoSearchKind kind,
        string projectFilter,
        string project,
        string text,
        int top,
        JsonTypeInfo<T> resultType,
        CancellationToken cancellationToken,
        bool? includeSnippet = null,
        string? repository = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        var filters = new Dictionary<string, IReadOnlyList<string>> { [projectFilter] = [project] };
        if (repository is not null)
        {
            filters["Repository"] = [repository];
        }

        var body = new SearchRequest(text, 0, top, filters, includeSnippet);
        return _http.PostSearchAsync(_http.Organization.SearchUri(project, kind), project, body, resultType, MaxResponseBytes, cancellationToken);
    }
}
