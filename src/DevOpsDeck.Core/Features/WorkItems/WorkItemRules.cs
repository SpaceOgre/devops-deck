using System.Collections.Frozen;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>How a work item sits in its sprint's list.</summary>
public enum WorkItemRowKind
{
    /// <summary>A story: the header of the tasks and bugs under it (shown even when it is not mine).</summary>
    Story,

    /// <summary>A task or bug under its story.</summary>
    Child,

    /// <summary>An item without a parent, or whose parent is not a story.</summary>
    Standalone,
}

/// <summary>One row of a sprint's work item list.</summary>
/// <param name="Item">The work item.</param>
/// <param name="Kind">How it sits in the list.</param>
/// <param name="IsContext">
/// Whether it is shown only as the header of rows that match a filter, not because it matches itself (it is left out
/// of a group's count). Always false without a filter.
/// </param>
/// <param name="StorySprint">
/// On a story that heads its tasks and bugs in a sprint other than its own (a story with children in two sprints heads
/// its group in both): the name of its own sprint, or <see cref="WorkItemRules.Backlog"/> when its iteration is none of the
/// team's sprints, so the row can say why it is here too; else null.
/// </param>
/// <param name="SprintLine">
/// On such a story, its own sprint as the pane's Sprint line says it (<see cref="WorkItemRules.SprintLine"/>), worked out
/// with every relevant sprint; null for any other row, whose own sprint is its group's.
/// </param>
public sealed record WorkItemEntry(
    WorkItemSnapshot Item, WorkItemRowKind Kind, bool IsContext = false, string? StorySprint = null, string? SprintLine = null);

/// <summary>How far a story's tasks and bugs are: <c>3/5 done</c>.</summary>
/// <param name="Done">Children whose state is in the Completed category.</param>
/// <param name="Total">Children whose state is not in the Removed category.</param>
public sealed record StoryProgress(int Done, int Total)
{
    /// <summary><c>3/5 done</c>.</summary>
    public string Text => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Done}/{Total} done");

    /// <summary><c>3/5</c>: the row's compact form when it is narrow.</summary>
    public string Compact => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Done}/{Total}");

    /// <summary>
    /// In words, for the badge's tooltip and accessible name. It says no more than every list can stand by: which children
    /// a list reads differs (a sprint's list has no other sprint's, none has what the person cannot see).
    /// </summary>
    public string Description =>
        $"{Done.ToString(System.Globalization.CultureInfo.InvariantCulture)} of {WordText.Count(Total, "child item")} done. "
        + "Only those read for this page count; removed items and items you cannot see do not.";
}

/// <summary>A relevant sprint and its rows.</summary>
/// <param name="Sprint">The sprint and its phase, if any.</param>
/// <param name="Entries">Its rows: each story followed by its children, then the items that stand alone.</param>
public sealed record WorkItemSection(SprintInPhase Sprint, IReadOnlyList<WorkItemEntry> Entries);

/// <summary>
/// How my work items group and what their states mean. Plain functions; where the rules come from is in
/// <c>docs/agents/work-items-sprints.md</c> ("Work items").
/// </summary>
public static class WorkItemRules
{
    /// <summary>
    /// The types that group tasks and bugs: the requirement level of the Agile (User Story), Scrum (Product Backlog
    /// Item) and CMMI (Requirement) processes.
    /// </summary>
    public static readonly FrozenSet<string> StoryTypes =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "User Story", "Product Backlog Item", "Requirement");

    public static bool IsStory(string type) => StoryTypes.Contains(type);

    /// <summary>
    /// Groups the items by sprint (in the order of <paramref name="sprints"/>), then by parent story: the stories in the
    /// team's backlog order (<see cref="WorkItemSnapshot.Order"/>, then id; one without a value last), each with its
    /// children (by id), then items that stand alone (by id). A story that is not mine but has children of mine is the
    /// header of its group. A sprint with nothing of mine has no rows.
    /// </summary>
    public static IReadOnlyList<WorkItemSection> Group(WorkItemList list, IReadOnlyList<SprintInPhase> sprints) =>
        Group(list, sprints, null);

    /// <summary>
    /// Groups as <see cref="Group(WorkItemList, IReadOnlyList{SprintInPhase})"/>, keeping only the items
    /// <paramref name="include"/> accepts (all when null): a story that is left out but has children that are kept is
    /// still their header, marked <see cref="WorkItemEntry.IsContext"/>. Which types are stories is
    /// <paramref name="isStory"/>'s to say (the team's own backlog levels, <see cref="TeamBacklog.IsRequirement"/>), else
    /// <see cref="IsStory"/>.
    /// </summary>
    public static IReadOnlyList<WorkItemSection> Group(
        WorkItemList list,
        IReadOnlyList<SprintInPhase> sprints,
        Func<WorkItemSnapshot, bool>? include,
        string? backlogIterationPath = null,
        Func<string, bool>? isStory = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(sprints);
        isStory ??= IsStory;
        var known = new Dictionary<int, WorkItemSnapshot>();
        foreach (var item in list.Parents.Concat(list.Items))
        {
            known[item.Id] = item;
        }

        var sections = new List<WorkItemSection>();
        foreach (var sprint in sprints)
        {
            var inSprint = list.Items
                .Where(i => string.Equals(i.IterationPath, sprint.Sprint.Path, StringComparison.OrdinalIgnoreCase))
                .Where(i => include is null || include(i))
                .OrderBy(i => i.Id)
                .ToList();
            var stories = new SortedDictionary<int, List<WorkItemSnapshot>>();
            var standalone = new List<WorkItemSnapshot>();
            foreach (var item in inSprint)
            {
                if (isStory(item.Type))
                {
                    _ = Children(stories, item.Id);
                }
                else if (item.ParentId is { } parentId && known.TryGetValue(parentId, out var parent) && isStory(parent.Type))
                {
                    Children(stories, parentId).Add(item);
                }
                else
                {
                    standalone.Add(item);
                }
            }

            var entries = new List<WorkItemEntry>();
            foreach (var (storyId, children) in stories.OrderBy(s => known[s.Key].Order ?? double.PositiveInfinity).ThenBy(s => s.Key))
            {
                var story = known[storyId];
                entries.Add(new WorkItemEntry(
                    story,
                    WorkItemRowKind.Story,
                    include is not null && !Included(story, sprint, include),
                    InSprint(story, sprint) ? null : SprintName(story, sprints, list.Sprints),
                    InSprint(story, sprint) ? null : SprintLine(story.IterationPath, sprints, list.Sprints, backlogIterationPath)));
                entries.AddRange(children.Select(c => new WorkItemEntry(c, WorkItemRowKind.Child)));
            }

            entries.AddRange(standalone.Select(s => new WorkItemEntry(s, WorkItemRowKind.Standalone)));
            sections.Add(new WorkItemSection(sprint, entries));
        }

        return sections;
    }

    /// <summary>
    /// How far <paramref name="storyId"/>'s tasks and bugs are, from every child of it in <paramref name="list"/> (in any
    /// relevant sprint, whatever a filter shows): done are those whose state's category is Completed, and those in the
    /// Removed category do not count. Null for a story with no such child. State names are never compared.
    /// </summary>
    public static StoryProgress? Progress(WorkItemList list, int storyId)
    {
        ArgumentNullException.ThrowIfNull(list);
        var done = 0;
        var total = 0;
        foreach (var child in list.Items.Where(i => i.ParentId == storyId))
        {
            var category = CategoryOf(StatesOf(list, child.Type), child.State);
            if (category == WorkItemStateCategory.Removed)
            {
                continue;
            }

            total++;
            if (category == WorkItemStateCategory.Completed)
            {
                done++;
            }
        }

        return total == 0 ? null : new StoryProgress(done, total);
    }

    /// <summary>
    /// The project <paramref name="item"/> is in when it is not <paramref name="project"/>, the connected one; else null.
    /// Such an item is read-only: the states, the team and the profile the app holds are the connected project's.
    /// </summary>
    public static string? OtherProjectOf(WorkItemSnapshot item, string project)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Project is { Length: > 0 } own && !string.Equals(own, project, StringComparison.OrdinalIgnoreCase) ? own : null;
    }

    /// <summary>Why another project's item cannot be changed, as the pane, a key and the palette say it.</summary>
    public static string OtherProjectReason(string project) =>
        $"This work item is in {project}. It is read-only here: open it in the browser to change it.";

    /// <summary>
    /// Why an item just read for a write is not changed: the project it is in, or that the answer named none
    /// (<paramref name="project"/> null), which counts as another one.
    /// </summary>
    public static string NotOwnReason(string? project) =>
        project is { Length: > 0 } named ? OtherProjectReason(named) : "Azure DevOps did not say which project it is in.";

    /// <summary>The type of <paramref name="item"/> in <paramref name="list"/>; null for another project's item.</summary>
    public static WorkItemTypeStates? TypeOfOwn(WorkItemList list, WorkItemSnapshot item, string project)
    {
        ArgumentNullException.ThrowIfNull(list);
        return OtherProjectOf(item, project) is null ? list.TypeOf(item.Type) : null;
    }

    /// <summary>The states <paramref name="type"/> allows, in workflow order; empty when they are not known.</summary>
    public static IReadOnlyList<WorkItemState> StatesOf(WorkItemList list, string type)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.TypeOf(type)?.States ?? [];
    }

    /// <summary>The category of <paramref name="state"/> among <paramref name="states"/>.</summary>
    public static WorkItemStateCategory CategoryOf(IReadOnlyList<WorkItemState> states, string state)
    {
        ArgumentNullException.ThrowIfNull(states);
        return states.FirstOrDefault(s => string.Equals(s.Name, state, StringComparison.OrdinalIgnoreCase))?.Category ?? WorkItemStateCategory.Unknown;
    }

    /// <summary>
    /// The status colour of a state's category, used when Azure DevOps gives the state no readable colour: in progress
    /// running, resolved waiting (to be verified), completed succeeded, else neutral.
    /// </summary>
    public static StatusKind Status(WorkItemStateCategory category) => category switch
    {
        WorkItemStateCategory.InProgress => StatusKind.Running,
        WorkItemStateCategory.Resolved => StatusKind.Waiting,
        WorkItemStateCategory.Completed => StatusKind.Succeeded,
        WorkItemStateCategory.Unknown or WorkItemStateCategory.Proposed or WorkItemStateCategory.Removed => StatusKind.Neutral,
    };

    /// <summary>
    /// The colour Azure DevOps gives <paramref name="state"/> among <paramref name="states"/>; null when the state is
    /// not listed or its colour is missing or unreadable (then <see cref="Status"/> of its category is shown).
    /// </summary>
    public static HexColour? ColourOf(IReadOnlyList<WorkItemState> states, string state)
    {
        ArgumentNullException.ThrowIfNull(states);
        return HexColour.Parse(states.FirstOrDefault(s => string.Equals(s.Name, state, StringComparison.OrdinalIgnoreCase))?.Color);
    }

    /// <summary>
    /// The colour Azure DevOps gives work item type <paramref name="type"/>; null when the type's states were not read
    /// or its colour is missing or unreadable (then the icon is neutral).
    /// </summary>
    public static HexColour? TypeColourOf(WorkItemList list, string type)
    {
        ArgumentNullException.ThrowIfNull(list);
        return HexColour.Parse(list.TypeOf(type)?.Color);
    }

    /// <summary>
    /// The state after <paramref name="current"/> in the type's workflow order, skipping removed states; null when it
    /// is the last one or the states are not known. What T ("next state") moves to.
    /// </summary>
    public static WorkItemState? NextState(IReadOnlyList<WorkItemState> states, string current)
    {
        ArgumentNullException.ThrowIfNull(states);
        var index = -1;
        for (var i = 0; i < states.Count; i++)
        {
            if (string.Equals(states[i].Name, current, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        return index < 0 ? null : states.Skip(index + 1).FirstOrDefault(s => s.Category != WorkItemStateCategory.Removed);
    }

    private static readonly FrozenDictionary<string, string> _typeIcons = new Dictionary<string, string>
    {
        ["Agent Note"] = "Icon.AgentNote",
        ["Bug"] = "Icon.Bug",
        ["Epic"] = "Icon.Epic",
        ["Feature"] = "Icon.Feature",
        ["Idea"] = "Icon.Idea",
        ["Issue"] = "Icon.Issue",
        ["Objective"] = "Icon.Objective",
        ["Task"] = "Icon.Task",
        ["Test Case"] = "Icon.TestCase",
        ["Test Plan"] = "Icon.TestPlan",
        ["Test Suite"] = "Icon.TestSuite",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The type's icon, or the generic work item icon for an unrecognised type.</summary>
    public static string IconKey(string type) =>
        IsStory(type) ? "Icon.Story" : _typeIcons.GetValueOrDefault(type, KindIcons.WorkItem);

    // A story counts as kept only in its own sprint; in another it heads its children there.
    private static bool Included(WorkItemSnapshot story, SprintInPhase sprint, Func<WorkItemSnapshot, bool> include) =>
        InSprint(story, sprint) && include(story);

    private static bool InSprint(WorkItemSnapshot item, SprintInPhase sprint) =>
        string.Equals(item.IterationPath, sprint.Sprint.Path, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a story's note says it is in when its iteration is none of the team's sprints: <c>Story in the backlog</c>.</summary>
    public const string Backlog = "the backlog";

    /// <summary>The work item pane's Sprint line for an iteration that is none of the team's sprints.</summary>
    public const string BacklogLine = "Backlog (no sprint)";

    /// <summary>
    /// The work item pane's Sprint line, from the item's own iteration (never the group it is listed in): a relevant
    /// sprint with its phase, if any (<c>Sprint 23 · test · 5 days left</c>, <c>Sprint 23, 5 days left</c>); another of the team's sprints (one that is over, or
    /// not yet relevant) by its name; <see cref="BacklogLine"/> for the project's root (a path with no <c>\</c>) or no path;
    /// any other path (another team's sprint, an iteration the team's sprints are not known for) shows its path below the
    /// project (<c>Mobile team\Sprint 7</c>, <see cref="IterationBelowProject"/>), so it is not taken for one of the team's.
    /// <paramref name="backlogIterationPath"/> is the team's backlog iteration (<see cref="TeamBacklog.BacklogIterationPath"/>,
    /// or null when it is not known yet): an item whose iteration equals it (ignoring case) shows <see cref="BacklogLine"/>,
    /// also when that iteration is below the project (<c>Sample Project\Web team</c>). Only equality counts: a path below it
    /// keeps its path, since it may be another team's sprint.
    /// </summary>
    public static string SprintLine(
        string? iterationPath, IEnumerable<SprintInPhase> relevant, IReadOnlyList<Sprint> teamSprints, string? backlogIterationPath = null)
    {
        ArgumentNullException.ThrowIfNull(relevant);
        ArgumentNullException.ThrowIfNull(teamSprints);
        if (iterationPath is not { Length: > 0 } path || !path.Contains('\\', StringComparison.Ordinal))
        {
            return BacklogLine;
        }

        return relevant.FirstOrDefault(s => string.Equals(s.Sprint.Path, path, StringComparison.OrdinalIgnoreCase)) is { } shown ? shown.Title
            : teamSprints.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)) is { } team ? team.Name
            : backlogIterationPath is { Length: > 0 } backlog && string.Equals(path, backlog, StringComparison.OrdinalIgnoreCase) ? BacklogLine
            : IterationBelowProject(path);
    }

    /// <summary>
    /// An iteration path without its project (the first part): <c>Mobile team\Sprint 7</c> for
    /// <c>Sample Project\Mobile team\Sprint 7</c>, so an iteration that is none of the team's is not mistaken for one of
    /// its sprints of the same name; the path itself when it has no parent.
    /// </summary>
    public static string IterationBelowProject(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var cut = path.IndexOf('\\', StringComparison.Ordinal);
        return cut < 0 || cut == path.Length - 1 ? path : path[(cut + 1)..];
    }

    // The name of an item's own sprint: a relevant sprint's, else one of the team's other sprints (one that is over, or
    // not yet shown) by its name; an iteration that is none of the team's sprints (the project's root, or another path)
    // is the backlog, and so is an item with no path (a review finding: such a story got no note at all).
    private static string? SprintName(WorkItemSnapshot item, IReadOnlyList<SprintInPhase> sprints, IReadOnlyList<Sprint> teamSprints) =>
        sprints.FirstOrDefault(s => InSprint(item, s)) is { } own ? own.Sprint.Name
        : item.IterationPath is not { Length: > 0 } path ? Backlog
        : teamSprints.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)) is { } team ? team.Name
        : Backlog;

    private static List<WorkItemSnapshot> Children(SortedDictionary<int, List<WorkItemSnapshot>> stories, int storyId)
    {
        if (!stories.TryGetValue(storyId, out var children))
        {
            children = [];
            stories[storyId] = children;
        }

        return children;
    }
}
