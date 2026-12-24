using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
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

/// <summary>What earlier tags started by themselves: what a new one like them starts, as far as is known.</summary>
/// <param name="Tag">The tag they are of, or null when none of those looked at has a run.</param>
/// <param name="Runs">The newest run of each pipeline that the push, or another pipeline, started.</param>
/// <param name="SawDeploy">Whether a pipeline that the profile deploys tags with ran on it, by itself or by hand: only then is it known what is deployed.</param>
/// <param name="Problem">Why the runs could not be read (a safe message), or null.</param>
public sealed record TagStarts(string? Tag, IReadOnlyList<Build> Runs, bool SawDeploy, string? Problem = null)
{
    /// <summary>Whether every pipeline that the profile deploys tags with builds another repository: this one's tags are not theirs.</summary>
    public bool DeploysElsewhere { get; init; }

    /// <summary>The runs, where they say what is deployed; none where nothing of this repository is; null when it is not known.</summary>
    public IReadOnlyList<Build>? Known => SawDeploy ? Runs : DeploysElsewhere ? [] : null;
}

/// <summary>A commit looked up by its id: the commit, or why it cannot be tagged on the branch.</summary>
public sealed record FoundCommit(TagCommit? Commit, string? Problem);

/// <summary>What creating a tag reads of one repository. It writes nothing.</summary>
/// <param name="connection">The connection of the repository's project.</param>
/// <param name="repository">The repository's name or id.</param>
/// <param name="repositoryId">Its id, which the runs are asked for by; null when it is not known.</param>
public sealed class TagReads(ActiveConnection connection, string repository, Guid? repositoryId)
{
    /// <summary>How many earlier tags are looked at for what a tag starts: one request each.</summary>
    public const int EarlierTags = 3;

    private readonly HashSet<int> _deployPipelines = [.. connection.Profile.Targets.SelectMany(t => t.Pipelines)];
    private readonly HashSet<int> _tagPipelines = [.. connection.Profile.Targets.Where(t => t.Source == DeploySource.Tag).SelectMany(t => t.Pipelines)];

    private bool? _deploysElsewhere;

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
        return new(tip, commits, commits.Count >= PageSize, read is null ? null : BranchRuns.Of(read, _deployPipelines), problem);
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

    /// <summary>The tags whose name starts with <paramref name="prefix"/>, and whether there may be more than were read.</summary>
    public async Task<(IReadOnlyList<RepositoryTag> Tags, bool IsAll)> AllTagsAsync(string? prefix, CancellationToken cancellationToken)
    {
        var refs = await Connection.Git.ListTagsAsync(Connection.Project, Repository, prefix, cancellationToken: cancellationToken);
        return ([.. refs.Select(RepositoryTag.Of).OfType<RepositoryTag>()], refs.Count < GitClient.MaxTags);
    }

    /// <summary>The tags whose name starts with <paramref name="prefix"/>.</summary>
    public async Task<IReadOnlyList<RepositoryTag>> TagsAsync(string? prefix, CancellationToken cancellationToken) =>
        (await AllTagsAsync(prefix, cancellationToken)).Tags;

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
    /// What the first of <paramref name="tags"/> that shows it started, directly or through another pipeline. A tag without a
    /// run of a pipeline that deploys tags (too new, or its runs are deleted) gives way to the next, at most
    /// <see cref="EarlierTags"/> of them. Never throws for a failed read.
    /// </summary>
    public async Task<TagStarts> StartedByAsync(IReadOnlyList<string> tags, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var elsewhere = await DeploysElsewhereAsync(cancellationToken);
        return await StartedByFirstAsync(tags, elsewhere || _tagPipelines.Count == 0, cancellationToken) with { DeploysElsewhere = elsewhere };
    }

    // One request for each pipeline that deploys tags, until one builds this repository. Only what is known counts: a pipeline
    // that cannot be read may be this repository's, and the versions' repository is what they deploy, wherever they are kept.
    private async Task<bool> DeploysElsewhereAsync(CancellationToken cancellationToken)
    {
        if (_deploysElsewhere is { } known)
        {
            return known;
        }

        if (_tagPipelines.Count == 0 || repositoryId is not { } id
            || string.Equals(Connection.Profile.Versioning?.Repository, Repository, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            foreach (var pipeline in _tagPipelines)
            {
                var definition = await Connection.Builds.GetDefinitionAsync(Connection.Project, pipeline, cancellationToken);
                if (definition.Repository?.Id is not { Length: > 0 } built || (Guid.TryParse(built, out var other) && other == id))
                {
                    return (_deploysElsewhere = false).Value;
                }
            }
        }
        catch (AdoApiException)
        {
            return false;
        }

        return (_deploysElsewhere = true).Value;
    }

    // Any run of a tag tells enough where no pipeline deploys this repository's tags.
    private async Task<TagStarts> StartedByFirstAsync(IReadOnlyList<string> tags, bool anyTells, CancellationToken cancellationToken)
    {
        TagStarts? first = null;
        foreach (var tag in tags.Take(EarlierTags))
        {
            var (runs, problem) = await RunsAsync(GitRefs.TagsPrefix + tag, cancellationToken);
            if (runs is null)
            {
                return new(tag, [], false, problem);
            }

            var started = runs
                .Where(r => r.Definition is not null
                    && r.Reason is BuildReason.IndividualCI or BuildReason.BatchedCI or BuildReason.BuildCompletion or BuildReason.ResourceTrigger)
                .GroupBy(r => r.Definition!.Id).Select(g => g.MaxBy(r => r.Id)!).ToList();
            var sawDeploy = runs.Any(r => r.Definition?.Id is { } id && _tagPipelines.Contains(id));
            if (sawDeploy || (started.Count > 0 && anyTells))
            {
                return new(tag, started, sawDeploy);
            }

            first ??= started.Count > 0 ? new(tag, started, false) : null;
        }

        return first ?? new(null, [], false);
    }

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
