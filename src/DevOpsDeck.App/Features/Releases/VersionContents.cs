using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What is in a version, loaded on demand for the selected version
/// (<see cref="LoadVersionContents"/>). Part of the slice's public contract.
/// </summary>
/// <param name="Range">The commits' range.</param>
/// <param name="CommitCount">How many commits were read (at most <see cref="LoadVersionContents.MaxCommits"/>).</param>
/// <param name="MayHaveMoreCommits">Whether the range holds more commits than were read (then the work items are those of the commits read).</param>
/// <param name="UnlinkedCommits">How many of the commits read are linked to no work item: only counted.</param>
/// <param name="Groups">The work items, a task or bug under a story shown as the story with its children; by id.</param>
/// <param name="ReleasedEarlier">The work items left out because an older line's patch released them during the window, per patch.</param>
/// <param name="Note">Why something could not be read (no repository id: work items not read), or null.</param>
/// <param name="Earlier">What was checked of the older lines' patches in an <c>x.y.0</c>'s window, or null for any other range.</param>
public sealed record VersionContents(
    VersionRange Range,
    int CommitCount,
    bool MayHaveMoreCommits,
    int UnlinkedCommits,
    IReadOnlyList<ContentsGroup> Groups,
    IReadOnlyList<EarlierRelease> ReleasedEarlier,
    string? Note = null,
    EarlierCheck? Earlier = null)
{
    internal DateTimeOffset? FetchedAt { get; init; }

    /// <summary>How many older lines' patches in the window were read.</summary>
    public int EarlierPatchesChecked => Earlier?.Checked ?? 0;

    /// <summary>How many could be in the window and were not read (past the cap, no range, no date): their fixes may show as new.</summary>
    public int EarlierPatchesNotChecked => Earlier?.NotChecked ?? 0;

    /// <summary>How many work items the groups hold (heads and children).</summary>
    public int WorkItemCount => Groups.Sum(g => (g.IsLinked ? 1 : 0) + g.Children.Count);

    /// <summary>
    /// How many fixes it carries as ports: work items an older line's patch released first during the window, which reached
    /// main again as ports (the ids <see cref="ReleasedEarlier"/> holds, each once).
    /// </summary>
    public int PortCount => ReleasedEarlier.SelectMany(e => e.WorkItemIds).Distinct().Count();
}

/// <summary>
/// What was checked of the older lines' patches in an <c>x.y.0</c>'s window (<see cref="VersionRanges.EarlierWindow"/>):
/// every patch that could be in it is either read or counted here, never left out silently.
/// </summary>
/// <param name="Checked">Patches read (at most <see cref="LoadVersionContents.MaxEarlierPatches"/>, oldest first).</param>
/// <param name="PastCap">Patches in the window past the cap.</param>
/// <param name="NoRange">Patches in the window whose own range could not be worked out (the tag before them is missing).</param>
/// <param name="Undated">Older lines' patches with no date read that could be in the window.</param>
/// <param name="WindowUnknown">Why the window itself is not known (<c>v2.6.0 has no date read</c>), or null.</param>
public sealed record EarlierCheck(int Checked, int PastCap, int NoRange, int Undated, string? WindowUnknown)
{
    /// <summary>Every patch that could be in the window and was not read.</summary>
    public int NotChecked => PastCap + NoRange + Undated;
}

/// <summary>A work item, or a story with the linked tasks and bugs under it.</summary>
/// <param name="Head">The item, or the story.</param>
/// <param name="IsLinked">Whether the head itself is linked to a commit (a story read only as a parent is not).</param>
/// <param name="Children">The linked tasks and bugs under the story, by id; empty for an item on its own.</param>
public sealed record ContentsGroup(LinkedWorkItem Head, bool IsLinked, IReadOnlyList<LinkedWorkItem> Children);

/// <summary>An older line's patch that released some of the window's work items first.</summary>
/// <param name="Tag">The patch's tag.</param>
/// <param name="WorkItemIds">The work items it released, left out of the version's list, by id.</param>
public sealed record EarlierRelease(VersionTag Tag, IReadOnlyList<int> WorkItemIds);

/// <summary>The contents rules, plain functions.</summary>
public static class VersionContentsRules
{
    /// <summary>
    /// Folds <paramref name="linked"/> into groups: a story heads its group; a task, bug or any item whose parent is a
    /// story (found in <paramref name="linked"/> or <paramref name="parents"/>) goes under it; anything else stands alone.
    /// Groups by head id, children by id.
    /// </summary>
    /// <param name="linked">The items linked to the commits.</param>
    /// <param name="parents">Parents that are not among them.</param>
    /// <param name="isStory">Whether a type is on the level that heads a group; null: <see cref="WorkItemRules.IsStory"/>.</param>
    public static IReadOnlyList<ContentsGroup> Fold(
        IReadOnlyList<LinkedWorkItem> linked, IReadOnlyDictionary<int, LinkedWorkItem> parents, Func<string, bool>? isStory = null)
    {
        isStory ??= WorkItemRules.IsStory;
        ArgumentNullException.ThrowIfNull(linked);
        ArgumentNullException.ThrowIfNull(parents);
        var byId = linked.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var heads = new SortedDictionary<int, (LinkedWorkItem Head, bool IsLinked, List<LinkedWorkItem> Children)>();
        foreach (var item in byId.Values)
        {
            if (item.Snapshot.ParentId is { } parentId
                && !isStory(item.Snapshot.Type)
                && (byId.GetValueOrDefault(parentId) ?? parents.GetValueOrDefault(parentId)) is { } parent
                && isStory(parent.Snapshot.Type))
            {
                if (!heads.TryGetValue(parentId, out var group))
                {
                    group = (parent, byId.ContainsKey(parentId), []);
                    heads[parentId] = group;
                }

                group.Children.Add(item);
                continue;
            }

            if (!heads.ContainsKey(item.Id))
            {
                heads[item.Id] = (item, true, []);
            }
        }

        return [.. heads.Values.Select(g => new ContentsGroup(g.Head, g.IsLinked, [.. g.Children.OrderBy(c => c.Id)]))];
    }

    /// <summary>
    /// The work item ids of a range after leaving out those an earlier patch released: per patch (in order), the ids it
    /// shares with the range, each given to the first patch that has it.
    /// </summary>
    public static (IReadOnlyList<int> Kept, IReadOnlyList<(VersionTag Tag, IReadOnlyList<int> Ids)> LeftOut) LeaveOutEarlier(
        IReadOnlyCollection<int> ids,
        IReadOnlyList<(VersionTag Tag, IReadOnlyCollection<int> Ids)> earlier)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(earlier);
        var kept = new SortedSet<int>(ids);
        var leftOut = new List<(VersionTag, IReadOnlyList<int>)>();
        foreach (var (tag, patchIds) in earlier)
        {
            var released = patchIds.Where(kept.Contains).Distinct().OrderBy(i => i).ToList();
            if (released.Count > 0)
            {
                kept.ExceptWith(released);
                leftOut.Add((tag, released));
            }
        }

        return ([.. kept], leftOut);
    }
}
