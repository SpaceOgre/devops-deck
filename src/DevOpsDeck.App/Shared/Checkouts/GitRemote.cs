namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// An Azure DevOps Git remote reduced to what identifies a repository: organisation, project (null in the
/// <c>{org}/_git/{repo}</c> form, where the repository is named like its project) and repository, unescaped. Azure DevOps
/// names ignore case. Only Microsoft's own hosts parse: <c>dev.azure.com</c>, <c>{org}.visualstudio.com</c> and the two
/// SSH hosts; a look-alike host gives null.
/// </summary>
public sealed record GitRemote(string Organisation, string? Project, string Repository)
{
    private const string VisualStudioSuffix = ".visualstudio.com";

    /// <summary>Whether this remote names the repository of the organisation and project.</summary>
    public bool Names(string organisation, string project, string repository) =>
        Same(Organisation, organisation)
        && Same(Repository, repository)
        && (Project is { } own ? Same(own, project) : Same(project, repository));

    public static GitRemote? TryParse(string? url)
    {
        url = url?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }

        // The scp form: [user@]host:v3/org/project/repo.
        if (!url.Contains("://", StringComparison.Ordinal))
        {
            var colon = url.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                return null;
            }

            var host = url[..colon];
            var at = host.LastIndexOf('@');
            return FromSsh(at >= 0 ? host[(at + 1)..] : host, url[(colon + 1)..]);
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return null;
        }

        if (uri.Scheme == "ssh")
        {
            return FromSsh(uri.Host, uri.AbsolutePath);
        }

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            return null;
        }

        var segments = Segments(uri.AbsolutePath);
        var git = Array.FindIndex(segments, s => Same(s, "_git"));
        if (git < 0 || git != segments.Length - 2)
        {
            return null;
        }

        string organisation;
        string[] before;
        if (Same(uri.Host, "dev.azure.com"))
        {
            if (git < 1)
            {
                return null;
            }

            organisation = segments[0];
            before = segments[1..git];
        }
        else if (uri.Host.EndsWith(VisualStudioSuffix, StringComparison.OrdinalIgnoreCase))
        {
            organisation = uri.Host[..^VisualStudioSuffix.Length];
            before = segments[..git];
            if (before.Length > 0 && Same(before[0], "DefaultCollection"))
            {
                before = before[1..];
            }
        }
        else
        {
            return null;
        }

        return before.Length > 1 || organisation.Contains('.', StringComparison.Ordinal)
            ? null
            : Make(organisation, before.Length == 1 ? before[0] : null, segments[git + 1]);
    }

    private static GitRemote? FromSsh(string host, string path)
    {
        if (!Same(host, "ssh.dev.azure.com") && !Same(host, "vs-ssh.visualstudio.com"))
        {
            return null;
        }

        var parts = Segments(path);
        return parts.Length == 4 && parts[0] == "v3" ? Make(parts[1], parts[2], parts[3]) : null;
    }

    private static string[] Segments(string path) => [.. path.Trim('/').Split('/').Select(Uri.UnescapeDataString)];

    private static GitRemote? Make(string organisation, string? project, string repository)
    {
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repository = repository[..^4];
        }

        return organisation.Length == 0 || repository.Length == 0 || project is { Length: 0 }
            ? null
            : new GitRemote(organisation, project, repository);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
