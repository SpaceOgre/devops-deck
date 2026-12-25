using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A wiki of a project (Wikis - List, <c>WikiV2</c>).</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name: <c>Sample-Project.wiki</c> for a project's own, a chosen one for a published folder.</param>
/// <param name="Type">The project's own wiki, or a folder of a repository published as one.</param>
/// <param name="RepositoryId">The Git repository that holds its files.</param>
/// <param name="MappedPath">The folder in the repository its pages are in; <c>/</c> for a project's own.</param>
/// <param name="Versions">Its branches: one for a project's own, those published for a repository's.</param>
/// <param name="IsDisabled">Whether its repository is switched off, so nothing of it can be read.</param>
public sealed record WikiInfo(
    Guid Id,
    string? Name,
    WikiType Type,
    Guid RepositoryId,
    string? MappedPath,
    IReadOnlyList<WikiVersion>? Versions,
    bool IsDisabled);

/// <summary>A branch a wiki shows.</summary>
/// <param name="Version">The branch's short name: <c>wikiMain</c>, <c>release/2.8</c>.</param>
public sealed record WikiVersion(string? Version);

/// <summary>What kind of wiki it is. Numbers as in Azure DevOps's <c>WikiType</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<WikiType>))]
public enum WikiType
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -1,

    /// <summary>The project's own wiki.</summary>
    ProjectWiki = 0,

    /// <summary>A folder of a repository published as a wiki.</summary>
    CodeWiki = 1,
}

/// <summary>A page of a wiki (Pages - Get Page, <c>WikiPage</c>).</summary>
/// <param name="Id">Its number, when Azure DevOps sends it: for the page asked for, not for those below it.</param>
/// <param name="Path">Its path from the wiki's root: <c>/How we work/On call</c>; <c>/</c> is the root, which is no page.</param>
/// <param name="Order">Its place among the pages beside it, from 0. The pages do not come in this order.</param>
/// <param name="GitItemPath">Its file in the repository: <c>/How-we-work/On-call.md</c>.</param>
/// <param name="IsParentPage">Whether there are pages below it.</param>
/// <param name="Content">Its Markdown, when asked for.</param>
/// <param name="SubPages">The pages below it, when asked for.</param>
public sealed record WikiPage(
    int? Id,
    string? Path,
    int? Order,
    string? GitItemPath,
    bool IsParentPage,
    string? Content,
    IReadOnlyList<WikiPage>? SubPages);

/// <summary>The text a save sends (Pages - Create Or Update, <c>WikiPageCreateOrUpdateParameters</c>).</summary>
public sealed record WikiPageText(string Content);

/// <summary>An uploaded file (Attachments - Create, <c>WikiAttachment</c>).</summary>
/// <param name="Name">Its name.</param>
/// <param name="Path">Its path in the repository, which a page's text names: <c>/.attachments/import-page.png</c>.</param>
public sealed record WikiAttachment(string? Name, string? Path);
