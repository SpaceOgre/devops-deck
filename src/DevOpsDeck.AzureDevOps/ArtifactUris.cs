using System.Globalization;

namespace DevOpsDeck.AzureDevOps;

/// <summary>What a git artifact URI names.</summary>
public enum GitArtifactKind
{
    /// <summary>A commit: <c>vstfs:///Git/Commit/…</c>.</summary>
    Commit,

    /// <summary>A pull request: <c>vstfs:///Git/PullRequestId/…</c>.</summary>
    PullRequest,
}

/// <summary>A commit or a pull request read from an artifact URI.</summary>
/// <param name="Kind">A commit or a pull request.</param>
/// <param name="ProjectId">The project's id.</param>
/// <param name="RepositoryId">The repository's id.</param>
/// <param name="CommitId">For a commit: its SHA-1, lower case.</param>
/// <param name="PullRequestId">For a pull request: its id.</param>
public sealed record GitArtifact(GitArtifactKind Kind, Guid ProjectId, Guid RepositoryId, string? CommitId, int? PullRequestId);

/// <summary>
/// The artifact URIs that link work items to commits and pull requests, both ways: built for Artifact Uri Query (which
/// work items a commit or pull request has) and read from a work item's <c>ArtifactLink</c> relations (which pull requests
/// and commits a work item has).
/// </summary>
/// <remarks>
/// Forms: <c>vstfs:///Git/Commit/{projectId}%2F{repositoryId}%2F{commitId}</c> (Artifact Uri Query's sample) and
/// <c>vstfs:///Git/PullRequestId/{projectId}%2F{repositoryId}%2F{pullRequestId}</c> (see "Quirks found";
/// Learn's <c>GitPullRequest.artifactId</c> writes the separators as plain <c>/</c>). Both are built with
/// <c>%2F</c> and read with either separator. Ids are GUIDs: a URI naming a project or repository by name is not read
/// (assumed: Azure DevOps writes ids).
/// </remarks>
public static class ArtifactUris
{
    private const string CommitPrefix = "vstfs:///Git/Commit/";
    private const string PullRequestPrefix = "vstfs:///Git/PullRequestId/";
    private const string Separator = "%2F";

    /// <summary>The artifact URI of a commit.</summary>
    public static string Commit(Guid projectId, Guid repositoryId, string commitId)
    {
        if (!GitClient.IsObjectId(commitId))
        {
            throw new ArgumentException("A commit is named by its 40 hex digit SHA-1.", nameof(commitId));
        }

        return CommitPrefix + Ids(projectId, repositoryId) + commitId.ToLowerInvariant();
    }

    /// <summary>The artifact URI of a pull request.</summary>
    public static string PullRequest(Guid projectId, Guid repositoryId, int pullRequestId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pullRequestId, 1);
        return PullRequestPrefix + Ids(projectId, repositoryId) + pullRequestId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads a commit or pull request artifact URI (a relation's <c>url</c>); false for anything else: another kind of
    /// artifact, a web address, ids that are not GUIDs, a commit id that is not 40 hex digits, an id that is not a
    /// positive number, or more or fewer than three parts.
    /// </summary>
    public static bool TryParse(string? uri, out GitArtifact? artifact)
    {
        artifact = null;
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        GitArtifactKind kind;
        string rest;
        if (uri.StartsWith(CommitPrefix, StringComparison.OrdinalIgnoreCase))
        {
            kind = GitArtifactKind.Commit;
            rest = uri[CommitPrefix.Length..];
        }
        else if (uri.StartsWith(PullRequestPrefix, StringComparison.OrdinalIgnoreCase))
        {
            kind = GitArtifactKind.PullRequest;
            rest = uri[PullRequestPrefix.Length..];
        }
        else
        {
            return false;
        }

        var parts = rest.Replace(Separator, "/", StringComparison.OrdinalIgnoreCase).Split('/');
        if (parts.Length != 3
            || !Guid.TryParseExact(parts[0], "D", out var projectId)
            || !Guid.TryParseExact(parts[1], "D", out var repositoryId))
        {
            return false;
        }

        if (kind == GitArtifactKind.Commit)
        {
            if (!GitClient.IsObjectId(parts[2]))
            {
                return false;
            }

            artifact = new(kind, projectId, repositoryId, parts[2].ToLowerInvariant(), null);
            return true;
        }

        if (parts[2].Length is 0 or > 9
            || !parts[2].All(char.IsAsciiDigit)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id < 1)
        {
            return false;
        }

        artifact = new(kind, projectId, repositoryId, null, id);
        return true;
    }

    private static string Ids(Guid projectId, Guid repositoryId) =>
        projectId.ToString("D") + Separator + repositoryId.ToString("D") + Separator;
}
