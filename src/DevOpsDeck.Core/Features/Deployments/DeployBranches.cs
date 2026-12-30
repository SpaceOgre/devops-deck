using System.Diagnostics;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>The branches read for a Deploy dialog.</summary>
/// <param name="RepositoryId">The repository the pipeline builds, by id; null when its branches cannot be read (<paramref name="Problem"/>).</param>
/// <param name="RepositoryName">Its name.</param>
/// <param name="Branches">The allowed branches read, newest commit first, then by name.</param>
/// <param name="IsComplete">Whether these are all of them: a name not here does not exist.</param>
/// <param name="Problem">Why no branch can be deployed, or why the list could not be read (a safe message), or null.</param>
public sealed record DeployBranchList(
    string? RepositoryId,
    string RepositoryName,
    IReadOnlyList<DeployBranch> Branches,
    bool IsComplete,
    string? Problem = null);

/// <summary>The repository a pipeline builds, as far as its branches can be deployed.</summary>
public closed record PipelineRepository(string Name)
{
    /// <summary>One in Azure Repos: its branches can be read.</summary>
    public sealed record InAzureRepos(string Id, string Name) : PipelineRepository(Name);

    /// <summary>Another one, and why none of its branches is deployed.</summary>
    public sealed record NotReadable(string Name, string Problem) : PipelineRepository(Name);
}

/// <summary>
/// Reads the branches a Deploy dialog offers, from the repository its pipeline builds: which repository that is
/// (Definitions - Get), then one Refs - List per literal start of the allowed patterns (<see cref="BranchPatterns.Prefixes"/>),
/// at most <see cref="MaxPrefixes"/> of them and 1,000 branches each, then their latest commits in batches of 100 (so no
/// request per branch), when there are at most <see cref="MaxDated"/>. Reads only; branch names and commit titles are never logged.
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="pipeline">The deploy pipeline.</param>
/// <param name="isOwnProjectOnly">Whether a repository whose address is in another project is <see cref="PipelineRepository.NotReadable"/>: the phone's rule.</param>
public sealed class DeployBranches(ActiveConnection connection, int pipeline, bool isOwnProjectOnly = false)
{
    /// <summary>The most Refs - List requests a dialog sends: patterns with more different starts are read as one, from every branch.</summary>
    public const int MaxPrefixes = 10;

    /// <summary>The most branches whose latest commit is read for the list: 3 batches. Above it, only the chosen one's is.</summary>
    public const int MaxDated = 300;

    private readonly ActiveConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>
    /// The branches <paramref name="patterns"/> allow. Throws <see cref="AdoApiException"/> when the pipeline's repository cannot
    /// be read; a list that cannot be read gives an incomplete one with its <see cref="DeployBranchList.Problem"/>.
    /// </summary>
    public async Task<DeployBranchList> ReadAsync(IReadOnlyList<string> patterns, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        switch (await RepositoryAsync(cancellationToken))
        {
            case PipelineRepository.NotReadable(var other, var problem):
                return new(null, other, [], IsComplete: true, problem);
            case PipelineRepository.InAzureRepos repository:
                try
                {
                    return await ReadFromAsync(repository, patterns, cancellationToken);
                }
                catch (AdoApiException ex)
                {
                    return new(repository.Id, repository.Name, [], IsComplete: false, $"Could not read the branches of {repository.Name}: {ex.Message}");
                }

            default:
                throw new UnreachableException();
        }
    }

    /// <summary>The repository the pipeline builds (Definitions - Get). Throws <see cref="AdoApiException"/> when that cannot be read.</summary>
    public async Task<PipelineRepository> RepositoryAsync(CancellationToken cancellationToken)
    {
        var repository = (await _connection.Builds.GetDefinitionAsync(_connection.Project, pipeline, cancellationToken)).Repository;
        var name = repository?.Name is { Length: > 0 } named ? named : "the pipeline's repository";
        return repository?.Id is { Length: > 0 } id && string.Equals(repository.Type, BuildDefinitionRepository.AzureReposType, StringComparison.OrdinalIgnoreCase)
            ? !isOwnProjectOnly || IsHere(repository.Url) ? new PipelineRepository.InAzureRepos(id, name)
                : new PipelineRepository.NotReadable(name, $"The pipeline builds {name}, which is in another project: the app reads this project alone, so it deploys none of its branches.")
            : new PipelineRepository.NotReadable(name, $"The pipeline builds {name}, which is not in Azure Repos: the app cannot read its branches, so it deploys none.");
    }

    // By its address, https://dev.azure.com/{organisation}/{project}/_git/{repository}, which leaves the project out when the repository has
    // its name. One without an address is asked for in this project, which answers for its own alone.
    private bool IsHere(string? address)
    {
        if (address is not { Length: > 0 })
        {
            return true;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (parts.FindIndex(p => p.Equals("_git", StringComparison.OrdinalIgnoreCase)) is not (>= 0 and var git) || git + 1 >= parts.Count)
        {
            return false;
        }

        // Before the project: the organisation, but for the older addresses, which have it in the host and may have a collection.
        var first = uri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase)
            ? parts[0].Equals("DefaultCollection", StringComparison.OrdinalIgnoreCase) ? 1 : 0
            : 1;
        return _connection.IsNamed(git > first ? parts[first] : parts[git + 1]);
    }

    /// <summary>
    /// The branches of <paramref name="repository"/> that <paramref name="patterns"/> allow. Throws <see cref="AdoApiException"/> when they
    /// cannot be read; their latest commits may be missing.
    /// </summary>
    public async Task<DeployBranchList> ReadFromAsync(PipelineRepository.InAzureRepos repository, IReadOnlyList<string> patterns, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(patterns);
        var prefixes = BranchPatterns.Prefixes(patterns);
        if (prefixes.Count > MaxPrefixes)
        {
            prefixes = [string.Empty];
        }

        var pages = await Task.WhenAll(prefixes.Select(p => _connection.Git.ListBranchesAsync(_connection.Project, repository.Id, p, cancellationToken)));
        List<DeployBranch> branches = [.. pages.SelectMany(p => p)
            .Select(FromRef)
            .OfType<DeployBranch>()
            .Where(b => BranchPatterns.Allows(patterns, b.Name))
            .DistinctBy(b => b.Name, StringComparer.Ordinal)
            .OrderBy(b => b.Name, StringComparer.Ordinal)];
        return new(repository.Id, repository.Name, await DatedAsync(repository.Id, branches, cancellationToken), pages.All(p => p.Count < GitClient.RefsPageSize));
    }

    /// <summary>The branches as they are offered in <paramref name="mode"/>: its default one first, then the newest commit, then by name.</summary>
    public static IEnumerable<DeployBranch> Offered(IEnumerable<DeployBranch> branches, DeployMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return branches
            .Where(b => mode.AllowsBranch(b.Name))
            .OrderByDescending(b => string.Equals(b.Name, mode.DefaultBranch, StringComparison.Ordinal))
            .ThenByDescending(b => b.At ?? DateTimeOffset.MinValue)
            .ThenBy(b => b.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// The branch named exactly <paramref name="name"/> as it is now, with its latest commit; null when there is none (or no
    /// longer). <paramref name="known"/> saves reading the commit again when the branch has not moved.
    /// </summary>
    public async Task<DeployBranch?> ReadOneAsync(string repositoryId, string name, DeployBranch? known, CancellationToken cancellationToken)
    {
        if (await HeadAsync(repositoryId, name, cancellationToken) is not { } head)
        {
            return null;
        }

        if (known is { IsCommitRead: true } && string.Equals(known.Commit, head.Commit, StringComparison.Ordinal))
        {
            return known;
        }

        var commits = await _connection.Git.GetCommitsAsync(_connection.Project, repositoryId, [head.Commit], cancellationToken);
        return WithCommit(head, commits.FirstOrDefault(c => IsCommit(c, head.Commit)));
    }

    /// <summary>The branch named exactly <paramref name="name"/> with its latest commit's id alone, as it is now, or null: what the send compares with. One request.</summary>
    public async Task<DeployBranch?> HeadAsync(string repositoryId, string name, CancellationToken cancellationToken) =>
        await _connection.Git.GetBranchAsync(_connection.Project, repositoryId, name, cancellationToken) is { } found ? FromRef(found) : null;

    // The list with each branch's latest commit, newest first; as it is (by name) when there are many or the read fails:
    // the chosen one's commit is read then.
    private async Task<IReadOnlyList<DeployBranch>> DatedAsync(string repositoryId, List<DeployBranch> branches, CancellationToken cancellationToken)
    {
        if (branches.Count is 0 or > MaxDated)
        {
            return branches;
        }

        Dictionary<string, GitCommitRef> commits;
        try
        {
            commits = (await _connection.Git.GetCommitsAsync(_connection.Project, repositoryId, [.. branches.Select(b => b.Commit)], cancellationToken))
                .Where(c => c.CommitId is not null)
                .DistinctBy(c => c.CommitId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(c => c.CommitId!, StringComparer.OrdinalIgnoreCase);
        }
        catch (AdoApiException)
        {
            return branches;
        }

        return [.. branches
            .Select(b => commits.TryGetValue(b.Commit, out var commit) ? WithCommit(b, commit) : b)
            .OrderByDescending(b => b.At ?? DateTimeOffset.MinValue)
            .ThenBy(b => b.Name, StringComparer.Ordinal)];
    }

    // A ref without a readable name or commit is left out: nothing can be deployed from it.
    private static DeployBranch? FromRef(GitRef branch) =>
        branch.Name?.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) == true && GitClient.IsObjectId(branch.CommitId)
            ? new(GitRefs.Branch(branch.Name), branch.CommitId!.ToLowerInvariant())
            : null;

    private static bool IsCommit(GitCommitRef commit, string id) => string.Equals(commit.CommitId, id, StringComparison.OrdinalIgnoreCase);

    private static DeployBranch WithCommit(DeployBranch branch, GitCommitRef? commit) => branch with
    {
        IsCommitRead = true,
        Title = WordText.FirstLine(commit?.Comment) is { Length: > 0 } title ? title : null,
        Author = commit?.Author?.Name ?? commit?.Committer?.Name,
        At = commit?.Committer?.Date ?? commit?.Author?.Date,
    };
}
