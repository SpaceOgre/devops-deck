using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace DevOpsDeck.AzureDevOps;

/// <summary>What a search looks through: one of the three resources of the Search API the app calls.</summary>
public enum AdoSearchKind
{
    /// <summary><c>workitemsearchresults</c>.</summary>
    WorkItems,

    /// <summary><c>codesearchresults</c>.</summary>
    Code,

    /// <summary><c>wikisearchresults</c>.</summary>
    Wiki,
}

/// <summary>
/// An Azure DevOps organisation, parsed from the URL a user pastes in either of its two forms:
/// <c>https://dev.azure.com/{name}</c> or <c>https://{name}.visualstudio.com</c>. A trailing project
/// (or <c>DefaultCollection</c>) segment, query string or fragment is accepted and dropped.
/// </summary>
public sealed partial class AdoOrganization
{
    /// <summary>
    /// The host of Microsoft's identity service, where profile pictures (Graph) and the names of people mentioned by id
    /// (Identities) are read: two of the three exceptions to the rule that the credential goes only to the organisation's own host.
    /// </summary>
    public const string IdentityServiceHost = "vssps.dev.azure.com";

    /// <summary>
    /// The <c>api-version</c> of the Graph avatar call. Microsoft Learn's 7.1 page names <c>7.1</c>; earlier versions
    /// were preview only, and Azure DevOps accepts the preview form for a released resource too. Pictures load with this
    /// version against Azure DevOps (dev.azure.com form); <c>7.1</c> itself was not tried.
    /// </summary>
    public const string GraphAvatarApiVersion = "7.1-preview.1";

    /// <summary>
    /// The picture size asked for. The REST page lists <c>small</c>, <c>medium</c> and <c>large</c> without sizes; the
    /// extension API's <c>AvatarSize</c> documents them as 34, 44 and 220 px square. The largest avatar is 28 px, 56 px
    /// on a 2x screen, which only <c>large</c> covers without enlarging (the app decodes it down to 56 px).
    /// </summary>
    public const string GraphAvatarSize = "large";

    /// <summary>The whole query of a Graph avatar address, as the app builds it and nothing else.</summary>
    public const string GraphAvatarQuery = "?size=" + GraphAvatarSize + "&api-version=" + GraphAvatarApiVersion;

    /// <summary>The <c>api-version</c> of Identities - Read Identities, as its Microsoft Learn page (7.1) names it.</summary>
    public const string IdentitiesApiVersion = "7.1";

    /// <summary>
    /// The most ids in one Identities - Read Identities call. Microsoft Learn documents no limit; 50 keeps the address
    /// short (50 ids of 32 characters and commas is under 1,700) and is more people than a pull request mentions.
    /// </summary>
    public const int MaxIdentityIds = 50;

    /// <summary>
    /// The host of Microsoft's search service, where work items, code and wiki pages are searched: the third exception to
    /// the rule that the credential goes only to the organisation's own host.
    /// </summary>
    public const string SearchServiceHost = "almsearch.dev.azure.com";

    /// <summary>The <c>api-version</c> of the three search calls, as their Microsoft Learn pages (7.1) name it.</summary>
    public const string SearchApiVersion = "7.1";

    // The whole query of a search address.
    private const string SearchQuery = "?api-version=" + SearchApiVersion;

    // Everything after the ids in an identities address, as the app builds it and nothing else.
    private const string IdentitiesQueryTail = "&queryMembership=None&api-version=" + IdentitiesApiVersion;

    private const string DevAzureHost = "dev.azure.com";
    private const string VisualStudioSuffix = ".visualstudio.com";

    private AdoOrganization(string name, Uri baseUri)
    {
        Name = name;
        BaseUri = baseUri;
    }

    /// <summary>The organisation name, as written in the URL.</summary>
    public string Name { get; }

    /// <summary>
    /// The base address every API path is relative to, ending in a slash:
    /// <c>https://dev.azure.com/{name}/</c> or <c>https://{name}.visualstudio.com/</c>.
    /// </summary>
    public Uri BaseUri { get; }

    /// <summary>
    /// The host of <paramref name="uri"/>, compared as IDN; null when it has none. <see cref="Uri.TryCreate(string, UriKind, out Uri)"/>
    /// accepts hosts that <see cref="Uri.IdnHost"/> then throws at (one with U+200D in it), and addresses come from other people's texts.
    /// </summary>
    public static string? HostOf(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        try
        {
            return uri.IdnHost;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    /// <summary>Parses an organisation URL, throwing <see cref="FormatException"/> with a message fit for the user.</summary>
    public static AdoOrganization Parse(string url)
    {
        if (!TryParse(url, out var organization, out var error))
        {
            throw new FormatException(error);
        }

        return organization;
    }

    /// <summary>Parses an organisation URL; on failure <paramref name="error"/> says why, in words fit for the user.</summary>
    public static bool TryParse(
        string? url,
        [NotNullWhen(true)] out AdoOrganization? organization,
        [NotNullWhen(false)] out string? error)
    {
        organization = null;
        var text = url?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = "Enter your Azure DevOps organisation URL, for example https://dev.azure.com/your-org.";
            return false;
        }

        // People paste "dev.azure.com/org" without a scheme; accept it.
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            error = $"'{url!.Trim()}' is not a valid URL.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "The organisation URL must start with https://.";
            return false;
        }

        var host = HostOf(uri)?.ToLowerInvariant() ?? string.Empty;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        string name;
        Uri baseUri;
        if (host == DevAzureHost)
        {
            if (segments.Length == 0)
            {
                error = "Add your organisation name to the URL: https://dev.azure.com/your-org.";
                return false;
            }

            name = Uri.UnescapeDataString(segments[0]);
            baseUri = new Uri($"https://{DevAzureHost}/{name}/");
        }
        else if (host.EndsWith(VisualStudioSuffix, StringComparison.Ordinal)
            && host.Length > VisualStudioSuffix.Length
            && !host[..^VisualStudioSuffix.Length].Contains('.', StringComparison.Ordinal))
        {
            name = host[..^VisualStudioSuffix.Length];
            baseUri = new Uri($"https://{name}{VisualStudioSuffix}/");
        }
        else
        {
            error = "This is not an Azure DevOps organisation URL. Use https://dev.azure.com/your-org or https://your-org.visualstudio.com.";
            return false;
        }

        if (!OrganizationName().IsMatch(name))
        {
            error = $"'{name}' is not a valid organisation name: use letters, digits and hyphens, starting with a letter or digit.";
            return false;
        }

        organization = new AdoOrganization(name, baseUri);
        error = null;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="uri"/> belongs to this organisation, so it may be sent the organisation's credential:
    /// https on the default port, no user info, exactly the organisation's host (compared as IDN, without case), and
    /// a path under <see cref="BaseUri"/> (<c>/{name}/</c> on dev.azure.com, which every organisation shares; any path
    /// on <c>{name}.visualstudio.com</c>). A look-alike host (<c>dev.azure.com.example</c>,
    /// <c>evil-dev.azure.com</c>), another organisation on dev.azure.com, http, another port or a relative URI does
    /// not.
    /// </summary>
    public bool Owns(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || !string.Equals(HostOf(uri), BaseUri.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // AbsolutePath is normalised ("/org/a/../b" becomes "/org/b"), so dot segments cannot climb out of the base.
        return uri.AbsolutePath.StartsWith(BaseUri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The address of a person's profile picture through Microsoft's documented Graph "Avatars - Get"
    /// (<c>GET https://vssps.dev.azure.com/{organization}/_apis/graph/Subjects/{subjectDescriptor}/avatars</c>), built
    /// here from <see cref="Name"/> and the subject descriptor (<c>aad.…</c>, as Azure DevOps sends it in
    /// <c>descriptor</c>), never taken from a payload: the descriptor is escaped as one path segment (a <c>/</c>,
    /// <c>?</c>, <c>#</c>, <c>+</c> or <c>=</c> is escaped, a dot segment refused) and the query is always
    /// <see cref="GraphAvatarQuery"/>. For a <c>{name}.visualstudio.com</c> organisation it is the same
    /// <c>vssps.dev.azure.com/{name}</c> form. The result is always one <see cref="IsGraphAvatar"/> accepts. This is the
    /// one address off the organisation's own host that the credential is sent to; see docs/agents/people-notifications.md, "Avatars".
    /// </summary>
    public Uri GraphAvatarUri(string subjectDescriptor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectDescriptor);
        var descriptor = subjectDescriptor.Trim();
        if (descriptor.Trim('.').Length == 0)
        {
            throw new ArgumentException("A subject descriptor cannot be a dot segment.", nameof(subjectDescriptor));
        }

        return new Uri($"https://{IdentityServiceHost}/{Name}/_apis/graph/Subjects/{AdoPath.Segment(descriptor)}/avatars{GraphAvatarQuery}");
    }

    /// <summary>
    /// Whether <paramref name="uri"/> is exactly a Graph avatar address of this organisation, the only address off its
    /// own host that may be sent its credential: absolute, https, the exact host <see cref="IdentityServiceHost"/>
    /// (compared as IDN, without case) on the default port written by no one (no <c>:443</c>), no user info, no
    /// fragment, the path <c>/{Name}/_apis/graph/Subjects/{one segment}/avatars</c> with this organisation's name and
    /// nothing more or less, no dot segment (escaped or not), and the query <see cref="GraphAvatarQuery"/> exactly. The
    /// address must also be written as .NET writes it (<see cref="Uri.OriginalString"/> equals
    /// <see cref="Uri.AbsoluteUri"/>), so nothing was normalised away (<c>a/../b</c>, <c>%2e%2e</c>). It has nothing to
    /// do with <see cref="Owns"/>, which stays the rule for everything else and never accepts this host.
    /// </summary>
    public bool IsGraphAvatar(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || uri.Fragment.Length > 0
            || !string.Equals(HostOf(uri), IdentityServiceHost, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Query, GraphAvatarQuery, StringComparison.Ordinal)
            || !string.Equals(uri.OriginalString, uri.AbsoluteUri, StringComparison.Ordinal))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/');
        if (segments is not ["", var organization, "_apis", "graph", "Subjects", var descriptor, "avatars"]
            || !string.Equals(organization, Name, StringComparison.OrdinalIgnoreCase)
            || descriptor.Length == 0)
        {
            return false;
        }

        // Escaped dots ("%2e%2e") are dot segments too.
        return Uri.UnescapeDataString(descriptor).Trim().Trim('.').Length > 0;
    }

    /// <summary>
    /// The address of Microsoft's documented Identities - Read Identities for <paramref name="ids"/>
    /// (<c>GET https://vssps.dev.azure.com/{organization}/_apis/identities?identityIds={ids}&amp;queryMembership=None&amp;api-version=7.1</c>),
    /// built here from <see cref="Name"/> and the ids, never from a payload: each id is a <see cref="Guid"/> written by
    /// the app as 32 lower-case hex digits (the form of the page's "By Ids" sample), once each, in the order given, at
    /// most <see cref="MaxIdentityIds"/>, and none empty. The result is always one <see cref="IsIdentitiesRead"/> accepts.
    /// This is the second address off the organisation's own host that the credential is sent to; see
    /// docs/agents/platform.md, "Azure DevOps client".
    /// </summary>
    public Uri IdentitiesUri(IReadOnlyCollection<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count is 0 or > MaxIdentityIds || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
        {
            throw new ArgumentException($"Between 1 and {MaxIdentityIds} different ids, none empty.", nameof(ids));
        }

        var list = string.Join(',', ids.Select(id => id.ToString("N")));
        return new Uri($"https://{IdentityServiceHost}/{Name}/_apis/identities?identityIds={list}{IdentitiesQueryTail}");
    }

    /// <summary>
    /// Whether <paramref name="uri"/> is exactly an Identities - Read Identities address of this organisation as
    /// <see cref="IdentitiesUri"/> builds it, so it may be sent the organisation's credential: absolute, https, the exact
    /// host <see cref="IdentityServiceHost"/> (compared as IDN, without case) on the default port written by no one, no
    /// user info, no fragment, the path <c>/{Name}/_apis/identities</c> with this organisation's name and nothing more or
    /// less, and the query <c>?identityIds=</c>, then 1 to <see cref="MaxIdentityIds"/> different ids of 32 lower-case
    /// hex digits (not all zero) separated by commas, then <c>&amp;queryMembership=None&amp;api-version=7.1</c>, and
    /// nothing else. The address must also be written as .NET writes it (<see cref="Uri.OriginalString"/> equals
    /// <see cref="Uri.AbsoluteUri"/>), so nothing was normalised away. It has nothing to do with <see cref="Owns"/> or
    /// <see cref="IsGraphAvatar"/>, which keep their meaning.
    /// </summary>
    public bool IsIdentitiesRead(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || uri.Fragment.Length > 0
            || !string.Equals(HostOf(uri), IdentityServiceHost, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.OriginalString, uri.AbsoluteUri, StringComparison.Ordinal))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/');
        if (segments is not ["", var organization, "_apis", "identities"]
            || !string.Equals(organization, Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const string Head = "?identityIds=";
        var query = uri.Query;
        if (!query.StartsWith(Head, StringComparison.Ordinal) || !query.EndsWith(IdentitiesQueryTail, StringComparison.Ordinal))
        {
            return false;
        }

        var ids = query[Head.Length..^IdentitiesQueryTail.Length].Split(',');
        return ids.Length is > 0 and <= MaxIdentityIds
            && ids.All(IsIdentityId)
            && ids.Distinct(StringComparer.Ordinal).Count() == ids.Length;

        static bool IsIdentityId(string id) =>
            id.Length == 32
            && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f')
            && id.Any(c => c != '0');
    }

    /// <summary>
    /// The address of Microsoft's documented Search (Fetch Work Item, Code or Wiki Search Results, 7.1:
    /// <c>POST https://almsearch.dev.azure.com/{organization}/{project}/_apis/search/{resource}?api-version=7.1</c>), built
    /// here from <see cref="Name"/>, the connected project (one escaped segment) and <paramref name="kind"/>, never from a
    /// payload. For a <c>{name}.visualstudio.com</c> organisation it is the same <c>almsearch.dev.azure.com/{name}</c> form.
    /// The result is always one <see cref="IsSearch"/> accepts for that project. This is the third address off the
    /// organisation's own host that the credential is sent to; see docs/agents/platform.md, "Azure DevOps client".
    /// </summary>
    public Uri SearchUri(string project, AdoSearchKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        if (project.Trim().Trim('.').Length == 0)
        {
            throw new ArgumentException("A project name cannot be a dot segment.", nameof(project));
        }

        return new Uri($"https://{SearchServiceHost}/{Name}/{AdoPath.Segment(project)}/_apis/search/{SearchResource(kind)}{SearchQuery}");
    }

    /// <summary>
    /// Whether <paramref name="uri"/> is exactly a search address of this organisation and <paramref name="project"/>:
    /// absolute, https, the exact host <see cref="SearchServiceHost"/> (compared as IDN, without case) on the default port
    /// written by no one, no user info, no fragment, the path <c>/{Name}/{project}/_apis/search/{resource}</c> with this
    /// organisation's name, the project escaped as <see cref="AdoPath.Segment"/> escapes it and one of the three resources,
    /// and the query <c>?api-version=7.1</c> and nothing else. The address must also be written as .NET writes it
    /// (<see cref="Uri.OriginalString"/> equals <see cref="Uri.AbsoluteUri"/>). <see cref="Owns"/>,
    /// <see cref="IsGraphAvatar"/> and <see cref="IsIdentitiesRead"/> keep their meaning and never accept this host.
    /// </summary>
    public bool IsSearch(Uri uri, string project)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (string.IsNullOrWhiteSpace(project)
            || project.Trim().Trim('.').Length == 0
            || !uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length > 0
            || uri.Fragment.Length > 0
            || !string.Equals(HostOf(uri), SearchServiceHost, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Query, SearchQuery, StringComparison.Ordinal)
            || !string.Equals(uri.OriginalString, uri.AbsoluteUri, StringComparison.Ordinal))
        {
            return false;
        }

        return uri.AbsolutePath.Split('/') is ["", var organization, var segment, "_apis", "search", var resource]
            && string.Equals(organization, Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(segment, AdoPath.Segment(project), StringComparison.Ordinal)
            && resource is "workitemsearchresults" or "codesearchresults" or "wikisearchresults";
    }

    private static string SearchResource(AdoSearchKind kind) => kind switch
    {
        AdoSearchKind.WorkItems => "workitemsearchresults",
        AdoSearchKind.Code => "codesearchresults",
        AdoSearchKind.Wiki => "wikisearchresults",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <inheritdoc />
    public override string ToString() => BaseUri.AbsoluteUri;

    // Azure DevOps organisation names: 1 to 50 letters, digits or hyphens, not starting with a hyphen.
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,49}$", RegexOptions.CultureInvariant)]
    private static partial Regex OrganizationName();
}
