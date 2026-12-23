using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The web addresses of a pull request and its commits, as <see cref="OpenInBrowser"/> opens them. Builds text only.</summary>
public static class PullRequestAddress
{
    /// <summary>
    /// The pull request's web page: the repository's own web URL when Azure DevOps sent it, else built from the
    /// organisation, project and repository names.
    /// </summary>
    public static Uri Url(ActiveConnection connection, PullRequestSnapshot pr) => new($"{RepositoryPage(connection, pr)}/pullrequest/{pr.Id}");

    /// <summary>
    /// A commit's page in the pull request's repository, <c>{repository}/commit/{id}</c>: the web's own address form (as
    /// the pull request's), not a documented API. Null for an id that is not 40 hex digits.
    /// </summary>
    public static Uri? CommitUrl(ActiveConnection connection, PullRequestSnapshot pr, string commitId)
    {
        ArgumentNullException.ThrowIfNull(commitId);
        return GitClient.IsObjectId(commitId)
            ? new Uri($"{RepositoryPage(connection, pr)}/commit/{commitId.ToLowerInvariant()}")
            : null;
    }

    /// <summary>The pull request's commits page, <c>{pull request}?_a=commits</c> (the web's own form, as Files').</summary>
    public static Uri CommitsUrl(ActiveConnection connection, PullRequestSnapshot pr) => new($"{Url(connection, pr).AbsoluteUri}?_a=commits");

    // The repository's web page: its own web URL when Azure DevOps sent it, else built from the names; no trailing slash.
    private static string RepositoryPage(ActiveConnection connection, PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        return Uri.TryCreate(pr.RepositoryWebUrl, UriKind.Absolute, out var web) && web.Scheme == Uri.UriSchemeHttps
            ? web.AbsoluteUri.TrimEnd('/')
            : $"{connection.ProjectUrl}_git/{AdoPath.Segment(pr.Repository)}";
    }
}
