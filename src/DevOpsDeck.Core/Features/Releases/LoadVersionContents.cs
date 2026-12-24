using System.Collections.Concurrent;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Reads what is in a version, for the selected version only (a <c>SelectionLoad</c> on the Releases page),
/// never in a refresh. One per connection (<see cref="ReleaseLists.Contents"/>): a range between two tags never changes,
/// so its contents are kept in memory for the run; a range ending at a branch is read again each time.
/// <list type="number">
/// <item>The range's commits: one commits batch with <c>itemVersion</c> and <c>compareVersion</c>, at most
/// <see cref="MaxCommits"/> (then <see cref="VersionContents.MayHaveMoreCommits"/>).</item>
/// <item>For an <c>x.y.0</c> (or main's next range): one commits batch per older line's patch tagged in its window
/// (<see cref="VersionRanges.EarlierWindow"/>), oldest first, at most <see cref="MaxEarlierPatches"/>, each at most
/// <see cref="MaxEarlierPatchCommits"/> commits. Oldest first because main's window stays open: as patches are tagged
/// into it, the ones read before stay the ones read (their commits are kept for the run), and the cap only ever leaves
/// out the newest. What is not read (past the cap, a patch with no range, an undated patch that could be in the window)
/// is counted in <see cref="VersionContents.Earlier"/>, and a window whose ends have no date says so.</item>
/// <item>The work items of all those commits: Artifact Uri Query, 500 URIs per call.</item>
/// <item>The work items themselves, then the stories their tasks and bugs hang under: <see cref="LinkedWorkItems"/> (one
/// batch each, plus each type's states and type when not read in the last day).</item>
/// </list>
/// Without the repository's id (not found by name) the commits are read and counted, and the work items are not.
/// </summary>
public sealed class LoadVersionContents
{
    /// <summary>The most commits read for one range (Get Commits Batch's cap: 1000).</summary>
    public const int MaxCommits = GitClient.MaxRangeCommits;

    /// <summary>
    /// The most earlier patches whose ranges are read for one <c>x.y.0</c>: one request each, once per run. A sprint's
    /// window rarely holds more than a few; past it the pane says how many were not checked.
    /// </summary>
    public const int MaxEarlierPatches = 12;

    /// <summary>
    /// The most commits read for an earlier patch's range: a patch is a few fixes, so a smaller cap than a version's (past
    /// it, only the work items of the commits read are left out of the version).
    /// </summary>
    public const int MaxEarlierPatchCommits = 500;

    private readonly ActiveConnection _connection;
    private readonly LinkedWorkItems _workItems;
    private readonly ConcurrentDictionary<string, VersionContents> _kept = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _keptCommits = new(StringComparer.Ordinal);

    /// <param name="connection">The connection (its profile must have <c>versioning</c>).</param>
    /// <param name="store">The snapshot store that keeps the work item types' states.</param>
    /// <param name="time">The clock.</param>
    public LoadVersionContents(ActiveConnection connection, ISnapshotStore store, TimeProvider time)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _workItems = new LinkedWorkItems(connection, store, time);
        Time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>The clock (now ends main's window).</summary>
    public TimeProvider Time { get; }

    /// <summary>Whether <paramref name="range"/>'s contents are in memory (selecting it again reads nothing).</summary>
    public bool IsKept(VersionRange range) =>
        _kept.TryGetValue((range ?? throw new ArgumentNullException(nameof(range))).Key, out var kept) && !IsOutdated(kept);

    /// <summary>
    /// Whether <paramref name="contents"/> were put under their stories before the team's own level of stories was known
    /// (<see cref="TeamBacklog.IsStory"/>), and it is by now.
    /// </summary>
    public bool IsOutdated(VersionContents contents) =>
        contents is { KnewLevels: false, Groups.Count: > 0 } && TeamBacklog.Known(_connection) is not null;

    /// <summary>
    /// The contents of <paramref name="range"/> among <paramref name="data"/>'s tags. <paramref name="again"/> (F5): the
    /// range is read again even when its contents are kept in memory (its commits and their work items, whose states may
    /// have moved); the earlier patches' commits, between tags, stay kept.
    /// </summary>
    public async Task<VersionContents> RunAsync(ReleaseData data, VersionRange range, CancellationToken cancellationToken, bool again = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(range);
        if (_connection.Profile.Versioning is not { } versioning)
        {
            throw new InvalidOperationException("The connection's profile has no versioning section.");
        }

        if (!again && _kept.TryGetValue(range.Key, out var kept))
        {
            if (!IsOutdated(kept))
            {
                return kept;
            }

            // The same items in other groups: only a head that was not read yet is.
            var regrouped = await FoldAsync(
                [.. kept.Groups.SelectMany(g => g.IsLinked ? g.Children.Prepend(g.Head) : g.Children)], [.. kept.Groups.Select(g => g.Head)], cancellationToken);
            return _kept[range.Key] = kept with { Groups = regrouped.Groups, KnewLevels = regrouped.KnewLevels };
        }

        var repository = versioning.Repository;
        var commits = await _connection.Git.GetCommitRangeAsync(
            _connection.Project, repository, range.From.Descriptor, range.To.Descriptor, MaxCommits, cancellationToken);
        var commitIds = commits.Commits
            .Select(c => c.CommitId)
            .Where(GitClient.IsObjectId)
            .Select(id => id!.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var earlier = new List<(VersionTag Tag, IReadOnlyList<string> Commits)>();
        var window = VersionRanges.EarlierWindow(range, data.Tags, Time.GetUtcNow());
        var noRange = 0;
        foreach (var patch in window.Patches.Take(MaxEarlierPatches))
        {
            if (VersionRanges.Of(patch.Version, data.Tags) is { } patchRange)
            {
                earlier.Add((patch, await CommitsOfAsync(patchRange, repository, cancellationToken)));
            }
            else
            {
                noRange++;
            }
        }

        EarlierCheck? check = window.IsKnown || window.Unknown is not null
            ? new EarlierCheck(earlier.Count, Math.Max(0, window.Patches.Count - MaxEarlierPatches), noRange, window.Undated, window.Unknown)
            : null;

        if (data.RepositoryId is not { } repositoryId)
        {
            return Keep(range, new VersionContents(
                range, commitIds.Count, commits.MayHaveMore, commitIds.Count, [], [],
                $"The repository {repository} was not found, so the work items of its commits were not read.",
                check));
        }

        var uris = commitIds
            .Concat(earlier.SelectMany(e => e.Commits))
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, id => ArtifactUris.Commit(_connection.ProjectId, repositoryId, id), StringComparer.Ordinal);
        var links = await _connection.WorkItems.QueryArtifactUrisAsync(_connection.Project, [.. uris.Values], cancellationToken);
        IReadOnlyList<int> IdsOf(IEnumerable<string> ids) =>
            [.. ids.SelectMany(id => links.TryGetValue(uris[id], out var items) ? items : []).Distinct()];

        var unlinked = commitIds.Count(id => !links.TryGetValue(uris[id], out var items) || items.Count == 0);
        var (keptIds, leftOut) = VersionContentsRules.LeaveOutEarlier(
            IdsOf(commitIds),
            [.. earlier.Select(e => (e.Tag, (IReadOnlyCollection<int>)IdsOf(e.Commits)))]);

        var items = await _workItems.LoadAsync(keptIds, cancellationToken);
        var (groups, knewLevels) = await FoldAsync(items, [], cancellationToken);

        return Keep(range, new VersionContents(
            range,
            commitIds.Count,
            commits.MayHaveMore,
            unlinked,
            groups,
            [.. leftOut.Select(l => new EarlierRelease(l.Tag, l.Ids))],
            VersionContentsRules.NotShown(keptIds, items),
            check)
        { KnewLevels = knewLevels });
    }

    // Under the stories, as the team's backlog levels have them. heads: possible ones read before.
    private async Task<(IReadOnlyList<ContentsGroup> Groups, bool KnewLevels)> FoldAsync(
        IReadOnlyList<LinkedWorkItem> items, IReadOnlyList<LinkedWorkItem> heads, CancellationToken cancellationToken)
    {
        // Asked before: levels that become known while the heads are read group them again the next time.
        var knewLevels = TeamBacklog.Known(_connection) is not null;
        bool IsStory(string type) => TeamBacklog.IsStory(_connection, type);
        var missing = VersionContentsRules.HeadsToRead(items, IsStory).Except(heads.Select(h => h.Id)).ToList();
        var parents = heads.Concat(await _workItems.LoadAsync(missing, cancellationToken)).ToDictionary(p => p.Id);
        return (VersionContentsRules.Fold(items, parents, IsStory), knewLevels);
    }

    // An earlier patch's range is between tags, so its commits are kept for the run too.
    private async Task<IReadOnlyList<string>> CommitsOfAsync(VersionRange range, string repository, CancellationToken cancellationToken)
    {
        if (_keptCommits.TryGetValue(range.Key, out var kept))
        {
            return kept;
        }

        var commits = await _connection.Git.GetCommitRangeAsync(
            _connection.Project, repository, range.From.Descriptor, range.To.Descriptor, MaxEarlierPatchCommits, cancellationToken);
        IReadOnlyList<string> ids = [.. commits.Commits
            .Select(c => c.CommitId)
            .Where(GitClient.IsObjectId)
            .Select(id => id!.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)];
        if (range.IsFixed)
        {
            _keptCommits[range.Key] = ids;
        }

        return ids;
    }

    private VersionContents Keep(VersionRange range, VersionContents contents)
    {
        contents = contents with { FetchedAt = Time.GetUtcNow() };
        if (range.IsFixed)
        {
            _kept[range.Key] = contents;
        }

        return contents;
    }
}
