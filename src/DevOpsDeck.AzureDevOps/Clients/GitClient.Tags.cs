using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

// Creating a tag, and the commits of a branch to choose one from. There is no call that moves or deletes a ref, on purpose.
public sealed partial class GitClient
{
    /// <summary>The id of "no object": what a ref that does not exist is at. The only old id this client ever sends.</summary>
    public const string NoObject = "0000000000000000000000000000000000000000";

    /// <summary>The fewest characters of a commit's id that are looked up.</summary>
    public const int ShortestCommitId = 7;

    /// <summary>
    /// Creates a lightweight tag (Refs - Update Refs, <c>POST {project}/_apis/git/repositories/{repository}/refs</c> with one
    /// entry whose old id is <see cref="NoObject"/>). The answer is 200 also for a refusal: read
    /// <see cref="GitRefUpdateResult.Success"/>. Sent once: it may start pipelines, so a 503 is not sent again. An answer
    /// without the tag is an <see cref="AdoApiException"/> whose <see cref="AdoApiException.WriteMayHaveArrived"/> is true.
    /// </summary>
    public async Task<GitRefUpdateResult> CreateTagAsync(
        string project, string repository, string name, string commitId, CancellationToken cancellationToken = default)
    {
        var body = TagBody(name, commitId);
        var results = (await _http.PostOnceAsync(
            RefsPath(project, repository),
            body,
            AdoJsonContext.Default.IReadOnlyListGitRefUpdate,
            AdoJsonContext.Default.AdoListGitRefUpdateResult,
            cancellationToken).ConfigureAwait(false)).Value ?? [];
        return results is [{ Success: not null } only]
            ? only
            : throw new AdoApiException(
                AdoErrorKind.Unexpected,
                "Azure DevOps accepted the request, but its answer does not say what became of the tag.",
                System.Net.HttpStatusCode.OK,
                $"POST {RefsPath(project, repository)}");
    }

    /// <summary>The body <see cref="CreateTagAsync"/> sends: one new ref, never one that exists.</summary>
    public static IReadOnlyList<GitRefUpdate> TagBody(string name, string commitId) =>
        [new(GitRefs.TagsPrefix + TagName(name), NoObject, Commit(commitId))];

    /// <summary>
    /// Creates a tag with a message (Annotated Tags - Create,
    /// <c>POST {project}/_apis/git/repositories/{repository}/annotatedtags</c>). Learn lists the scope <c>vso.code_manage</c>
    /// for it, more than <see cref="CreateTagAsync"/> needs. Sent once.
    /// </summary>
    public Task<GitAnnotatedTag> CreateAnnotatedTagAsync(
        string project, string repository, string name, string commitId, string message, CancellationToken cancellationToken = default) =>
        _http.PostOnceAsync(
            AnnotatedTagsPath(project, repository),
            AnnotatedTagBody(name, commitId, message),
            AdoJsonContext.Default.GitAnnotatedTagCreate,
            AdoJsonContext.Default.GitAnnotatedTag,
            cancellationToken);

    /// <summary>The body <see cref="CreateAnnotatedTagAsync"/> sends.</summary>
    public static GitAnnotatedTagCreate AnnotatedTagBody(string name, string commitId, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new(TagName(name), new GitObjectId(Commit(commitId)), message);
    }

    /// <summary>The path refs are read from and created at.</summary>
    public static string RefsPath(string project, string repository) => $"{RepositoryPath(project, repository)}/refs";

    /// <summary>The path tags with a message are created at.</summary>
    public static string AnnotatedTagsPath(string project, string repository) => $"{RepositoryPath(project, repository)}/annotatedtags";

    /// <summary>
    /// One page of the history that ends at <paramref name="tip"/>, newest first (Commits - Get Commits,
    /// <c>GET {project}/_apis/git/repositories/{repository}/commits?searchCriteria.itemVersion.version={tip}&amp;searchCriteria.itemVersion.versionType=commit&amp;searchCriteria.$skip={skip}&amp;searchCriteria.$top={top}</c>).
    /// From a commit and not a branch's name, so the pages belong together also when the branch moves meanwhile.
    /// </summary>
    public Task<IReadOnlyList<GitCommitRef>> ListCommitsAsync(
        string project, string repository, string tip, int skip, int top, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, 1);
        return _http.GetListAsync(
            $"{RepositoryPath(project, repository)}/commits",
            AdoJsonContext.Default.AdoListGitCommitRef,
            new AdoQuery
            {
                { "searchCriteria.itemVersion.version", Commit(tip) },
                { "searchCriteria.itemVersion.versionType", "commit" },
                { "searchCriteria.$skip", Id(skip) },
                { "searchCriteria.$top", Id(top) },
            },
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The commit whose id is, or starts with, <paramref name="id"/> (Commits - Get,
    /// <c>GET {project}/_apis/git/repositories/{repository}/commits/{id}</c>); null when there is none, or when the answer is
    /// another commit. A shortened id is not documented (see "Quirks found").
    /// </summary>
    public async Task<GitCommitRef?> FindCommitAsync(string project, string repository, string id, CancellationToken cancellationToken = default)
    {
        if (!IsCommitIdStart(id))
        {
            throw new ArgumentException("A commit is looked up by 7 to 40 hex digits.", nameof(id));
        }

        try
        {
            var found = await _http.GetAsync(
                $"{RepositoryPath(project, repository)}/commits/{id.ToLowerInvariant()}",
                AdoJsonContext.Default.GitCommitRef,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return IsObjectId(found.CommitId) && found.CommitId!.StartsWith(id, StringComparison.OrdinalIgnoreCase) ? found : null;
        }
        catch (AdoApiException ex) when (ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="value"/> can be the start of a commit's id, or all of it: 7 to 40 hex digits.</summary>
    public static bool IsCommitIdStart(string? value) =>
        value is { Length: >= ShortestCommitId and <= 40 } && value.All(char.IsAsciiHexDigit);

    private static string TagName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.StartsWith("refs/", StringComparison.OrdinalIgnoreCase)
            ? throw new ArgumentException("A tag is named without refs/tags/.", nameof(name))
            : name;
    }

    private static string Commit(string commitId) =>
        IsObjectId(commitId) && commitId != NoObject
            ? commitId.ToLowerInvariant()
            : throw new ArgumentException("A commit is named by its 40 hex digit SHA-1.", nameof(commitId));
}
