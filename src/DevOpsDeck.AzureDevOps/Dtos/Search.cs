using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// The body of the three Search calls (Fetch Work Item, Code and Wiki Search Results, 7.1): the text, the page, and the
/// filters that keep it to the connected project. No facets and no order are asked for.
/// </summary>
/// <param name="SearchText">The text.</param>
/// <param name="Skip">How many results to leave out first.</param>
/// <param name="Top">How many to give.</param>
/// <param name="Filters">What to search in.</param>
/// <param name="IncludeSnippet">Code only: also the code around each hit. Left out of the body when null.</param>
public sealed record SearchRequest(
    string SearchText,
    [property: JsonPropertyName("$skip")] int Skip,
    [property: JsonPropertyName("$top")] int Top,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Filters,
    bool? IncludeSnippet = null);

/// <summary>A work item search answer. <see cref="Count"/> is every match, not the ones in <see cref="Results"/>.</summary>
public sealed record WorkItemSearchResponse(int? Count, IReadOnlyList<WorkItemSearchResult>? Results, int? InfoCode);

/// <summary>One work item found: its fields by reference name, lower case in Microsoft's sample (<c>system.id</c>).</summary>
public sealed record WorkItemSearchResult(IReadOnlyDictionary<string, JsonElement>? Fields);

/// <summary>A code search answer.</summary>
public sealed record CodeSearchResponse(int? Count, IReadOnlyList<CodeSearchResult>? Results, int? InfoCode);

/// <summary>One file found.</summary>
/// <param name="FileName">Its name.</param>
/// <param name="Path">Its path.</param>
/// <param name="Repository">The repository it is in.</param>
/// <param name="Versions">The branches it was found on.</param>
/// <param name="Matches">
/// Where in it, by area (<c>content</c>, <c>fileName</c>): as it came, since only a part of a hit is documented and a
/// result without places is still a result.
/// </param>
public sealed record CodeSearchResult(string? FileName, string? Path, SearchRepository? Repository, IReadOnlyList<SearchVersion>? Versions, JsonElement? Matches = null);

/// <summary>A found file's repository; <see cref="Type"/> is <c>git</c> or <c>tfvc</c>.</summary>
public sealed record SearchRepository(string? Name, string? Type, string? Id = null);

/// <summary>A branch the file was found in.</summary>
public sealed record SearchVersion(string? BranchName);

/// <summary>A wiki search answer.</summary>
public sealed record WikiSearchResponse(int? Count, IReadOnlyList<WikiSearchResult>? Results, int? InfoCode);

/// <summary>One wiki page found.</summary>
/// <param name="FileName">Its file's name.</param>
/// <param name="Path">Its file in the wiki's repository.</param>
/// <param name="Wiki">The wiki it is in.</param>
/// <param name="Hits">
/// The parts of it that hold the text, the best first, by field (<c>content</c>, <c>fileNames</c>): as it came, since a result
/// without them is still a result.
/// </param>
public sealed record WikiSearchResult(string? FileName, string? Path, SearchWiki? Wiki, JsonElement? Hits = null);

/// <summary>The wiki a page is in: <see cref="MappedPath"/> is its root folder, <see cref="Version"/> its branch.</summary>
public sealed record SearchWiki(string? Name, string? MappedPath, string? Version, string? Id = null);
