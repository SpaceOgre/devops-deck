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
/// <param name="SawDeploy">Whether it started a pipeline that the profile deploys tags with, or any where the profile has none: only then is it known what is deployed.</param>
public closed record TagStarts(string? Tag, IReadOnlyList<Build> Runs, bool SawDeploy)
{
    /// <summary>Whether every pipeline that the profile deploys tags with builds another repository: this one's tags are not theirs.</summary>
    public bool DeploysElsewhere { get; init; }

    /// <summary>Whether the runs say all that a tag deploys; not known is never taken for nothing.</summary>
    public bool IsAll => SawDeploy || DeploysElsewhere;

    /// <summary>The runs were read.</summary>
    public sealed record Looked(string? Tag, IReadOnlyList<Build> Runs, bool SawDeploy) : TagStarts(Tag, Runs, SawDeploy);

    /// <summary>The runs of <paramref name="Tag"/> could not be read: <paramref name="Why"/> is a safe message.</summary>
    public sealed record Unread(string? Tag, string Why) : TagStarts(Tag, [], false);
}

/// <summary>Whether the judged tags (<see cref="EarlierTagChoice.Judged"/>) started anything, as far as their runs show.</summary>
public closed record EarlierRuns
{
    /// <summary>None of them has a run, or only runs that were started by hand.</summary>
    public sealed record Quiet : EarlierRuns;

    /// <summary><paramref name="Tag"/> has a run that was not started by hand.</summary>
    public sealed record Started(string Tag) : EarlierRuns;

    /// <summary>The runs of <paramref name="Tag"/> could not be read, or not all of them.</summary>
    public sealed record Unread(string Tag) : EarlierRuns;
}

/// <summary>Why a commit looked up cannot be tagged on the branch.</summary>
public sealed record CommitRefused(string Why);

/// <summary>A commit looked up by its id: the commit, or why it cannot be tagged on the branch.</summary>
public union FoundCommit(TagCommit, CommitRefused);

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
        if (commit is null)
        {
            return new CommitRefused($"No commit {TagCommit.Shorten(id)} was found, or more than one starts so: paste the whole id.");
        }

        return await IsOnAsync(commit.Id, tip, cancellationToken) ? commit : new CommitRefused($"{commit.ShortId} is not on {branch}.");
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
    /// When each of <paramref name="tags"/> was made: a tag with a message says it, one without is taken to be as old as its
    /// commit, which it cannot be older than. One request each; null for a tag whose date cannot be read.
    /// </summary>
    public async Task<IReadOnlyList<DateTimeOffset?>> MadeAsync(IReadOnlyList<RepositoryTag> tags, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var made = new List<DateTimeOffset?>(tags.Count);
        foreach (var tag in tags)
        {
            try
            {
                made.Add(tag.IsAnnotated
                    ? (await Connection.Git.GetAnnotatedTagAsync(Connection.Project, Repository, tag.ObjectId, cancellationToken)).TaggedBy?.Date
                    : TagCommit.Of(await Connection.Git.FindCommitAsync(Connection.Project, Repository, tag.CommitId, cancellationToken))?.At);
            }
            catch (AdoApiException)
            {
                made.Add(null);
            }
        }

        return made;
    }

    /// <summary>
    /// What the first of <paramref name="tags"/> that shows it started, directly or through another pipeline. A tag that
    /// started no pipeline that deploys tags (too new, or its runs are deleted) gives way to the next, at most
    /// <see cref="EarlierTags"/> of them. Never throws for a failed read.
    /// </summary>
    public Task<TagStarts> StartedByAsync(IReadOnlyList<string> tags, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return StartedByAsync(tags, tag => RunsAsync(GitRefs.TagsPrefix + tag, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// What the tags named like the new one started (<see cref="StartedByAsync(IReadOnlyList{string}, CancellationToken)"/>),
    /// and whether the judged ones started anything. A tag's runs are asked for once. Never throws for a failed read.
    /// </summary>
    public async Task<(TagStarts Starts, EarlierRuns Runs)> EarlierAsync(EarlierTagChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var read = new Dictionary<string, (IReadOnlyList<Build>? Runs, string? Problem)>(StringComparer.Ordinal);
        async Task<(IReadOnlyList<Build>? Runs, string? Problem)> Once(string tag) =>
            read.TryGetValue(tag, out var kept) ? kept : read[tag] = await RunsAsync(GitRefs.TagsPrefix + tag, cancellationToken);

        var starts = await StartedByAsync(choice.Alike, Once, cancellationToken);
        foreach (var tag in choice.Judged)
        {
            var (runs, _) = await Once(tag);
            // One queued by hand is not something the tag started. Where more runs may be behind those read, it is not known.
            if (runs is not null && runs.Any(r => r.Reason is not (BuildReason.Manual or BuildReason.UserCreated)))
            {
                return (starts, new EarlierRuns.Started(tag));
            }

            if (runs is null || runs.Count >= BranchRuns.Top)
            {
                return (starts, new EarlierRuns.Unread(tag));
            }
        }

        return (starts, new EarlierRuns.Quiet());
    }

    /// <summary>
    /// What the earlier tags started, and why they do not show that a new one starts nothing (<see cref="TagTyping"/>), or null
    /// when they do. When they were made is read only where it can matter. Never throws for a failed read.
    /// </summary>
    /// <param name="choice">The tags to look at.</param>
    /// <param name="tags">The repository's tags, those of the choice among them.</param>
    /// <param name="areAll">Whether these are all of the repository's tags.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<(TagStarts Starts, string? NotShown)> StartsAsync(
        EarlierTagChoice choice, IReadOnlyList<RepositoryTag> tags, bool areAll, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(time);
        var judged = choice.Judged.Select(name => tags.First(t => t.Name == name)).ToList();
        var (starts, runs) = await EarlierAsync(choice, cancellationToken);
        IReadOnlyList<DateTimeOffset?> made = runs is EarlierRuns.Quiet && areAll && judged.Count >= EarlierTags
            ? await MadeAsync(judged, cancellationToken)
            : new DateTimeOffset?[judged.Count];
        return (starts, TagTyping.WhyNotShown(runs, areAll, made, choice.Alike.Count, time.GetUtcNow()));
    }

    private async Task<TagStarts> StartedByAsync(IReadOnlyList<string> tags, Func<string, Task<(IReadOnlyList<Build>? Runs, string? Problem)>> runsOf, CancellationToken cancellationToken)
    {
        var elsewhere = await DeploysElsewhereAsync(cancellationToken);
        return await StartedByFirstAsync(tags, runsOf) with { DeploysElsewhere = elsewhere };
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

    private async Task<TagStarts> StartedByFirstAsync(IReadOnlyList<string> tags, Func<string, Task<(IReadOnlyList<Build>? Runs, string? Problem)>> runsOf)
    {
        TagStarts? first = null;
        foreach (var tag in tags.Take(EarlierTags))
        {
            var (runs, problem) = await runsOf(tag);
            if (runs is null)
            {
                return new TagStarts.Unread(tag, problem!);
            }

            var started = runs
                .Where(r => r.Definition is not null
                    && r.Reason is BuildReason.IndividualCI or BuildReason.BatchedCI or BuildReason.BuildCompletion or BuildReason.ResourceTrigger)
                .GroupBy(r => r.Definition!.Id).Select(g => g.MaxBy(r => r.Id)!).ToList();
            // One started by hand says nothing of what a tag starts: its build may not be done yet.
            if (started.Any(r => _tagPipelines.Contains(r.Definition!.Id)) || (started.Count > 0 && _tagPipelines.Count == 0))
            {
                return new TagStarts.Looked(tag, started, true);
            }

            first ??= started.Count > 0 ? new TagStarts.Looked(tag, started, false) : null;
        }

        return first ?? new TagStarts.Looked(null, [], false);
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
