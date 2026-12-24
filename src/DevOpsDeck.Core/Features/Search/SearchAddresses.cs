using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Search;

/// <summary>
/// The web page of a found file, on the organisation's own host, built from the connection and the names in
/// the answer (each escaped as one path segment or query value), never from an address the answer carries.
/// </summary>
public static class SearchAddresses
{
    /// <summary>
    /// A file: <c>{organisation}/{project}/_git/{repository}?path=…&amp;version=GB{branch}</c>. Null when the answer does not
    /// name a Git repository and a path (the caller then links the search page).
    /// </summary>
    public static Uri? File(ActiveConnection connection, string repository, string? repositoryType, string path, string? branch)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(path);
        if (repository.Trim().Trim('.').Length == 0
            || path.Length == 0
            || (repositoryType is { Length: > 0 } && !string.Equals(repositoryType, "git", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var version = branch is { Length: > 0 }
            ? "&version=GB" + Uri.EscapeDataString(GitRefs.Branch(branch))
            : string.Empty;
        return new Uri($"{connection.ProjectUrl}_git/{AdoPath.Segment(repository)}?path={Uri.EscapeDataString(path)}{version}");
    }
}
