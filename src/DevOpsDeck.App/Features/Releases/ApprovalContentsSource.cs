using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version waiting for approval has that the one running lacks (<see cref="IApprovalContents"/>): part of the slice's
/// public contract. Between any two tags, unlike <see cref="LoadVersionContents"/>, which reads a version against the one
/// before it. The requests, once per pair of tags: the range between them, the same range the other way round (what the
/// running version got on its own line, such as a hotfix that reached the coming one as a port), one query for the work
/// items of all those commits, the work items, and those they hang under. The version tags come from
/// <see cref="ReleaseLists"/>, by a lease held only while they are read.
/// </summary>
public sealed class ApprovalContentsSource(SyncEngine sync, SettingsStore settings) : IApprovalContents
{
    /// <summary>How long the version tags may take.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly ConditionalWeakTable<ActiveConnection, ConcurrentDictionary<(string Running, string Coming), Pair>> _kept = [];

    public bool IsLeftOut => AccessSettings.Of(settings.Current).LeavesOut(AccessSettings.PageKey(ReleasesFeature.PageKey), AccessArea.Releases);

    public bool IsKept(ActiveConnection connection, string running, string coming)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _kept.TryGetValue(connection, out var kept) && kept.TryGetValue((running, coming), out var pair) && !LacksHeads(connection, pair);
    }

    public async Task<ApprovalContents> ReadAsync(ActiveConnection connection, string running, string coming, bool again, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(coming);
        if (IsLeftOut || connection.Profile.Versioning is not { } versioning)
        {
            return NotRead(running, coming, "What is new is left out: Azure DevOps refused to show the repositories.");
        }

        var kept = _kept.GetOrCreateValue(connection);
        if (!kept.TryGetValue((running, coming), out var pair))
        {
            var (data, problem) = await TagsAsync(connection, running, coming, cancellationToken);
            if (data is null || Tag(data, running) is not { } older || Tag(data, coming) is not { } newer)
            {
                return NotRead(running, coming, problem ?? $"What is new could not be read: the tag {(data is null || Tag(data, running) is null ? running : coming)} was not found.");
            }

            pair = await PairAsync(connection, versioning.Repository, data, older, newer, cancellationToken);
        }

        // Without the level of stories the items are listed flat, and those they hang under are not read.
        if (pair.Ids.Count > 0 && (pair.Items is null || again || LacksHeads(connection, pair)))
        {
            var workItems = new LinkedWorkItems(connection, sync.Store, sync.Time);
            var items = pair.Items is null || again ? await workItems.LoadAsync(pair.Ids, cancellationToken) : pair.Items;
            IReadOnlyDictionary<int, LinkedWorkItem>? heads = null;
            if (TeamBacklog.Known(connection) is { } backlog)
            {
                int[] above = [.. items
                    .Where(i => !backlog.IsRequirement(i.Snapshot.Type) && i.Snapshot.ParentId is not null)
                    .Select(i => i.Snapshot.ParentId!.Value)
                    .Where(id => items.All(i => i.Id != id))
                    .Distinct()];
                heads = (await workItems.LoadAsync(above, cancellationToken)).ToDictionary(h => h.Id);
            }

            pair = pair with { Items = items, Heads = heads };
        }

        // One whose work items were not read (refused, no repository) is read again when it is asked for again.
        if (pair.Problem is null)
        {
            kept[(running, coming)] = pair;
        }

        return Contents(connection, running, coming, pair);
    }

    private static bool LacksHeads(ActiveConnection connection, Pair pair) =>
        pair is { Heads: null, Ids.Count: > 0 } && TeamBacklog.Known(connection) is not null;

    private static VersionTag? Tag(ReleaseData data, string name) => data.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    private static ApprovalContents NotRead(string running, string coming, string problem) => new(running, coming, null, 0, false, [], [], problem, Read: false);

    // The tags a page holds, else read now. A page may have read them before the coming tag was made: then once more.
    private async Task<(ReleaseData? Data, string? Problem)> TagsAsync(ActiveConnection connection, string running, string coming, CancellationToken cancellationToken)
    {
        bool Has(ReleaseData? data) => data is not null && Tag(data, running) is not null && Tag(data, coming) is not null;

        if (ReleaseLists.Peek(connection)?.Value is { } held && Has(held))
        {
            return (held, null);
        }

        using var lease = ReleaseLists.Acquire(connection, sync);
        var lists = lease.Value;
        var wasRead = lists.Source.FirstLoad.IsCompleted;
        try
        {
            await lists.WhenLoadedAsync().WaitAsync(Wait, cancellationToken);
            if (wasRead && !Has(lists.Value))
            {
                await lists.Source.RefreshNowAsync().WaitAsync(Wait, cancellationToken);
            }
        }
        catch (TimeoutException)
        {
            return (null, "What is new could not be read: the version tags did not come in time.");
        }

        return Has(lists.Value) || lists.Error is not { } error ? (lists.Value, null) : (null, $"What is new could not be read: {error}");
    }

    private async Task<Pair> PairAsync(
        ActiveConnection connection, string repository, ReleaseData data, VersionTag running, VersionTag coming, CancellationToken cancellationToken)
    {
        var (from, to) = (RangeEnd.OfTag(running).Descriptor, RangeEnd.OfTag(coming).Descriptor);
        var range = await connection.Git.GetCommitRangeAsync(connection.Project, repository, from, to, LoadVersionContents.MaxCommits, cancellationToken);
        var added = CommitIds(range);
        var pair = new Pair(coming.Date, added.Count, range.MayHaveMore, [], [], null, null, null);
        if (added.Count == 0)
        {
            return pair;
        }

        if (AccessSettings.Of(settings.Current).IsRefused(AccessArea.WorkItems))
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

    private static ApprovalContents Contents(ActiveConnection connection, string running, string coming, Pair pair)
    {
        var backlog = TeamBacklog.Known(connection);
        var groups = VersionContentsRules.Fold(pair.Items ?? [], pair.Heads ?? new Dictionary<int, LinkedWorkItem>(), type => backlog?.IsRequirement(type) == true);
        NewWorkItem Row(LinkedWorkItem item, bool isNew, string? under) => new(
            item.Id, item.Snapshot.Type, item.Title, item.IconKey, item.TypeColour, OpenWorkItemInBrowser.Url(connection, item.Snapshot), isNew, under);

        // Deleted, or not for this person to see: Azure DevOps leaves them out of its answer without a word.
        var unread = pair.Items is { } items ? pair.Ids.Except(items.Select(i => i.Id)).Count() : 0;
        var notShown = unread == 0 ? null
            : $"{(unread == pair.Ids.Count ? WordText.Count(unread, "work item") : WordText.Count(unread, "more work item"))} of these commits could not be read: deleted, or not shown to you.";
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
