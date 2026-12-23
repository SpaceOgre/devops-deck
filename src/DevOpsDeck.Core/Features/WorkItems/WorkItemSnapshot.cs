using System.Globalization;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Sprints;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A work item as the slice keeps it (cached as JSON; never the DTO).</summary>
/// <param name="Id">The work item id.</param>
/// <param name="Rev">The revision it was read at; updates test it so a stale edit fails.</param>
/// <param name="Type">The type: <c>Task</c>, <c>Bug</c>, <c>User Story</c>.</param>
/// <param name="Title">The title.</param>
/// <param name="State">The state name.</param>
/// <param name="AssignedToId">The assignee's identity id, null when unassigned.</param>
/// <param name="AssignedTo">The assignee's display name, null when unassigned.</param>
/// <param name="IterationPath">The iteration path (<c>Project\Sprint 12</c>).</param>
/// <param name="ParentId">The parent's id, null without one.</param>
/// <param name="ChangedAt">When it last changed.</param>
/// <param name="Description">The description as plain text (converted from Azure DevOps's HTML).</param>
/// <param name="IsMine">Whether it is assigned to the signed-in user.</param>
/// <param name="AssignedToDescriptor">
/// The assignee's subject descriptor, what their picture is read by; null when unassigned, not sent or cached before it
/// was kept.
/// </param>
/// <param name="ChangedById">
/// Who made the last change (<c>System.ChangedBy</c>), so assigning an item to myself never notifies me; null when not
/// sent or cached before it was read.
/// </param>
/// <param name="Deployed">
/// What its environment fields say (<see cref="WorkItemEnvironmentFields"/>), in the profile's promotion order: each
/// environment whose field has text, with the run or version a deploy step wrote; null when the profile names no
/// field, none has text, or the item was cached before they were read (the list's next refresh, at once when its page
/// shows, reads them).
/// </param>
/// <param name="HasAssignee">
/// Whether the read had an assignee (the <c>System.AssignedTo</c> identity present, whatever it held); null when cached
/// before it was kept, then <see cref="IsAssigned"/> goes by the other assignee fields.
/// </param>
/// <param name="AssignedToUniqueName">
/// The assignee's unique (sign-in) name, what an assignment is sent with: Undo of Assign to me gives the item back to them
/// by it. Null when unassigned, not sent, or cached before it was kept (Assign to me then asks first).
/// </param>
/// <param name="Order">
/// Its value of the backlog's order field (lower first), by which the lists order stories; null when the item has none,
/// the field's name was not known when it was read, or it was cached before this was read.
/// </param>
/// <param name="Project">
/// The name of the project it is in (<c>System.TeamProject</c>); null when not sent or cached before it was read (a list's
/// items are the connected project's by their query; every write checks again).
/// </param>
public sealed record WorkItemSnapshot(
    int Id,
    int Rev,
    string Type,
    string Title,
    string State,
    Guid? AssignedToId,
    string? AssignedTo,
    string? IterationPath,
    int? ParentId,
    DateTimeOffset? ChangedAt,
    string Description,
    bool IsMine,
    string? AssignedToDescriptor = null,
    Guid? ChangedById = null,
    IReadOnlyList<DeployedField>? Deployed = null,
    string? AssignedToUniqueName = null,
    bool? HasAssignee = null,
    double? Order = null,
    string? Project = null)
{
    /// <summary>
    /// Whether it is assigned to someone: the read said so, else any assignee field has a value. "Nobody" is decided on the
    /// identity's presence, never on its display name alone (an identity without a display name is still someone).
    /// </summary>
    [JsonIgnore]
    public bool IsAssigned => HasAssignee ?? (AssignedToId is not null || AssignedTo is not null || AssignedToDescriptor is not null || AssignedToUniqueName is not null);

    /// <summary>The type and id, as the app names a work item: <c>Task 4211</c>.</summary>
    [JsonIgnore]
    public string Name => $"{Type} {Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>What an action on it is about, as its dialog says it: <c>Task 4211 · Export as CSV</c>.</summary>
    [JsonIgnore]
    public string About => $"{Name} · {Title}";
}

/// <summary>An environment a work item's field says it reached (<see cref="WorkItemSnapshot.Deployed"/>).</summary>
/// <param name="Environment">The environment's name, as the profile writes it.</param>
/// <param name="Field">The field it was read from (<c>Custom.OnTest</c>).</param>
/// <param name="Value">The text written: the run or version that first brought the item there.</param>
/// <param name="Colour">The profile's colour of the environment as written (<c>#E07B39</c>), or null.</param>
public sealed record DeployedField(string Environment, string Field, string Value, string? Colour = null);

/// <summary>A state's category, as Azure DevOps groups states across processes.</summary>
public enum WorkItemStateCategory
{
    Unknown,
    Proposed,
    InProgress,
    Resolved,
    Completed,
    Removed,
}

/// <summary>A state a work item type allows.</summary>
/// <param name="Name">The state name.</param>
/// <param name="Category">Its category.</param>
/// <param name="Color">
/// Its colour as Azure DevOps sends it (hex, <c>007acc</c>), unchecked; null when it sent none, and in snapshots cached
/// before colours were kept. <see cref="WorkItemRules.ColourOf"/> reads it.
/// </param>
public sealed record WorkItemState(string Name, WorkItemStateCategory Category, string? Color = null);

/// <summary>The states one work item type allows, in workflow order, and the type's own colour.</summary>
/// <param name="Type">The type.</param>
/// <param name="States">Its states.</param>
/// <param name="Color">
/// The type's colour as Azure DevOps sends it (hex without <c>#</c>, <c>009CCC</c>), or null when it gives none.
/// </param>
/// <param name="Version">
/// What this entry holds (<see cref="CurrentVersion"/>). An entry cached before the type's colour was read has none
/// (reads as 0): <see cref="WorkItemStatesCache"/> reads it again instead of showing every type without its colour for
/// up to a day.
/// </param>
public sealed record WorkItemTypeStates(string Type, IReadOnlyList<WorkItemState> States, string? Color = null, int Version = 0)
{
    /// <summary>
    /// The meaning of a cached entry: bump it whenever what an entry holds changes, so entries cached before are read
    /// again. 1: the type's colour is read with its states (<c>wit/workitemtypes/{type}</c>).
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>Whether it holds what this version of the app reads (the same idea as the pipeline runs' stage version).</summary>
    [JsonIgnore]
    public bool IsCurrent => Version == CurrentVersion;
}

/// <summary>What one refresh of the work items reads: the sprints, my items (or the team's) in the relevant ones, their parents and the states of their types.</summary>
/// <param name="Sprints">Every team iteration, so phases can be worked out again for today.</param>
/// <param name="Items">My work items (or the team's) in the relevant sprints.</param>
/// <param name="Parents">Parents of those items that are not among them (stories assigned to others, or in other sprints).</param>
/// <param name="States">The states of every type in <paramref name="Items"/> and <paramref name="Parents"/>.</param>
/// <param name="MayHaveMore">
/// The query stopped at its cap (the team's items, <see cref="LoadWorkItems.MaxTeamItems"/>): more may exist. Always
/// false for my items, and in snapshots cached before it was kept.
/// </param>
/// <param name="OrderField">
/// The backlog order field this read asked for, so the next read can ask for it before the team's backlog settings are
/// read (home's list at start-up); null when it was not known.
/// </param>
public sealed record WorkItemList(
    IReadOnlyList<Sprint> Sprints,
    IReadOnlyList<WorkItemSnapshot> Items,
    IReadOnlyList<WorkItemSnapshot> Parents,
    IReadOnlyList<WorkItemTypeStates> States,
    bool MayHaveMore = false,
    string? OrderField = null)
{
    public static WorkItemList Empty { get; } = new([], [], [], []);

    /// <summary>What was read of work item type <paramref name="name"/> (ignoring case), its states and colour; null when it was not read.</summary>
    public WorkItemTypeStates? TypeOf(string name) => States.FirstOrDefault(s => string.Equals(s.Type, name, StringComparison.OrdinalIgnoreCase));
}

// Enums as names, as in every cache context, so a renumbered enum never misreads a cached snapshot. Numbers written
// before still read; a payload that does not read at all is dropped and fetched again.
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkItemList))]
[JsonSerializable(typeof(WorkItemTypeStates))]
internal sealed partial class WorkItemsJsonContext : JsonSerializerContext;
