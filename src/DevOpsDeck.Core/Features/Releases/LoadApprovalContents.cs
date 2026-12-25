using System.Collections.Concurrent;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Reads what a version waiting for approval has that the one running lacks, for one connection whose profile has
/// <c>versioning</c>. The requests, once per pair of tags: the range between them, the same range the other way round (what the
/// running version got on its own line, such as a hotfix that reached the coming one as a port), one query for the work
/// items of all those commits, the work items, and those they hang under.
/// </summary>
public sealed class LoadApprovalContents(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
{
    private readonly ConcurrentDictionary<(string Running, string Coming), Pair> _kept = [];

    /// <summary>Whether the commits of the two were read, so that their tags are not needed again.</summary>
    public bool Holds(string running, string coming) => _kept.ContainsKey((running, coming));

    /// <summary>Whether it is in memory in full, so that nothing is sent for it.</summary>
    public bool IsKept(string running, string coming) => _kept.TryGetValue((running, coming), out var pair) && !LacksHeads(pair);

    /// <param name="data">The version tags, with both; may be null when it <see cref="Holds"/> the two.</param>
    /// <param name="running">The version tag running.</param>
    /// <param name="coming">The version tag waiting.</param>
    /// <param name="again">Reads the work items again, whose states may have moved.</param>
    /// <param name="readsWorkItems">False: the work items are left out, and it says so.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<ApprovalContents> RunAsync(ReleaseData? data, string running, string coming, bool again, bool readsWorkItems, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(coming);
        if (!_kept.TryGetValue((running, coming), out var pair))
        {
            pair = data is not null && Tag(data, running) is { } older && Tag(data, coming) is { } newer && connection.Profile.Versioning is { } versioning
                ? await PairAsync(versioning.Repository, data, older, newer, readsWorkItems, cancellationToken)
                : throw new ArgumentException("The version tags do not have both.", nameof(data));
        }

        // Without the level of stories the items are listed flat, and those they hang under are not read.
        if (pair.Ids.Count > 0 && (pair.Items is null || again || LacksHeads(pair)))
        {
            var workItems = new LinkedWorkItems(connection, store, time);
            var items = pair.Items is null || again ? await workItems.LoadAsync(pair.Ids, cancellationToken) : pair.Items;
            IReadOnlyDictionary<int, LinkedWorkItem>? heads = null;
            if (TeamBacklog.Known(connection) is { } backlog)
            {
                heads = (await workItems.LoadAsync(VersionContentsRules.HeadsToRead(items, backlog.IsRequirement), cancellationToken)).ToDictionary(h => h.Id);
            }

            pair = pair with { Items = items, Heads = heads };
        }

        // One whose work items were not read (refused, no repository) is read again when it is asked for again.
        if (pair.Problem is null)
        {
            _kept[(running, coming)] = pair;
        }

        return Contents(running, coming, pair);
    }

    private bool LacksHeads(Pair pair) =>
        pair is { Heads: null, Ids.Count: > 0 } && TeamBacklog.Known(connection) is not null;

    private static VersionTag? Tag(ReleaseData? data, string name) => data?.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    private async Task<Pair> PairAsync(
        string repository, ReleaseData data, VersionTag running, VersionTag coming, bool readsWorkItems, CancellationToken cancellationToken)
    {
        var (from, to) = (RangeEnd.OfTag(running).Descriptor, RangeEnd.OfTag(coming).Descriptor);
        var range = await connection.Git.GetCommitRangeAsync(connection.Project, repository, from, to, LoadVersionContents.MaxCommits, cancellationToken);
        var added = CommitIds(range);
        var pair = new Pair(coming.Date, added.Count, range.MayHaveMore, [], [], null, null, null);
        if (added.Count == 0)
        {
            return pair;
        }

        if (!readsWorkItems)
        {
            return pair with { Problem = "The work items are left out: Azure DevOps refused to show them." };
        }

        if (data.RepositoryId is not { } repositoryId)
        {
            return pair with { Problem = $"The repository {repository} was not found, so the work items of its commits were not read." };
        }

        var reverse = await connection.Git.GetCommitRangeAsync(connection.Project, repository, to, from, LoadVersionContents.MaxEarlierPatchCommits, cancellationToken);
        var there = CommitIds(reverse);
        var uris = added.Concat(there).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, id => ArtifactUris.Commit(connection.ProjectId, repositoryId, id), StringComparer.Ordinal);
        var links = await connection.WorkItems.QueryArtifactUrisAsync(connection.Project, [.. uris.Values], cancellationToken);
        IReadOnlyList<int> IdsOf(IEnumerable<string> commits) => [.. commits.SelectMany(id => links.TryGetValue(uris[id], out var items) ? items : []).Distinct()];

        var (ids, leftOut) = VersionContentsRules.LeaveOutEarlier(IdsOf(added), [(running, IdsOf(there))]);
        return pair with
        {
            Ids = ids,
            AlreadyThere = [.. leftOut.SelectMany(l => l.Ids)],
            MoreThere = reverse.MayHaveMore ? $"{running.Name} has more commits of its own than were read, so some of these may already be in it." : null,
        };
    }

    private static List<string> CommitIds(GitCommitRange range) =>
        [.. range.Commits.Select(c => c.CommitId).Where(GitClient.IsObjectId).Select(id => id!.ToLowerInvariant()).Distinct(StringComparer.Ordinal)];

    private ApprovalContents Contents(string running, string coming, Pair pair)
    {
        var backlog = TeamBacklog.Known(connection);
        var groups = VersionContentsRules.Fold(pair.Items ?? [], pair.Heads ?? new Dictionary<int, LinkedWorkItem>(), type => backlog?.IsRequirement(type) == true);
        NewWorkItem Row(LinkedWorkItem item, bool isNew, string? under) => new(
            item.Id, item.Snapshot.Type, item.Title, item.IconKey, item.TypeColour, WorkItemAddress.Url(connection, item.Snapshot), isNew, under);

        var notShown = pair.Items is { } items ? VersionContentsRules.NotShown(pair.Ids, items) : null;
        var problems = string.Join(' ', new[] { pair.Problem, notShown, pair.MoreThere }.OfType<string>());
        return new ApprovalContents(
            running,
            coming,
            pair.ComingTagged,
            pair.Commits,
            pair.MayHaveMoreCommits,
            [.. groups.SelectMany(g => g.Children.Select(c => Row(c, true, g.Head.Snapshot.Name)).Prepend(Row(g.Head, g.IsLinked, null)))],
            pair.AlreadyThere,
            problems.Length > 0 ? problems : null);
    }

    // What was read for two tags. Ids: the new work items; Items: them, null until read; Heads: those they hang under, null
    // while the level of stories was not known.
    private sealed record Pair(
        DateTimeOffset? ComingTagged,
        int Commits,
        bool MayHaveMoreCommits,
        IReadOnlyList<int> Ids,
        IReadOnlyList<int> AlreadyThere,
        IReadOnlyList<LinkedWorkItem>? Items,
        IReadOnlyDictionary<int, LinkedWorkItem>? Heads,
        string? Problem,
        string? MoreThere = null);
}
