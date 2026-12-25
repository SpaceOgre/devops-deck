using System.Globalization;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>Where on the backlog a new story goes.</summary>
public enum StoryPlace
{
    Top,
    Bottom,
}

/// <summary>One choice of Place.</summary>
/// <param name="Place">Top or bottom.</param>
/// <param name="Name">How it is shown.</param>
public sealed record StoryPlaceOption(StoryPlace Place, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Someone a new story can be assigned to; <see cref="UniqueName"/> null is nobody.</summary>
/// <param name="Name">How the list shows them: <c>Nobody</c>, <c>Me</c>, a display name.</param>
/// <param name="UniqueName">What <c>System.AssignedTo</c> is set to.</param>
public sealed record StoryPerson(string Name, string? UniqueName)
{
    public override string ToString() => Name;
}

/// <summary>An open item a new story can be put under; <see cref="Id"/> 0 is none.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Type">Its type (<c>Feature</c>).</param>
/// <param name="Title">Its title.</param>
public sealed record StoryParent(int Id, string Type, string Title)
{
    public static StoryParent None { get; } = new(0, string.Empty, "None");

    public override string ToString() => Id == 0 ? Title : $"{Type} {Id.ToString(CultureInfo.InvariantCulture)} · {Title}";
}

/// <summary>
/// The first and last story of the backlog group (no sprint) when the form opened: what a new story is placed before or
/// after. Null ids: the group is empty.
/// </summary>
/// <param name="First">The first story's id.</param>
/// <param name="Last">The last story's id.</param>
/// <param name="MayHaveMore">The stories stopped at their cap, so the last one read may not be the last one.</param>
public sealed record BacklogEnds(int? First, int? Last, bool MayHaveMore = false);

/// <summary>What the new story form holds. Also what is kept when the form is closed without creating.</summary>
public sealed record StoryDraft(
    string Title = "",
    string? IterationPath = null,
    StoryPlace Place = StoryPlace.Top,
    StoryParent? Parent = null,
    string? AssigneeUniqueName = null,
    string Description = "",
    string AcceptanceCriteria = "")
{
    /// <summary>The people chosen in the two texts, by id: the texts hold only the ids. Null for nobody.</summary>
    public IReadOnlyDictionary<Guid, string>? People { get; init; }

    /// <summary>Whether something was typed: closing the form then keeps the draft.</summary>
    public bool HasText => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Description) || !string.IsNullOrWhiteSpace(AcceptanceCriteria);
}

/// <summary>The rules of New user story: what each field offers and the requests it becomes. Plain functions.</summary>
public static class NewStoryRules
{
    /// <summary>The longest title Azure DevOps takes (a String field).</summary>
    public const int MaxTitle = 255;

    /// <summary>The most parents offered.</summary>
    public const int MaxParents = 200;

    public const string DescriptionField = "System.Description";

    public const string AcceptanceCriteriaField = "Microsoft.VSTS.Common.AcceptanceCriteria";

    public const string PlaceOffSprint = "An item in a sprint is not placed on the backlog; the sprint lists it in backlog order.";

    public const string PlaceOffEmpty = "The backlog holds nothing to place it against.";

    public const string PlaceOffOrder = "The team's backlog configuration names no order field.";

    /// <summary>The type a new story gets: the team's default requirement type, else the first requirement type.</summary>
    public static string? TypeOf(TeamBacklog backlog)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        return backlog.RequirementTypes.FirstOrDefault(t => string.Equals(t, backlog.DefaultRequirementType, StringComparison.OrdinalIgnoreCase))
            ?? (backlog.RequirementTypes.Count > 0 ? backlog.RequirementTypes[0] : null);
    }

    /// <summary>The backlog first, then the current and coming sprints as Move to sprint offers them.</summary>
    public static IReadOnlyList<MoveTarget> WhereChoices(TeamBacklog backlog, IReadOnlyList<Sprint> sprints, DateOnly today, SprintRhythm rhythm)
    {
        var targets = MoveWorkItemToSprint.Targets(backlog, sprints, today, rhythm, null);
        return [.. targets.Where(t => t.IsBacklog), .. targets.Where(t => !t.IsBacklog)];
    }

    /// <summary>Nobody, me, then the others assigned to any item the page holds, by display name.</summary>
    public static IReadOnlyList<StoryPerson> People(string? me, IEnumerable<WorkItemSnapshot> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var people = new List<StoryPerson> { new("Nobody", null) };
        if (me is { Length: > 0 })
        {
            people.Add(new("Me", me));
        }

        people.AddRange(items
            .Where(i => i.AssignedToUniqueName is { Length: > 0 } name && !string.Equals(name, me, StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.AssignedToUniqueName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new StoryPerson(g.Select(i => i.AssignedTo).FirstOrDefault(n => n is { Length: > 0 }) ?? g.Key, g.Key))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
        return people;
    }

    /// <summary>
    /// The ends of the backlog group (no sprint), or of a portfolio level's items that have a place, from the whole list, not
    /// the filtered view.
    /// </summary>
    public static BacklogEnds Ends(BacklogList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var ids = list.Stories
            .Where(s => list.Level is null ? list.Backlog.InBacklog(s.IterationPath, list.Sprints) : BacklogRules.IsPlaced(s, list.Backlog))
            .Select(s => s.Id).ToList();
        return ids.Count == 0 ? new BacklogEnds(null, null, list.MayHaveMore) : new BacklogEnds(ids[0], ids[^1], list.MayHaveMore);
    }

    /// <summary>Why Place is off for a story in <paramref name="where"/>, or null when it can be chosen.</summary>
    public static string? PlaceOffReason(MoveTarget where, TeamBacklog backlog, BacklogEnds ends)
    {
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(backlog);
        ArgumentNullException.ThrowIfNull(ends);
        if (!where.IsBacklog)
        {
            return PlaceOffSprint;
        }

        return !LoadWorkItems.IsPlainReferenceName(backlog.OrderField) ? PlaceOffOrder
            : ends.First is null ? PlaceOffEmpty
            : null;
    }

    /// <summary>
    /// The reorder that places new item <paramref name="id"/>: before the first story (previous 0) or after the last
    /// (next 0), with the new item's own parent. Null when there is nothing to place it against.
    /// </summary>
    public static ReorderOperation? Placing(int id, int parentId, StoryPlace place, BacklogEnds ends)
    {
        ArgumentNullException.ThrowIfNull(ends);
        return (place, ends) switch
        {
            (StoryPlace.Top, { First: { } first }) => new ReorderOperation([id], parentId, 0, first),
            (StoryPlace.Bottom, { Last: { } last }) => new ReorderOperation([id], parentId, last, 0),
            (StoryPlace.Top or StoryPlace.Bottom, _) => null,
        };
    }

    /// <summary>
    /// The open items of the level above stories in the team's areas, newest changed first. Null when the configuration has
    /// no such level.
    /// </summary>
    public static string? ParentsWiql(TeamBacklog backlog, string areaClause, IReadOnlyList<WorkItemTypeStates>? typeStates = null)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        ArgumentNullException.ThrowIfNull(areaClause);
        if (backlog.ParentTypes is not { Count: > 0 } types)
        {
            return null;
        }

        var closed = backlog.ClosedStates(types, typeStates);
        var states = closed.Count == 0 ? string.Empty : $" AND [System.State] NOT IN ({string.Join(", ", closed.Select(WorkItemsClient.WiqlLiteral))})";
        return "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project "
            + $"AND [System.WorkItemType] IN ({string.Join(", ", types.Select(WorkItemsClient.WiqlLiteral))}){states}{areaClause} ORDER BY [System.ChangedDate] DESC";
    }

    /// <summary>
    /// The create's JSON Patch: title, area, iteration, assignee, each text with its Markdown format (only the texts that
    /// hold something), and the parent link.
    /// </summary>
    public static IReadOnlyList<JsonPatchOperation> Operations(
        StoryDraft draft, string areaField, string areaPath, string iterationPath, Uri? parent)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var operations = new List<JsonPatchOperation>
        {
            WorkItemsClient.FieldOperation("System.Title", draft.Title.Trim()),
            WorkItemsClient.FieldOperation(areaField, areaPath),
            WorkItemsClient.FieldOperation("System.IterationPath", iterationPath),
        };
        if (draft.AssigneeUniqueName is { Length: > 0 } assignee)
        {
            operations.Add(WorkItemsClient.FieldOperation("System.AssignedTo", assignee));
        }

        foreach (var (field, text) in new[] { (DescriptionField, draft.Description), (AcceptanceCriteriaField, draft.AcceptanceCriteria) })
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                operations.Add(WorkItemsClient.FieldOperation(field, text.ReplaceLineEndings("\n").Trim()));
                operations.Add(WorkItemsClient.MarkdownOperation(field));
            }
        }

        if (parent is not null)
        {
            operations.Add(WorkItemsClient.ParentOperation(parent));
        }

        return operations;
    }
}
