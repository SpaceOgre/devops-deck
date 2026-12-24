using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One group of the Backlog view: the backlog itself, or one current or coming sprint.</summary>
/// <param name="Key">The group's key: <see cref="BacklogRules.BacklogKey"/>, or the sprint's id.</param>
/// <param name="Title">The header: <c>Backlog</c>, <c>Sprint 24 · development · 14 days left · 14 Dec – 1 Jan</c>, <c>Sprint 25 · coming · 28 Dec – 15 Jan</c>.</param>
/// <param name="IsBacklog">Whether it is the backlog (stories in no sprint).</param>
/// <param name="IsCurrent">Whether it is a sprint running today (open by default, as the backlog is).</param>
/// <param name="Sprint">The sprint, for a sprint's group; null for the backlog.</param>
/// <param name="Entries">Each story in backlog order, followed by its tasks and bugs by id.</param>
/// <param name="Count">The stories it holds that match (a story shown only for its matching children is not counted).</param>
/// <param name="Name">The group's name alone: <c>Backlog</c>, <c>Sprint 25</c>.</param>
/// <param name="IsUndated">Whether it is one of the team's iterations with no dates (listed after the dated ones).</param>
/// <param name="CountNote">What its count is of, on a portfolio level's group (<c>5 open</c>); null: the count says enough.</param>
public sealed record BacklogSection(
    string Key,
    string Title,
    bool IsBacklog,
    bool IsCurrent,
    SprintInPhase? Sprint,
    IReadOnlyList<WorkItemEntry> Entries,
    int Count,
    string Name,
    bool IsUndated = false,
    string? CountNote = null)
{
    /// <summary>Whether it is a group of a portfolio level, which has no sprints (<see cref="IsBacklog"/> is then true too).</summary>
    public bool IsLevel => CountNote is not null;
}

/// <summary>One row the Backlog view shows: a story with whether it folds and is open, or a task or bug of an open story.</summary>
/// <param name="Entry">The story or child.</param>
/// <param name="CanFold">On a story: whether it has tasks or bugs to show (the chevron); false on a child.</param>
/// <param name="IsOpen">On a story: whether its tasks and bugs are shown.</param>
/// <param name="IsForced">
/// On a story: open whatever the user chose, because the filter matched a task or bug under it, or (Mine) it is listed only
/// for a task or bug of mine; its chevron cannot close it while that holds.
/// </param>
public sealed record BacklogRow(WorkItemEntry Entry, bool CanFold, bool IsOpen, bool IsForced);

/// <summary>
/// How the Backlog view groups what <see cref="LoadBacklog"/> read: the backlog (stories in no sprint, per the team's
/// backlog iteration), then the current sprints and the coming ones by start date; sprints that are over are not shown.
/// In each, the stories keep the backlog's order and each is followed by its children. Plain functions.
/// </summary>
public static class BacklogRules
{
    /// <summary>The backlog group's key.</summary>
    public const string BacklogKey = "backlog";

    /// <summary>The key of a portfolio level's items without a value of the order field.</summary>
    public const string UnplacedKey = "unplaced";

    /// <summary>The key of a portfolio level's completed and removed items.</summary>
    public const string FinishedKey = "finished";

    /// <summary>
    /// The groups, with only the items <paramref name="include"/> keeps (all when null): a story that is left out but has
    /// children that are kept stays as their header, marked <see cref="WorkItemEntry.IsContext"/>. <paramref name="rhythm"/>
    /// is only for the words of a sprint's title.
    /// </summary>
    public static IReadOnlyList<BacklogSection> Group(BacklogList list, DateOnly today, SprintRhythm rhythm, Func<WorkItemSnapshot, bool>? include)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(rhythm);
        if (list.Level is { } level)
        {
            return GroupLevel(list, level, include);
        }

        var childrenOf = list.Children
            .Where(c => c.ParentId is not null)
            .GroupBy(c => c.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).ToList());
        var sections = new List<BacklogSection>
        {
            Section(BacklogKey, "Backlog", "Backlog", true, true, null, list.Stories.Where(s => list.Backlog.InBacklog(s.IterationPath, list.Sprints)), childrenOf, include),
        };

        var phases = SprintPhaseRules.Relevant(list.Sprints, today, rhythm.WithoutReleasing);
        foreach (var sprint in Shown(list.Sprints, today))
        {
            var start = SprintPhaseRules.Day(sprint.Start!.Value);
            var finish = SprintPhaseRules.Day(sprint.Finish!.Value);
            var phase = phases.FirstOrDefault(p => p.Sprint.Id == sprint.Id);
            var dates = $"{start.ToString("d MMM", CultureInfo.InvariantCulture)} – {finish.ToString("d MMM", CultureInfo.InvariantCulture)}";
            var title = phase is not null ? $"{phase.Title} · {dates}" : $"{sprint.Name} · coming · {dates}";
            var stories = list.Stories.Where(s => string.Equals(s.IterationPath, sprint.Path, StringComparison.OrdinalIgnoreCase));
            sections.Add(Section(KeyOf(sprint), title, sprint.Name, false, phase is not null, phase, stories, childrenOf, include));
        }

        // A selected iteration with no dates is none of the above and not the backlog: its stories get a group after the
        // dated ones (closed until opened), so they show somewhere. Only one that holds a story is listed.
        foreach (var sprint in list.Sprints.Where(s => s.Start is null || s.Finish is null).OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            var stories = list.Stories.Where(s => string.Equals(s.IterationPath, sprint.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            if (stories.Count > 0)
            {
                sections.Add(Section(KeyOf(sprint), $"{sprint.Name} · no dates", sprint.Name, false, false, null, stories, childrenOf, include) with { IsUndated = true });
            }
        }

        return sections;
    }

    // A portfolio level: one list in backlog order, whatever iteration its items are in; then those without a place by id;
    // then, when they were read, the finished ones.
    private static List<BacklogSection> GroupLevel(BacklogList list, BacklogLevel level, Func<WorkItemSnapshot, bool>? include)
    {
        BacklogSection Of(string key, string title, string note, IEnumerable<WorkItemSnapshot> items) =>
            Section(key, title, title, true, true, null, items, [], include) with { CountNote = note };
        var sections = new List<BacklogSection> { Of(BacklogKey, level.Name, "open", list.Stories.Where(s => IsPlaced(s, list.Backlog))) };
        var unplaced = Of(UnplacedKey, "Not placed yet", ", newest last", list.Stories.Where(s => !IsPlaced(s, list.Backlog)).OrderBy(s => s.Id));
        if (unplaced.Entries.Count > 0)
        {
            sections.Add(unplaced);
        }

        if (list.Finished is { } finished && FinishedWords(list) is { Length: > 0 } words)
        {
            sections.Add(Of(FinishedKey, WordText.Capital(words), list.FinishedMayHaveMore ? ", those changed last" : string.Empty, finished));
        }

        return sections;
    }

    /// <summary>Whether <paramref name="item"/> has a place in the backlog's order; every item has when the team orders by no field.</summary>
    public static bool IsPlaced(WorkItemSnapshot item, TeamBacklog backlog)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(backlog);
        return item.Order is not null || !LoadWorkItems.IsPlainReferenceName(backlog.OrderField);
    }

    /// <summary>The completed and removed states of the listed level's own types, in words: <c>approved and rejected</c>; empty without any.</summary>
    public static string FinishedWords(BacklogList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return WordText.Join([.. list.Backlog.ClosedStates(list.Backlog.RequirementTypes, list.States).Select(s => s.ToLowerInvariant())]);
    }

    /// <summary>
    /// The note on a portfolio level's row: its parent, on whichever level that is (<c>in Billing revamp</c>, or its id when
    /// it could not be read); null without one.
    /// </summary>
    public static string? ParentNote(WorkItemSnapshot item, WorkItemList list)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(list);
        return item.ParentId is not { } id ? null
            : list.Items.Concat(list.Parents).FirstOrDefault(p => p.Id == id) is { Title.Length: > 0 } parent ? $"in {parent.Title}"
            : $"in {id.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>A sprint's group key.</summary>
    public static string KeyOf(Sprint sprint)
    {
        ArgumentNullException.ThrowIfNull(sprint);
        return sprint.Id.ToString("N", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The note on a row of the backlog group whose iteration is not the backlog iteration itself: an item under it in an
    /// iteration that is none of the team's (another team's sprint, a sprint the team no longer selects) counts as backlog,
    /// so the row says where it is (<c>In Mobile team\Sprint 7</c>, the path below the backlog iteration) and is not
    /// mistaken for unplanned. Null for an item in the backlog iteration itself, or with no path.
    /// </summary>
    public static string? IterationNote(WorkItemSnapshot item, TeamBacklog backlog)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(backlog);
        if (item.IterationPath is not { Length: > 0 } path || string.Equals(path, backlog.BacklogIterationPath, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var prefix = backlog.BacklogIterationPath + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? $"In {path[prefix.Length..]}" : $"In {path}";
    }

    /// <summary>The sprints the view shows: dated, not over (current or coming), by start date.</summary>
    public static IReadOnlyList<Sprint> Shown(IReadOnlyList<Sprint> sprints, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sprints);
        return [.. sprints
            .Where(s => s.Start is not null && s.Finish is not null)
            .Where(s => SprintPhaseRules.Day(s.Finish!.Value) >= today && SprintPhaseRules.Day(s.Finish!.Value) >= SprintPhaseRules.Day(s.Start!.Value))
            .OrderBy(s => s.Start)
            .ThenBy(s => s.Name, StringComparer.Ordinal)];
    }

    /// <summary>The count line: <c>11 items: 5 on the backlog, 6 in current and coming sprints. …</c>; null on a portfolio level, whose headers count.</summary>
    public static string? CountText(IReadOnlyList<BacklogSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.Any(s => s.IsLevel))
        {
            return null;
        }

        var backlog = sections.Where(s => s.IsBacklog).Sum(s => s.Count);
        var sprints = sections.Where(s => !s.IsBacklog && !s.IsUndated).Sum(s => s.Count);
        var undated = sections.Where(s => s.IsUndated).Sum(s => s.Count);
        var total = backlog + sprints + undated;
        var noDates = undated == 0 ? string.Empty : $", {undated.ToString(CultureInfo.InvariantCulture)} in sprints with no dates";
        return $"{WordText.Count(total, "item")}: {backlog.ToString(CultureInfo.InvariantCulture)} on the backlog, {sprints.ToString(CultureInfo.InvariantCulture)} in current and coming sprints{noDates}. Completed and removed ones are not listed.";
    }

    /// <summary>
    /// The rows a group shows: every story, collapsed unless <paramref name="open"/> holds it, each open one followed by
    /// its tasks and bugs. With a filter on (<paramref name="filtered"/>) a story whose task or bug matched shows open down
    /// to the matches, and a story listed only for a child (Mine: a child of mine, <see cref="WorkItemEntry.IsContext"/>)
    /// shows open down to that child; the user's choice comes back when the filter goes.
    /// </summary>
    public static IReadOnlyList<BacklogRow> Rows(IReadOnlyList<WorkItemEntry> entries, IReadOnlySet<int> open, bool filtered)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(open);
        var rows = new List<BacklogRow>();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Kind != WorkItemRowKind.Story)
            {
                // A child without its story ahead of it (none is listed so): shown as it is.
                rows.Add(new BacklogRow(entry, false, false, false));
                continue;
            }

            var children = new List<WorkItemEntry>();
            while (i + 1 < entries.Count && entries[i + 1].Kind == WorkItemRowKind.Child)
            {
                children.Add(entries[++i]);
            }

            var canFold = children.Count > 0;
            var forced = canFold && (filtered || entry.IsContext);
            var isOpen = canFold && (forced || open.Contains(entry.Item.Id));
            rows.Add(new BacklogRow(entry, canFold, isOpen, forced));
            if (isOpen)
            {
                rows.AddRange(children.Select(c => new BacklogRow(c, false, false, false)));
            }
        }

        return rows;
    }

    private static BacklogSection Section(
        string key,
        string title,
        string name,
        bool isBacklog,
        bool isCurrent,
        SprintInPhase? sprint,
        IEnumerable<WorkItemSnapshot> stories,
        Dictionary<int, List<WorkItemSnapshot>> childrenOf,
        Func<WorkItemSnapshot, bool>? include)
    {
        var entries = new List<WorkItemEntry>();
        var count = 0;
        foreach (var story in stories)
        {
            var children = childrenOf.TryGetValue(story.Id, out var all) ? all : [];
            var kept = include is null ? children : [.. children.Where(include)];
            var storyKept = include is null || include(story);
            if (!storyKept && kept.Count == 0)
            {
                continue;
            }

            if (storyKept)
            {
                count++;
            }

            entries.Add(new WorkItemEntry(story, WorkItemRowKind.Story, !storyKept));
            entries.AddRange(kept.Select(c => new WorkItemEntry(c, WorkItemRowKind.Child)));
        }

        return new BacklogSection(key, title, isBacklog, isCurrent, sprint, entries, count, name);
    }
}
