using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>A branch's newest commits and its runs, as read together.</summary>
/// <param name="Tip">The branch's newest commit's id; the commits are read from it, so pages stay together when it moves.</param>
/// <param name="Commits">Newest first.</param>
/// <param name="HasMore">Whether there may be older ones.</param>
/// <param name="Runs">The branch's runs, or null when they were not read.</param>
/// <param name="RunsProblem">Why they were not (a safe message), or null.</param>
public sealed record BranchCommits(string Tip, IReadOnlyList<TagCommit> Commits, bool HasMore, BranchRuns? Runs, string? RunsProblem);

/// <summary>A commit looked up by its id: the commit, or why it cannot be tagged on the branch.</summary>
public sealed record FoundCommit(TagCommit? Commit, string? Problem);

/// <summary>What creating a tag reads of one repository. It writes nothing.</summary>
/// <param name="connection">The connection of the repository's project.</param>
/// <param name="repository">The repository's name or id.</param>
/// <param name="repositoryId">Its id, which the runs are asked for by; null when it is not known.</param>
public sealed class TagReads(ActiveConnection connection, string repository, Guid? repositoryId)
{
    /// <summary>How many commits one page has.</summary>
    public const int PageSize = 50;

    public ActiveConnection Connection { get; } = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>The repository's name or id, as the requests name it.</summary>
    public string Repository { get; } = repository ?? throw new ArgumentNullException(nameof(repository));

    /// <summary>The branches' names and newest commits; one request, at most 1000 of them.</summary>
    public async Task<(IReadOnlyDictionary<string, string> Tips, bool IsAll)> BranchesAsync(CancellationToken cancellationToken)
    {
        var refs = await Connection.Git.ListBranchesAsync(Connection.Project, Repository, cancellationToken: cancellationToken);
        var tips = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var branch in refs)
        {
            if (branch.Name is { } name && GitClient.IsObjectId(branch.CommitId))
            {
                tips[GitRefs.Branch(name)] = branch.CommitId!.ToLowerInvariant();
            }
        }

        return (tips, refs.Count < GitClient.RefsPageSize);
    }

    /// <summary>The branch's newest commit now, or null when there is no such branch.</summary>
    public async Task<string?> TipAsync(string branch, CancellationToken cancellationToken) =>
        (await Connection.Git.GetBranchAsync(Connection.Project, Repository, branch, cancellationToken))?.CommitId?.ToLowerInvariant();

    /// <summary>The commits from <paramref name="tip"/> and the branch's runs: two requests. Runs that cannot be read never hide the commits.</summary>
    public async Task<BranchCommits> CommitsAsync(string branch, string tip, CancellationToken cancellationToken)
    {
        var runs = RunsAsync(GitRefs.HeadsPrefix + branch, cancellationToken);
        var commits = await PageAsync(tip, 0, cancellationToken);
        var (read, problem) = await runs;
        return new(tip, commits, commits.Count >= PageSize, read is null ? null : BranchRuns.Of(read), problem);
    }

    /// <summary>One more page of commits.</summary>
    public async Task<IReadOnlyList<TagCommit>> PageAsync(string tip, int skip, CancellationToken cancellationToken) =>
        [.. (await Connection.Git.ListCommitsAsync(Connection.Project, Repository, tip, skip, PageSize, cancellationToken)).Select(TagCommit.Of).OfType<TagCommit>()];

    /// <summary>The commit whose id starts so, when it is on the branch (two requests at most).</summary>
    public async Task<FoundCommit> FindAsync(string id, string branch, string tip, CancellationToken cancellationToken)
    {
        var commit = TagCommit.Of(await Connection.Git.FindCommitAsync(Connection.Project, Repository, id, cancellationToken));
        return commit is null ? new(null, $"No commit {TagCommit.Shorten(id)} was found, or more than one starts so: paste the whole id.")
            : await IsOnAsync(commit.Id, tip, cancellationToken) ? new(commit, null)
            : new(null, $"{commit.ShortId} is not on {branch}.");
    }

    /// <summary>Whether the branch whose newest commit is <paramref name="tip"/> holds the commit.</summary>
    public async Task<bool> IsOnAsync(string commit, string tip, CancellationToken cancellationToken) =>
        string.Equals(commit, tip, StringComparison.OrdinalIgnoreCase)
        || string.Equals(await Connection.Git.GetCommonCommitAsync(Connection.Project, Repository, commit, tip, cancellationToken), commit, StringComparison.OrdinalIgnoreCase);

    /// <summary>The tags whose name starts with <paramref name="prefix"/>.</summary>
    public async Task<IReadOnlyList<RepositoryTag>> TagsAsync(string? prefix, CancellationToken cancellationToken) =>
        [.. (await Connection.Git.ListTagsAsync(Connection.Project, Repository, prefix, cancellationToken: cancellationToken)).Select(RepositoryTag.Of).OfType<RepositoryTag>()];

    /// <summary>
    /// The tag that has <paramref name="name"/>, whatever its capitals. All tags are read (one request for 1000); in a
    /// repository with more than are read, the name is asked for as typed, in small and in capital letters too.
    /// </summary>
    public async Task<RepositoryTag?> NamedAsync(string name, CancellationToken cancellationToken)
    {
        bool Is(RepositoryTag tag) => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase);
        var refs = await Connection.Git.ListTagsAsync(Connection.Project, Repository, null, cancellationToken: cancellationToken);
        if (refs.Select(RepositoryTag.Of).OfType<RepositoryTag>().FirstOrDefault(Is) is { } found || refs.Count < GitClient.MaxTags)
        {
            return refs.Select(RepositoryTag.Of).OfType<RepositoryTag>().FirstOrDefault(Is);
        }

        foreach (var form in new[] { name, name.ToLowerInvariant(), name.ToUpperInvariant() }.Distinct(StringComparer.Ordinal))
        {
            if ((await TagsAsync(form, cancellationToken)).FirstOrDefault(Is) is { } one)
            {
                return one;
            }
        }

        return null;
    }

    /// <summary>The tag named exactly so, as it is now: what is compared after creating it.</summary>
    public async Task<RepositoryTag?> CreatedAsync(string name, CancellationToken cancellationToken) =>
        (await TagsAsync(name, cancellationToken)).FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// The runs that <paramref name="tag"/> started by itself when it was created: what a new one like it starts, as far as
    /// is known. Empty when there are none; null when they cannot be read.
    /// </summary>
    public async Task<IReadOnlyList<Build>?> StartedByAsync(string tag, CancellationToken cancellationToken) =>
        (await RunsAsync(GitRefs.TagsPrefix + tag, cancellationToken)).Runs is { } runs
            ? [.. runs.Where(r => r.Reason is BuildReason.IndividualCI or BuildReason.BatchedCI && r.Definition is not null)
                .GroupBy(r => r.Definition!.Id).Select(g => g.MaxBy(r => r.Id)!)]
            : null;

    private async Task<(IReadOnlyList<Build>? Runs, string? Problem)> RunsAsync(string refName, CancellationToken cancellationToken)
    {
        if (repositoryId is not { } id)
        {
            return (null, "The repository's id is not known.");
        }

        try
        {
            return (await Connection.Builds.ListRepositoryRunsAsync(Connection.Project, id, refName, BranchRuns.Top, cancellationToken), null);
        }
        catch (AdoApiException ex)
        {
            return (null, ex.Message);
        }
    }
}
