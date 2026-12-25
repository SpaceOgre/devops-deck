using System.Buffers;
using System.Globalization;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Whether the address an upload was answered with may be written into a text: the organisation's own
/// (<see cref="AdoOrganization.Owns"/>, not widened) and of exactly the form the REST reference gives, for the file that was
/// sent. An answer is data from outside: anything else is refused, so no text ever names another host or another file.
/// </summary>
public static class AttachmentAddress
{
    // What ends an address in Markdown, or could: none of it is in an address the service writes.
    private static readonly SearchValues<char> _endsAnAddress = SearchValues.Create("()<>[]\\\"' ");

    /// <summary>
    /// The address of a work item's file, <c>[{project}/]_apis/wit/attachments/{id}?fileName={name}</c> (the query may be
    /// missing), or null when <paramref name="answered"/> is not one.
    /// </summary>
    public static Uri? OfWorkItem(AdoOrganization organization, string? answered, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return Own(organization, answered) is { } uri
            && ApiSegments(organization, uri) is ["_apis", "wit", "attachments", var id]
            && Guid.TryParseExact(id, "D", out _)
            && (uri.Query.Length == 0 || IsFileName(uri.Query, fileName))
                ? uri
                : null;
    }

    /// <summary>
    /// The address of a pull request's file, <c>[{project}/]_apis/git/repositories/{id}/pullRequests/{id}/attachments/{name}</c>
    /// without a query, of the same repository and pull request, or null when <paramref name="answered"/> is not one.
    /// </summary>
    public static Uri? OfPullRequest(AdoOrganization organization, string? answered, Guid repositoryId, int pullRequestId, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return Own(organization, answered) is { Query.Length: 0 } uri
            && ApiSegments(organization, uri) is ["_apis", "git", "repositories", var repository, var pullRequests, var number, "attachments", var name]
            && Guid.TryParse(repository, out var id) && id == repositoryId
            && string.Equals(pullRequests, "pullRequests", StringComparison.OrdinalIgnoreCase)
            && string.Equals(number, pullRequestId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            && string.Equals(Uri.UnescapeDataString(name), fileName, StringComparison.Ordinal)
                ? uri
                : null;
    }

    /// <summary>
    /// The path of a wiki's file, <c>[{folder}]/.attachments/{name}</c>, as a page names it: in the wiki's own repository, so it names
    /// no host. Null when <paramref name="answered"/> is not exactly that, for the file that was sent.
    /// </summary>
    /// <param name="answered">What the answer says.</param>
    /// <param name="mappedPath">The folder of the repository the wiki is in: <c>/</c>, or <c>/docs</c>.</param>
    /// <param name="fileName">The file that was sent.</param>
    public static string? OfWiki(string? answered, string mappedPath, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(mappedPath);
        var path = $"/.attachments/{fileName}";
        var inFolder = mappedPath.Trim('/') is { Length: > 0 } folder ? $"/{folder}{path}" : path;
        return answered is not null && (answered == path || answered == inFolder) && answered.AsSpan().IndexOfAny(_endsAnAddress) < 0 ? answered : null;
    }

    // As .NET writes it, whatever was escaped in the answer and how (ä, %c3%a4 and %C3%A4 are one address), and with nothing
    // that ends an address in Markdown. An answer that says another address before it is written so (x/.., a port) is refused.
    private static Uri? Own(AdoOrganization organization, string? answered)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (!Uri.TryCreate(answered, UriKind.Absolute, out var uri)
            || !organization.Owns(uri)
            || uri.Fragment.Length > 0
            || !string.Equals(Uri.UnescapeDataString(answered), Uri.UnescapeDataString(uri.AbsoluteUri), StringComparison.Ordinal))
        {
            return null;
        }

        // A project's name can have these three, and an address may name them escaped.
        var written = uri.AbsoluteUri.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal).Replace("'", "%27", StringComparison.Ordinal);
        return written.AsSpan().IndexOfAny(_endsAnAddress) < 0 ? new Uri(written) : null;
    }

    // The segments from "_apis" on: a project (its name or id) may stand before it, nothing else.
    private static string[] ApiSegments(AdoOrganization organization, Uri uri)
    {
        var segments = uri.AbsolutePath[organization.BaseUri.AbsolutePath.Length..].Split('/');
        return segments is [not "_apis", "_apis", ..] ? segments[1..] : segments;
    }

    private static bool IsFileName(string query, string fileName)
    {
        const string start = "?fileName=";
        return query.StartsWith(start, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Uri.UnescapeDataString(query[start.Length..]), fileName, StringComparison.Ordinal);
    }
}
