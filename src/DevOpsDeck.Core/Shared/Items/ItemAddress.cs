using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>What an Azure DevOps address is the page of, decided from the address alone.</summary>
public enum ItemAddressKind
{
    /// <summary>A work item: <c>_workitems/edit/{id}</c>, or any page whose query names <c>workitem={id}</c>.</summary>
    WorkItem,

    /// <summary>A pull request: <c>_git/{repository}/pullrequest/{id}</c>.</summary>
    PullRequest,

    /// <summary>A pipeline run: <c>_build/results?buildId={id}</c>.</summary>
    PipelineRun,

    /// <summary>A commit: <c>_git/{repository}/commit/{id}</c> (the app has no place to show one).</summary>
    Commit,

    /// <summary>A pipeline (its definition): <c>_build?definitionId={id}</c> (the app has no place to show one by id).</summary>
    Pipeline,

    /// <summary>Any other page of the organisation.</summary>
    Page,
}

/// <summary>Whose an address is, compared with the connection.</summary>
public enum ItemAddressScope
{
    /// <summary>The connected organisation (its own host and base path, <see cref="AdoOrganization.Owns"/>) and project.</summary>
    ThisProject,

    /// <summary>The connected organisation, another project (or no project where the kind needs one).</summary>
    OtherProject,

    /// <summary>
    /// Not the connected organisation: another organisation, another or a look-alike host, http, another port, user info
    /// in the address. Never sent the token: the browser only.
    /// </summary>
    OtherOrganisation,
}

/// <summary>A file, a folder or the whole of a repository, as <c>_git/{repository}?path=…&amp;version=…</c> names it.</summary>
/// <param name="Repository">The repository's name.</param>
/// <param name="Path">The path, or null: the root.</param>
/// <param name="Version">The version as written (<c>GBmain</c> is the branch main), or null: the default branch.</param>
public sealed record CodeAddress(string Repository, string? Path, string? Version);

/// <summary>
/// One Azure DevOps address, parsed: whose it is (<see cref="Scope"/>), what it is the page of (<see cref="Kind"/>) and
/// the item's id. Built by <see cref="ItemAddresses.Parse"/>.
/// </summary>
/// <param name="Uri">The address as given (opened as is in the browser).</param>
/// <param name="Scope">Whose it is.</param>
/// <param name="Kind">What it is the page of (<see cref="ItemAddressKind.Page"/> for another organisation's address).</param>
/// <param name="Id">The item's id as Azure DevOps writes it (<c>4821</c>; a commit's id in lower case), or null for a page.</param>
/// <param name="Project">The project segment as written (unescaped), or null when the address has none.</param>
public sealed record ItemAddress(Uri Uri, ItemAddressScope Scope, ItemAddressKind Kind, string? Id, string? Project)
{
    /// <summary>A pull request's file the address names (<c>?path=/src/Retry.cs</c>), or null.</summary>
    public string? File { get; init; }

    /// <summary>Whether a pull request's address names its Files section (<c>_a=files</c>).</summary>
    public bool FilesSection { get; init; }

    /// <summary>What a <see cref="ItemAddressKind.Page"/> of the connected project shows of a repository, or null.</summary>
    public CodeAddress? Code { get; init; }

    /// <summary>Whether it is an item of the connected project that the app shows by id: a work item, pull request or run.</summary>
    public bool IsOpenableItem => Scope == ItemAddressScope.ThisProject
        && Kind is ItemAddressKind.WorkItem or ItemAddressKind.PullRequest or ItemAddressKind.PipelineRun;

    /// <summary>The id as a number (work items, pull requests, runs, pipelines), or null.</summary>
    public int? Number => ItemAddresses.IdOf(Id);
}

/// <summary>
/// The one parser for the organisation's item addresses: what links in text (work item texts), the command palette and
/// anything else that meets an Azure DevOps address use, so they agree. Decided from the address alone, no request; an
/// address is the connection's only when <see cref="AdoOrganization.Owns"/> says so (never widened here). Both address
/// forms (<c>https://dev.azure.com/{organisation}/</c> and <c>https://{organisation}.visualstudio.com/</c>, there also
/// with <c>DefaultCollection/</c>), with and without the project, query strings and fragments tolerated. The forms, each
/// documented or assumed, are listed in docs/agents/quirks.md ("Item addresses").
/// </summary>
public static class ItemAddresses
{
    /// <summary>The longest id read: 9 digits, so it always fits an <see cref="int"/> (mentions use the same rule).</summary>
    public const int MaxIdDigits = 9;

    /// <summary>
    /// Parses <paramref name="text"/> as an address: null when it is not an absolute http or https address at all (then it
    /// is not a link); otherwise whose it is and what it names.
    /// </summary>
    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project's name.</param>
    /// <param name="projectId">The connected project's id (an address may name the project by id).</param>
    /// <param name="text">The text, trimmed here; nothing else is done with it.</param>
    public static ItemAddress? Parse(AdoOrganization organisation, string project, Guid projectId, string? text)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        return Parse(organisation, project, projectId, AddressOf(text));
    }

    // A text that is one absolute address and nothing else.
    private static Uri? AddressOf(string? text) =>
        text?.Trim() is { Length: > 0 } trimmed && !trimmed.Any(char.IsWhiteSpace) && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ? uri : null;

    /// <summary>Parses an absolute address (a link's <see cref="Uri"/>); null for a relative one or another scheme.</summary>
    public static ItemAddress? Parse(AdoOrganization organisation, string project, Guid projectId, Uri? uri)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        if (uri is null || !uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        // Owns: https, the default port, no user info, exactly the organisation's host and base path. Anything else is
        // another organisation's, and is never read with the token.
        if (!organisation.Owns(uri))
        {
            return new ItemAddress(uri, ItemAddressScope.OtherOrganisation, ItemAddressKind.Page, null, null);
        }

        var page = new ItemAddress(uri, ItemAddressScope.ThisProject, ItemAddressKind.Page, null, null);
        var path = uri.AbsolutePath[organisation.BaseUri.AbsolutePath.Length..];

        // An escaped slash or backslash would turn one segment into two once unescaped: such an address is only a page.
        if (path.Contains("%2f", StringComparison.OrdinalIgnoreCase) || path.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return page;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (segments.Count > 0 && Is(segments[0], "DefaultCollection")
            && organisation.BaseUri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase))
        {
            segments.RemoveAt(0);
        }

        var query = QueryOf(uri);
        string? projectSegment = segments.Count > 0 && !segments[0].StartsWith('_') ? segments[0] : null;
        var rest = projectSegment is null ? segments : segments.Skip(1).ToList();
        var (kind, id, owner) = KindOf(rest, query);
        if (kind == ItemAddressKind.Page)
        {
            var isCode = projectSegment is not null && IsProject(projectSegment, project, projectId) && rest is [var git, _] && Is(git, "_git");
            return page with
            {
                Project = projectSegment,
                Code = isCode ? new CodeAddress(rest[1], query.GetValueOrDefault("path"), query.GetValueOrDefault("version")) : null,
            };
        }

        // Without a project: a work item's id is unique in the organisation (documented), so it is this project's; a pull
        // request's short form "_git/{repository}" names the project of the same name (assumed); a run, commit or pipeline
        // needs one.
        var named = projectSegment ?? kind switch
        {
            ItemAddressKind.PullRequest or ItemAddressKind.Commit => owner,
            _ => null,
        };
        var mine = (projectSegment is null && kind == ItemAddressKind.WorkItem) || (named is not null && IsProject(named, project, projectId));
        return new ItemAddress(uri, mine ? ItemAddressScope.ThisProject : ItemAddressScope.OtherProject, kind, id, named)
        {
            File = kind == ItemAddressKind.PullRequest && query.TryGetValue("path", out var file) && file.Length > 0 ? file : null,
            FilesSection = kind == ItemAddressKind.PullRequest && query.TryGetValue("_a", out var section) && Is(section, "files"),
        };
    }

    /// <inheritdoc cref="Parse(ActiveConnection, Uri?)"/>
    public static (ItemAddress Address, ActiveConnection Of)? Parse(ActiveConnection own, string? text) => Parse(own, AddressOf(text));

    /// <summary>
    /// The address and the connection its item is read with: <paramref name="own"/>'s (where the link was met), or that of
    /// another project the app works with, named by the address with its name or id. For any other project
    /// <see cref="ItemAddress.IsOpenableItem"/> is false and the connection is <paramref name="own"/>. Null when it is no address.
    /// </summary>
    public static (ItemAddress Address, ActiveConnection Of)? Parse(ActiveConnection own, Uri? uri)
    {
        ArgumentNullException.ThrowIfNull(own);
        if (Parse(own.Organization, own.Project, own.ProjectId, uri) is not { } address)
        {
            return null;
        }

        if (address is { Scope: ItemAddressScope.OtherProject, Project: { } named }
            && own.Beside(named) is { } other
            && Parse(other.Organization, other.Project, other.ProjectId, uri) is { } inOther)
        {
            return (inOther, other);
        }

        return (address, own);
    }

    /// <summary>An id as Azure DevOps writes it: 1 to <see cref="MaxIdDigits"/> ASCII digits, above 0; else null.</summary>
    public static int? IdOf(string? text) =>
        text is { Length: > 0 and <= MaxIdDigits } && text.All(char.IsAsciiDigit)
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : null;

    // The kind, the id and the repository (for the project-less pull request form), from the segments after the project.
    private static (ItemAddressKind Kind, string? Id, string? Repository) KindOf(List<string> rest, Dictionary<string, string> query)
    {
        static string? Text(int? id) => id?.ToString(CultureInfo.InvariantCulture);

        if (rest is [var workitems, var edit, var id] && Is(workitems, "_workitems") && Is(edit, "edit") && IdOf(id) is { } workItem)
        {
            return (ItemAddressKind.WorkItem, Text(workItem), null);
        }

        // The old form "_workitems?_a=edit&id=123" (assumed).
        if (rest is [var old] && Is(old, "_workitems") && query.TryGetValue("id", out var oldId) && IdOf(oldId) is { } oldItem)
        {
            return (ItemAddressKind.WorkItem, Text(oldItem), null);
        }

        if (rest is [var git, var repository, var pullrequest, var prId] && Is(git, "_git") && Is(pullrequest, "pullrequest")
            && IdOf(prId) is { } pr)
        {
            return (ItemAddressKind.PullRequest, Text(pr), repository);
        }

        if (rest is [var git2, var repository2, var commit, var sha] && Is(git2, "_git") && Is(commit, "commit")
            && sha.Length is >= 7 and <= 40 && sha.All(char.IsAsciiHexDigit))
        {
            return (ItemAddressKind.Commit, sha.ToLowerInvariant(), repository2);
        }

        if (rest.Count > 0 && Is(rest[0], "_build"))
        {
            if (query.TryGetValue("buildId", out var build) && IdOf(build) is { } run
                && (rest.Count == 1 || (rest.Count == 2 && (Is(rest[1], "results") || Is(rest[1], "index")))))
            {
                return (ItemAddressKind.PipelineRun, Text(run), null);
            }

            if (query.TryGetValue("definitionId", out var definition) && IdOf(definition) is { } pipeline && rest.Count <= 2)
            {
                return (ItemAddressKind.Pipeline, Text(pipeline), null);
            }
        }

        // Boards, backlogs, sprints and queries open a work item with "?workitem={id}" (assumed).
        if (rest.Count > 0 && query.TryGetValue("workitem", out var shown) && IdOf(shown) is { } boardItem)
        {
            return (ItemAddressKind.WorkItem, Text(boardItem), null);
        }

        return (ItemAddressKind.Page, null, null);
    }

    // The query's parameters, unescaped, names without case; the first of a repeated name wins.
    private static Dictionary<string, string> QueryOf(Uri uri)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var name = Unescape(equals < 0 ? pair : pair[..equals]);
            var value = equals < 0 ? string.Empty : Unescape(pair[(equals + 1)..]);
            parameters.TryAdd(name, value);
        }

        return parameters;

        // "+" stays a plus: a file path may hold one, and Azure DevOps writes a space as %20.
        static string Unescape(string text) => Uri.UnescapeDataString(text);
    }

    private static bool IsProject(string segment, string project, Guid projectId) =>
        string.Equals(segment, project, StringComparison.OrdinalIgnoreCase)
        || (Guid.TryParse(segment, out var id) && id == projectId && id != Guid.Empty);

    private static bool Is(string segment, string name) => string.Equals(segment, name, StringComparison.OrdinalIgnoreCase);
}
