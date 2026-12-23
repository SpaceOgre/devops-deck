using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// One refresh of the Releases page's data (<see cref="ReleaseLists"/>): the team's iterations, the versioned repository's
/// version tags, and the dates of the newest of them. Nothing is read for a connection without <c>versioning</c>.
/// <list type="number">
/// <item>The iterations (<see cref="TeamReads"/>, shared with the work item lists): 1, or none while they were read in the last minutes.</item>
/// <item>The repository's id, for artifact URIs: <see cref="ProjectRepositories"/>, 1, only when the previous value does not hold it.</item>
/// <item>The tags (Refs - List, <c>filter=tags/{the pattern's literal prefix}</c>, peeled): 1 per 1000 tags, at most 2.</item>
/// <item>Dates, for the newest <see cref="MaxDatedTags"/> versions not dated in the previous value (kept by the tag's object
/// id): Annotated Tags - Get for each annotated one, and one commits batch for the lightweight ones (100 per call), at
/// most <see cref="RequestGate.PerRefresh"/> at a time.</item>
/// </list>
/// So a refresh is 1 or 2 requests once the dates are read; the first is 3 plus the new tags' dates.
/// </summary>
public static class LoadVersionTags
{
    /// <summary>How many of the newest versions get a date (what the freeze windows and the contents windows need).</summary>
    public const int MaxDatedTags = 30;

    /// <summary>The source's key: <c>git/version-tags/{projectId}/{repository}</c>.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var repository = connection.Profile.Versioning?.Repository ?? string.Empty;
        return $"git/version-tags/{connection.ProjectId:N}/{repository.ToLowerInvariant()}";
    }

    /// <param name="connection">The connection.</param>
    /// <param name="previous">The last value read (or cached): its dates and repository id are kept; null for none.</param>
    /// <param name="cancellationToken">Stops the refresh.</param>
    /// <param name="team">The connection's shared team reads; null reads the iterations here.</param>
    /// <param name="repositories">The project's shared repositories; null reads them here.</param>
    public static async Task<ReleaseData> RunAsync(
        ActiveConnection connection,
        ReleaseData? previous,
        CancellationToken cancellationToken,
        TeamReads? team = null,
        ProjectRepositories? repositories = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.Profile.Versioning is not { } versioning)
        {
            return ReleaseData.None;
        }

        var kept = previous is { IsCurrent: true } ? previous : null;
        var sprints = await (team?.SprintsAsync(cancellationToken) ?? LoadSprints.RunAsync(connection, cancellationToken));
        var repositoryId = kept?.RepositoryId ?? await FindRepositoryAsync(connection, repositories, versioning.Repository, cancellationToken);

        var refs = await connection.Git.ListTagsAsync(
            connection.Project,
            versioning.Repository,
            VersionNames.LiteralPrefix(versioning.Tag),
            cancellationToken: cancellationToken);
        var tags = new List<VersionTag>(refs.Count);
        foreach (var gitRef in refs)
        {
            if (VersionNames.TryParseTag(versioning.Tag, gitRef.Name) is not { } version
                || !GitClient.IsObjectId(gitRef.ObjectId)
                || !GitClient.IsObjectId(gitRef.CommitId))
            {
                continue;
            }

            var name = GitRefs.Tag(gitRef.Name!);
            tags.Add(new VersionTag(
                name,
                version,
                gitRef.ObjectId!.ToLowerInvariant(),
                gitRef.CommitId!.ToLowerInvariant(),
                !string.IsNullOrEmpty(gitRef.PeeledObjectId),
                null));
        }

        var dated = await DateAsync(connection, versioning.Repository, tags, kept, cancellationToken);
        return new ReleaseData(sprints, VersionRules.NewestFirst(dated), repositoryId, refs.Count >= GitClient.MaxTags, ReleaseData.CurrentVersion);
    }

    private static async Task<Guid?> FindRepositoryAsync(
        ActiveConnection connection, ProjectRepositories? shared, string repository, CancellationToken cancellationToken)
    {
        var repositories = await (shared?.GetAsync(cancellationToken) ?? connection.Git.ListRepositoriesAsync(connection.Project, cancellationToken));
        return repositories.FirstOrDefault(r =>
            string.Equals(r.Name, repository, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.Id.ToString(), repository, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    // Dates kept by object id; the newest tags without one are read: annotated ones one by one, lightweight ones in a batch.
    private static async Task<IReadOnlyList<VersionTag>> DateAsync(
        ActiveConnection connection,
        string repository,
        List<VersionTag> tags,
        ReleaseData? kept,
        CancellationToken cancellationToken)
    {
        var known = (kept?.Tags ?? [])
            .Where(t => t.Date is not null)
            .GroupBy(t => t.ObjectId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Date, StringComparer.Ordinal);
        var result = tags.Select(t => known.TryGetValue(t.ObjectId, out var date) ? t with { Date = date } : t).ToList();
        var toDate = result.OrderByDescending(t => t.Version).Take(MaxDatedTags).Where(t => t.Date is null).ToList();
        if (toDate.Count == 0)
        {
            return result;
        }

        var dates = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
        var lightweight = toDate.Where(t => !t.IsAnnotated).Select(t => t.CommitId).Distinct(StringComparer.Ordinal).ToList();
        if (lightweight.Count > 0)
        {
            var commits = await connection.Git.GetCommitsAsync(connection.Project, repository, lightweight, cancellationToken);
            foreach (var commit in commits.Where(c => GitClient.IsObjectId(c.CommitId)))
            {
                dates[commit.CommitId!.ToLowerInvariant()] = commit.Committer?.Date ?? commit.Author?.Date;
            }
        }

        using var gate = new RequestGate(RequestGate.PerRefresh);
        var annotated = await Task.WhenAll(toDate.Where(t => t.IsAnnotated).Select(t => gate.RunAsync(
            async ct => (t.ObjectId, Date: await AnnotatedDateAsync(connection, repository, t.ObjectId, ct)),
            cancellationToken)));

        var byObject = annotated.ToDictionary(a => a.ObjectId, a => a.Date, StringComparer.Ordinal);
        return [.. result.Select(t => t.Date is not null
            ? t
            : t.IsAnnotated
                ? t with { Date = byObject.GetValueOrDefault(t.ObjectId) }
                : t with { Date = dates.GetValueOrDefault(t.CommitId) })];
    }

    // A tag object that is gone (404) leaves the tag without a date; any other failure fails the refresh.
    private static async Task<DateTimeOffset?> AnnotatedDateAsync(ActiveConnection connection, string repository, string objectId, CancellationToken cancellationToken)
    {
        try
        {
            var tag = await connection.Git.GetAnnotatedTagAsync(connection.Project, repository, objectId, cancellationToken);
            return tag.TaggedBy?.Date;
        }
        catch (AdoApiException e) when (e.Kind == AdoErrorKind.NotFound)
        {
            return null;
        }
    }
}
