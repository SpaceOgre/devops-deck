using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// The body of the three Search calls (Fetch Work Item, Code and Wiki Search Results, 7.1): the text, the page, and the
/// filters that keep it to the connected project. Nothing else is sent (no facets, no snippets, no order).
/// </summary>
public sealed record SearchRequest(
    string SearchText,
    [property: JsonPropertyName("$skip")] int Skip,
    [property: JsonPropertyName("$top")] int Top,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Filters);

/// <summary>A work item search answer. <see cref="Count"/> is every match, not the ones in <see cref="Results"/>.</summary>
public sealed record WorkItemSearchResponse(int? Count, IReadOnlyList<WorkItemSearchResult>? Results, int? InfoCode);

/// <summary>One work item found: its fields by reference name, lower case in Microsoft's sample (<c>system.id</c>).</summary>
public sealed record WorkItemSearchResult(IReadOnlyDictionary<string, JsonElement>? Fields);

/// <summary>A code search answer.</summary>
public sealed record CodeSearchResponse(int? Count, IReadOnlyList<CodeSearchResult>? Results, int? InfoCode);

/// <summary>One file found.</summary>
public sealed record CodeSearchResult(string? FileName, string? Path, SearchRepository? Repository, IReadOnlyList<SearchVersion>? Versions);

/// <summary>A found file's repository; <see cref="Type"/> is <c>git</c> or <c>tfvc</c>.</summary>
public sealed record SearchRepository(string? Name, string? Type);

/// <summary>A branch the file was found in.</summary>
public sealed record SearchVersion(string? BranchName);

/// <summary>A wiki search answer.</summary>
public sealed record WikiSearchResponse(int? Count, IReadOnlyList<WikiSearchResult>? Results, int? InfoCode);

/// <summary>One wiki page found: <see cref="Path"/> is its file in the wiki's repository.</summary>
public sealed record WikiSearchResult(string? FileName, string? Path, SearchWiki? Wiki);

/// <summary>The wiki a page is in: <see cref="MappedPath"/> is its root folder, <see cref="Version"/> its branch.</summary>
public sealed record SearchWiki(string? Name, string? MappedPath, string? Version);
