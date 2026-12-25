using System.Globalization;
using System.Text;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// A project's wikis and their pages (the Wiki area, scope Wiki (Read), <c>vso.wiki</c>; the three writes Wiki (Read &amp; write),
/// <c>vso.wiki_write</c>), on the organisation's own host.
/// A page's pictures and its history are no part of this area: they are files and commits of the wiki's repository
/// (<see cref="GitClient"/>, scope Code).
/// </summary>
public sealed class WikiClient(AdoHttp http)
{
    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>The largest answer read, in bytes: a page with its text, or a level of pages.</summary>
    public const long MaxPageBytes = 4L * 1024 * 1024;

    /// <summary>The path of a wiki's root, which holds the first level and is no page itself.</summary>
    public const string Root = "/";

    /// <summary>The project's wikis: its own and those published from its repositories (Wikis - List 7.1, <c>GET {project}/_apis/wiki/wikis</c>).</summary>
    public Task<IReadOnlyList<WikiInfo>> ListAsync(string project, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(WikisPath(project), AdoJsonContext.Default.AdoListWikiInfo, cancellationToken: cancellationToken);

    /// <summary>
    /// The page at <paramref name="path"/> (Pages - Get Page 7.1, <c>GET {project}/_apis/wiki/wikis/{wiki}/pages?path=…</c>):
    /// with its text or without, and with as much of what is below it as <paramref name="below"/> says.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="wikiId">The wiki.</param>
    /// <param name="path">The page's path, or <see cref="Root"/>.</param>
    /// <param name="branch">The branch it is read from; null: the wiki's own choice.</param>
    /// <param name="content">Whether to read its text.</param>
    /// <param name="below">Which pages below it to read, always without their text.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public Task<WikiPage> GetPageAsync(
        string project,
        Guid wikiId,
        string path,
        string? branch,
        bool content,
        WikiPagesBelow below,
        CancellationToken cancellationToken = default) =>
        _http.GetBoundedAsync(PagesPath(project, wikiId), AdoJsonContext.Default.WikiPage, MaxPageBytes, PageQuery(path, branch, content, below), cancellationToken: cancellationToken);

    /// <summary>
    /// The page with the number <paramref name="pageId"/>, with its text (Pages - Get Page By Id 7.1,
    /// <c>GET {project}/_apis/wiki/wikis/{wiki}/pages/{id}</c>): what an address copied from the web page names. It takes no branch.
    /// </summary>
    public Task<WikiPage> GetPageByIdAsync(string project, Guid wikiId, int pageId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageId, 1);
        return _http.GetBoundedAsync(
            $"{PagesPath(project, wikiId)}/{pageId.ToString(CultureInfo.InvariantCulture)}",
            AdoJsonContext.Default.WikiPage,
            MaxPageBytes,
            new AdoQuery { { "includeContent", "true" } },
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The page at <paramref name="path"/> with its text and its version: what <see cref="SavePageAsync"/> must name. Its version is
    /// null when Azure DevOps sent none; the page can then not be saved.
    /// </summary>
    public Task<Versioned<WikiPage>> GetPageToEditAsync(string project, Guid wikiId, string path, string? branch, CancellationToken cancellationToken = default) =>
        _http.GetVersionedAsync(PagesPath(project, wikiId), AdoJsonContext.Default.WikiPage, MaxPageBytes, PageQuery(path, branch, content: true, WikiPagesBelow.None), cancellationToken);

    /// <summary>
    /// Replaces the text of the page at <paramref name="path"/> (Pages - Create Or Update 7.1, <c>PUT</c> with <c>If-Match</c>):
    /// only while it still has <paramref name="version"/>, so a change of somebody else is never overwritten.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="wikiId">The wiki.</param>
    /// <param name="path">The page's path.</param>
    /// <param name="branch">The branch it is saved to.</param>
    /// <param name="content">Its whole new text.</param>
    /// <param name="version">The version the text was written from, as <see cref="GetPageToEditAsync"/> gave it.</param>
    /// <param name="comment">What changed, or null.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task<Versioned<WikiPage>> SavePageAsync(
        string project, Guid wikiId, string path, string? branch, string content, string version, string? comment, CancellationToken cancellationToken = default)
    {
        // "*" would match whatever is there.
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentOutOfRangeException.ThrowIfEqual(version.Trim().Trim('"'), "*", nameof(version));
        return PutPageAsync(project, wikiId, path, branch, content, version, comment, cancellationToken);
    }

    /// <summary>
    /// Creates the page at <paramref name="path"/>: the same request without a version, which Azure DevOps takes for a page that is
    /// not there. The page above it must exist.
    /// </summary>
    public Task<Versioned<WikiPage>> CreatePageAsync(
        string project, Guid wikiId, string path, string? branch, string content, string? comment, CancellationToken cancellationToken = default) =>
        PutPageAsync(project, wikiId, path, branch, content, null, comment, cancellationToken);

    /// <summary>
    /// Uploads a picture or another file for the pages of a wiki, once (Attachments - Create 7.1,
    /// <c>PUT {project}/_apis/wiki/wikis/{wiki}/attachments?name=…</c>): a commit to the wiki's branch. The body is the file as
    /// Base64, see docs/agents/wiki.md.
    /// </summary>
    public Task<WikiAttachment> UploadAttachmentAsync(
        string project, Guid wikiId, string? branch, string name, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) =>
        _http.PutBytesOnceAsync(
            AttachmentsPath(project, wikiId),
            Encoding.ASCII.GetBytes(Convert.ToBase64String(content.Span)),
            AdoJsonContext.Default.WikiAttachment,
            AttachmentQuery(name, branch),
            cancellationToken);

    private Task<Versioned<WikiPage>> PutPageAsync(
        string project, Guid wikiId, string path, string? branch, string content, string? version, string? comment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfEqual(path, Root);
        return _http.PutOnceAsync(
            PagesPath(project, wikiId),
            new WikiPageText(content),
            AdoJsonContext.Default.WikiPageText,
            AdoJsonContext.Default.WikiPage,
            MaxPageBytes,
            SaveQuery(path, branch, comment),
            version,
            cancellationToken);
    }

    /// <summary>The query a save sends.</summary>
    public static AdoQuery SaveQuery(string path, string? branch, string? comment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new()
        {
            { "path", path },
            { "comment", string.IsNullOrWhiteSpace(comment) ? null : comment.Trim() },
            { "versionDescriptor.version", branch },
            { "versionDescriptor.versionType", branch is null ? null : "branch" },
        };
    }

    /// <summary>The query an upload sends.</summary>
    public static AdoQuery AttachmentQuery(string name, string? branch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new()
        {
            { "name", name },
            { "versionDescriptor.version", branch },
            { "versionDescriptor.versionType", branch is null ? null : "branch" },
        };
    }

    /// <summary>The query <see cref="GetPageAsync"/> sends.</summary>
    public static AdoQuery PageQuery(string path, string? branch, bool content, WikiPagesBelow below)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new()
        {
            { "path", path },
            { "recursionLevel", below switch { WikiPagesBelow.OneLevel => "oneLevel", WikiPagesBelow.All => "full", WikiPagesBelow.None => "none" } },
            { "includeContent", content ? "true" : "false" },
            { "versionDescriptor.version", branch },
            { "versionDescriptor.versionType", branch is null ? null : "branch" },
        };
    }

    /// <summary>The path of a project's wikis.</summary>
    public static string WikisPath(string project) => $"{AdoPath.Segment(project)}/_apis/wiki/wikis";

    /// <summary>The path of a wiki's pages.</summary>
    public static string PagesPath(string project, Guid wikiId) => $"{WikisPath(project)}/{wikiId:D}/pages";

    /// <summary>The path of a wiki's attachments.</summary>
    public static string AttachmentsPath(string project, Guid wikiId) => $"{WikisPath(project)}/{wikiId:D}/attachments";
}

/// <summary>Which pages below a page a read gives (Pages - Get Page's <c>recursionLevel</c>).</summary>
public enum WikiPagesBelow
{
    /// <summary>None.</summary>
    None,

    /// <summary>Those directly below it.</summary>
    OneLevel,

    /// <summary>Every one, at any depth.</summary>
    All,
}
