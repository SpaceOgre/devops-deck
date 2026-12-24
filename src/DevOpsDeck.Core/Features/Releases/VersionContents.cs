using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;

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
/// <param name="Note">What could not be read (no repository id: work items not read; work items not shown to me), or null.</param>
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

    /// <summary>Whether the team's own backlog levels were known when the work items were grouped.</summary>
    internal bool KnewLevels { get; init; }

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
    /// <summary>The ids of what <paramref name="items"/> hang under and is not among them: read to head their groups.</summary>
    public static IReadOnlyList<int> HeadsToRead(IReadOnlyList<LinkedWorkItem> items, Func<string, bool> isStory)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(isStory);
        return [.. items
            .Where(i => !isStory(i.Snapshot.Type) && i.Snapshot.ParentId is not null)
            .Select(i => i.Snapshot.ParentId!.Value)
            .Where(id => items.All(i => i.Id != id))
            .Distinct()];
    }

    /// <summary>
    /// How many of <paramref name="ids"/> are not among the <paramref name="items"/> read, in words; null for none. Azure
    /// DevOps leaves one that was deleted, or that this person may not see, out of its answer without a word.
    /// </summary>
    public static string? NotShown(IReadOnlyList<int> ids, IReadOnlyList<LinkedWorkItem> items)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(items);
        var unread = ids.Except(items.Select(i => i.Id)).Count();
        return unread == 0 ? null
            : $"{WordText.Count(unread, unread == ids.Count ? "work item" : "more work item")} of these commits could not be read: deleted, or not shown to you.";
    }

    /// <summary>
    /// Folds <paramref name="linked"/> into groups: a story heads its group; a task, bug or any item whose parent is a
    /// story (found in <paramref name="linked"/> or <paramref name="parents"/>) goes under it; anything else stands alone.
    /// Groups by head id, children by id.
    /// </summary>
    /// <param name="linked">The items linked to the commits.</param>
    /// <param name="parents">Parents that are not among them.</param>
    /// <param name="isStory">Whether a type is on the level that heads a group.</param>
    public static IReadOnlyList<ContentsGroup> Fold(
        IReadOnlyList<LinkedWorkItem> linked, IReadOnlyDictionary<int, LinkedWorkItem> parents, Func<string, bool> isStory)
    {
        ArgumentNullException.ThrowIfNull(linked);
        ArgumentNullException.ThrowIfNull(parents);
        ArgumentNullException.ThrowIfNull(isStory);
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

    /// <summary>
    /// What a version's older-line patches did to its list: the ports it carries (fixes an older line's patch released
    /// first, ported to main), how many patches were checked, and every one that could be in its window and was not (past
    /// the cap, with no range, with no date read); or that the window itself is not known. Null when it is no
    /// <c>x.y.0</c> or none was in its window.
    /// </summary>
    public static string? EarlierText(VersionContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        if (contents.Earlier is not { } check)
        {
            return null;
        }

        if (check.WindowUnknown is { } why)
        {
            return $"Older lines' patches were not checked: {why}, so the window they were tagged in is not known. A fix one of them released may be listed here as new.";
        }

        if (check.Checked == 0 && check.NotChecked == 0)
        {
            return null;
        }

        var ports = contents.PortCount;
        var text = ports > 0
            ? (ports == 1
                ? "Also carries the port of 1 fix that an older line released first. "
                : $"Also carries the ports of {Number(ports)} fixes that older lines released first. ")
            : string.Empty;
        text += $"Checked against {Number(check.Checked)} {(check.Checked == 1 ? "patch" : "patches")} of older lines tagged in its window.";
        if (check.NotChecked > 0)
        {
            var parts = new List<string>(3);
            if (check.PastCap > 0)
            {
                parts.Add($"{Number(check.PastCap)} past the {Number(LoadVersionContents.MaxEarlierPatches)} read");
            }

            if (check.NoRange > 0)
            {
                parts.Add($"{Number(check.NoRange)} with no tag before it to compare with");
            }

            if (check.Undated > 0)
            {
                parts.Add($"{Number(check.Undated)} with no date read, which may be in it");
            }

            text += $" Not checked: {string.Join(", ", parts)}. A fix one of them released may be listed here as new.";
        }

        return text;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
