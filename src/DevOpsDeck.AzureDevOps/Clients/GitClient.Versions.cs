using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

// Versions and their contents, for the Deployments and Releases pages: tags, branches, commits, and whether one commit holds another.
public sealed partial class GitClient
{
    /// <summary>The most refs Refs - List gives in one page ("cannot be bigger than 1000").</summary>
    public const int RefsPageSize = 1000;

    /// <summary>The most tags <see cref="ListTagsAsync"/> reads unless told otherwise: two pages.</summary>
    public const int MaxTags = 2000;

    /// <summary>The most ids sent in one Get Commits Batch by ids (not documented; one page of the default size).</summary>
    public const int CommitIdsBatchSize = 100;

    /// <summary>The most commits <see cref="GetCommitRangeAsync"/> reads unless told otherwise.</summary>
    public const int MaxRangeCommits = 1000;

    /// <summary>The most a range read asks for: Get Commits Batch's <c>$top</c> "cannot exceed 50,000".</summary>
    public const int MaxCommitsTop = 50_000;

    /// <summary>
    /// The repository's tags, peeled (Refs - List, <c>GET {project}/_apis/git/repositories/{repository}/refs?filter=tags/{prefix}&amp;peelTags=true&amp;$top=1000</c>),
    /// in the endpoint's order, following the continuation token page by page until <paramref name="max"/> are read (so
    /// exactly <paramref name="max"/> back means there may be more). Each tag's <see cref="GitRef.CommitId"/> is its
    /// commit. <paramref name="namePrefix"/> narrows the filter (<c>v</c> reads <c>refs/tags/v…</c>). For the version
    /// tags. <paramref name="repository"/> is the repository's name or id.
    /// </summary>
    public async Task<IReadOnlyList<GitRef>> ListTagsAsync(
        string project,
        string repository,
        string? namePrefix = null,
        int max = MaxTags,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        return await _http.GetPagedListAsync(
            $"{RepositoryPath(project, repository)}/refs",
            AdoJsonContext.Default.AdoListGitRef,
            TagsQuery(namePrefix, Math.Min(max, RefsPageSize)),
            max,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The query <see cref="ListTagsAsync"/> sends.</summary>
    public static AdoQuery TagsQuery(string? namePrefix, int top) => new()
    {
        { "filter", "tags/" + (namePrefix ?? string.Empty) },
        { "peelTags", "true" },
        { "$top", Id(top) },
    };

    /// <summary>
    /// The repository's branches whose name starts with <paramref name="namePrefix"/> (Refs - List,
    /// <c>GET {project}/_apis/git/repositories/{repository}/refs?filter=heads/{prefix}&amp;$top=1000</c>), in the endpoint's
    /// order: one page, so <see cref="RefsPageSize"/> back means there may be more. Each one's <see cref="GitRef.CommitId"/>
    /// is its latest commit. The prefix is plain text: escaped as one query value, never a pattern.
    /// </summary>
    public async Task<IReadOnlyList<GitRef>> ListBranchesAsync(
        string project,
        string repository,
        string? namePrefix = null,
        CancellationToken cancellationToken = default) =>
        (await _http.GetAsync(
            $"{RepositoryPath(project, repository)}/refs",
            AdoJsonContext.Default.AdoListGitRef,
            BranchesQuery(namePrefix),
            cancellationToken: cancellationToken).ConfigureAwait(false)).Value ?? [];

    /// <summary>The query <see cref="ListBranchesAsync"/> sends.</summary>
    public static AdoQuery BranchesQuery(string? namePrefix) => new()
    {
        { "filter", "heads/" + (namePrefix ?? string.Empty) },
        { "$top", Id(RefsPageSize) },
    };

    /// <summary>
    /// The branch named exactly <paramref name="name"/> (case counts) as it is now, or null when there is none. The filter
    /// matches every branch that starts so, so the answer is searched for the one; when it holds a full page without it, it
    /// cannot be told (<see cref="AdoApiException"/>, nothing is guessed).
    /// </summary>
    public async Task<GitRef?> GetBranchAsync(string project, string repository, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var found = await ListBranchesAsync(project, repository, name, cancellationToken).ConfigureAwait(false);
        return found.FirstOrDefault(r => string.Equals(r.Name, GitRefs.HeadsPrefix + name, StringComparison.Ordinal))
            ?? (found.Count < RefsPageSize
                ? null
                : throw new AdoApiException(
                    AdoErrorKind.Unexpected,
                    "Too many branches start with that name to tell whether it is one of them.",
                    requestPath: $"{RepositoryPath(project, repository)}/refs"));
    }

    /// <summary>
    /// One annotated tag by its tag object's id (Annotated Tags - Get,
    /// <c>GET {project}/_apis/git/repositories/{repository}/annotatedtags/{objectId}</c>): its tagged commit and its own date.
    /// </summary>
    public Task<GitAnnotatedTag> GetAnnotatedTagAsync(string project, string repository, string objectId, CancellationToken cancellationToken = default)
    {
        if (!IsObjectId(objectId))
        {
            throw new ArgumentException("A tag object is named by its 40 hex digit SHA-1.", nameof(objectId));
        }

        return _http.GetAsync(
            $"{RepositoryPath(project, repository)}/annotatedtags/{objectId.ToLowerInvariant()}",
            AdoJsonContext.Default.GitAnnotatedTag,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The commits with the given ids (Commits - Get Commits Batch,
    /// <c>POST {project}/_apis/git/repositories/{repository}/commitsbatch?$top={n}</c> with <c>{ "ids": [...] }</c>), in calls
    /// of at most <see cref="CommitIdsBatchSize"/>: a lightweight tag's date is its commit's committer date. An empty list
    /// sends nothing.
    /// </summary>
    public async Task<IReadOnlyList<GitCommitRef>> GetCommitsAsync(
        string project,
        string repository,
        IReadOnlyCollection<string> commitIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commitIds);
        if (commitIds.Any(id => !IsObjectId(id)))
        {
            throw new ArgumentException("Commits are named by their 40 hex digit SHA-1.", nameof(commitIds));
        }

        var commits = new List<GitCommitRef>(commitIds.Count);
        foreach (var chunk in commitIds.Select(id => id.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Chunk(CommitIdsBatchSize))
        {
            var page = await _http.PostAsync(
                CommitsBatchPath(project, repository),
                CommitIdsBody(chunk),
                AdoJsonContext.Default.GitQueryCommitsCriteria,
                AdoJsonContext.Default.AdoListGitCommitRef,
                new AdoQuery { { "$top", Id(chunk.Length) } },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            commits.AddRange(page.Value ?? []);
        }

        return commits;
    }

    /// <summary>
    /// The commits <paramref name="newer"/> has and <paramref name="older"/> has not (Commits - Get Commits Batch with
    /// <c>{ "itemVersion": older, "compareVersion": newer }</c>, <c>?$top={max + 1}</c>): what is in a version since the
    /// one before it. One request: one more than <paramref name="max"/> is asked for, so
    /// <see cref="GitCommitRange.MayHaveMore"/> says whether the range was cut. Which end is which is
    /// not documented (see "Quirks found").
    /// </summary>
    public async Task<GitCommitRange> GetCommitRangeAsync(
        string project,
        string repository,
        GitVersionDescriptor older,
        GitVersionDescriptor newer,
        int max = MaxRangeCommits,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(max, MaxCommitsTop - 1);
        var page = await _http.PostAsync(
            CommitsBatchPath(project, repository),
            CommitRangeBody(older, newer),
            AdoJsonContext.Default.GitQueryCommitsCriteria,
            AdoJsonContext.Default.AdoListGitCommitRef,
            new AdoQuery { { "$top", Id(max + 1) } },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var commits = page.Value ?? [];
        return new([.. commits.Take(max)], commits.Count > max);
    }

    /// <summary>
    /// The newest commit on <paramref name="branch"/> that changed the file at <paramref name="path"/> (Commits - Get Commits,
    /// <c>GET {project}/_apis/git/repositories/{repository}/commits?searchCriteria.itemPath=…&amp;searchCriteria.$top=1</c>);
    /// null when there is none.
    /// </summary>
    public async Task<GitCommitRef?> GetLastCommitAsync(
        string project,
        string repository,
        string path,
        string branch,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        var commits = await _http.GetListAsync(
            $"{RepositoryPath(project, repository)}/commits",
            AdoJsonContext.Default.AdoListGitCommitRef,
            new AdoQuery
            {
                { "searchCriteria.itemPath", path },
                { "searchCriteria.itemVersion.version", branch },
                { "searchCriteria.itemVersion.versionType", "branch" },
                { "searchCriteria.$top", "1" },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return commits.Count > 0 ? commits[0] : null;
    }

    /// <summary>The body of a commits batch by ids.</summary>
    public static GitQueryCommitsCriteria CommitIdsBody(IReadOnlyList<string> commitIds) => new(commitIds, null, null);

    /// <summary>The body of a commits batch for a range: <paramref name="older"/> as <c>itemVersion</c>, <paramref name="newer"/> as <c>compareVersion</c>.</summary>
    public static GitQueryCommitsCriteria CommitRangeBody(GitVersionDescriptor older, GitVersionDescriptor newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        return new(null, older, newer);
    }

    /// <summary>
    /// The closest common commit of <paramref name="baseCommit"/> and <paramref name="targetCommit"/> (Diffs - Get,
    /// <c>GET {project}/_apis/git/repositories/{repository}/diffs/commits?baseVersion=…&amp;baseVersionType=commit&amp;targetVersion=…&amp;targetVersionType=commit&amp;$top=1</c>):
    /// "the merge base". Only that is read; one change at most is asked for. <paramref name="targetCommit"/> holds
    /// <paramref name="baseCommit"/> when the answer is <paramref name="baseCommit"/> itself (the ancestry test of build
    /// steps 6 and 8; an inference, see "Quirks found"). Null when the answer names none.
    /// </summary>
    public async Task<string?> GetCommonCommitAsync(
        string project,
        string repository,
        string baseCommit,
        string targetCommit,
        CancellationToken cancellationToken = default)
    {
        var diffs = await _http.GetAsync(
            $"{RepositoryPath(project, repository)}/diffs/commits",
            AdoJsonContext.Default.GitCommitDiffs,
            CommonCommitQuery(baseCommit, targetCommit),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return IsObjectId(diffs.CommonCommit) ? diffs.CommonCommit!.ToLowerInvariant() : null;
    }

    /// <summary>The query <see cref="GetCommonCommitAsync"/> sends.</summary>
    public static AdoQuery CommonCommitQuery(string baseCommit, string targetCommit)
    {
        if (!IsObjectId(baseCommit) || !IsObjectId(targetCommit))
        {
            throw new ArgumentException("Both commits are named by their 40 hex digit SHA-1.");
        }

        return new()
        {
            { "baseVersion", baseCommit.ToLowerInvariant() },
            { "baseVersionType", "commit" },
            { "targetVersion", targetCommit.ToLowerInvariant() },
            { "targetVersionType", "commit" },
            { "$top", "1" },
        };
    }

    /// <summary>The path of a repository named by its name or id.</summary>
    public static string RepositoryPath(string project, string repository) =>
        $"{AdoPath.Segment(project)}/_apis/git/repositories/{AdoPath.Segment(repository)}";

    /// <summary>The path of the commits batch endpoint.</summary>
    public static string CommitsBatchPath(string project, string repository) =>
        $"{RepositoryPath(project, repository)}/commitsbatch";
}
