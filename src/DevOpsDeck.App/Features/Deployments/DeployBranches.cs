using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>A branch the Deploy dialog can offer, as it was when it was read.</summary>
/// <param name="Name">Its short name (<c>feature/export-retry</c>): text from Azure DevOps, shown as it is.</param>
/// <param name="Commit">Its latest commit then (40 hex digits): what is deployed.</param>
/// <param name="IsCommitRead">Whether the commit itself was read (its title, author and time); false: only its id is known.</param>
/// <param name="Title">The commit message's first line, or null when it was not in the answer.</param>
/// <param name="Author">Who wrote it, by name.</param>
/// <param name="At">When it was committed.</param>
public sealed record DeployBranch(
    string Name,
    string Commit,
    bool IsCommitRead = false,
    string? Title = null,
    string? Author = null,
    DateTimeOffset? At = null)
{
    /// <summary>The commit as the app writes it: <c>3f9c2ab</c>.</summary>
    public string ShortCommit => ShortId(Commit);

    /// <summary>The branch with its commit: <c>main @ 3f9c2ab</c>, as a branch run is labelled everywhere.</summary>
    public string Label => $"{Name} @ {ShortCommit}";

    /// <summary>A commit's first seven digits.</summary>
    public static string ShortId(string commit) =>
        commit is { Length: > DeploymentRules.ShortCommitLength } ? commit[..DeploymentRules.ShortCommitLength] : commit;
}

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

/// <summary>
/// Reads the branches a Deploy dialog offers, from the repository its pipeline builds: which repository that is
/// (Definitions - Get), then one Refs - List per literal start of the allowed patterns (<see cref="BranchPatterns.Prefixes"/>),
/// at most <see cref="MaxPrefixes"/> of them and 1,000 branches each, then their latest commits in batches of 100 (so no
/// request per branch), when there are at most <see cref="MaxDated"/>. Reads only; branch names and commit titles are never logged.
/// </summary>
public sealed class DeployBranches(ActiveConnection connection, int pipeline)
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
        var definition = await _connection.Builds.GetDefinitionAsync(_connection.Project, pipeline, cancellationToken);
        var repository = definition.Repository;
        var name = repository?.Name is { Length: > 0 } named ? named : "the pipeline's repository";
        if (repository?.Id is not { Length: > 0 } id || !string.Equals(repository.Type, BuildDefinitionRepository.AzureReposType, StringComparison.OrdinalIgnoreCase))
        {
            return new(null, name, [], IsComplete: true, $"The pipeline builds {name}, which is not in Azure Repos: the app cannot read its branches, so it deploys none.");
        }

        var prefixes = BranchPatterns.Prefixes(patterns);
        if (prefixes.Count > MaxPrefixes)
        {
            prefixes = [string.Empty];
        }

        List<DeployBranch> branches;
        bool complete;
        try
        {
            var pages = await Task.WhenAll(prefixes.Select(p => _connection.Git.ListBranchesAsync(_connection.Project, id, p, cancellationToken)));
            complete = pages.All(p => p.Count < GitClient.RefsPageSize);
            branches = [.. pages.SelectMany(p => p)
                .Select(FromRef)
                .OfType<DeployBranch>()
                .Where(b => BranchPatterns.Allows(patterns, b.Name))
                .DistinctBy(b => b.Name, StringComparer.Ordinal)
                .OrderBy(b => b.Name, StringComparer.Ordinal)];
        }
        catch (AdoApiException ex)
        {
            return new(id, name, [], IsComplete: false, $"Could not read the branches of {name}: {ex.Message}");
        }

        return new(id, name, await DatedAsync(id, branches, cancellationToken), complete);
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
