using System.Text.Json.Serialization;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A team's settings (<c>{project}/{team}/_apis/work/teamsettings</c>, Teamsettings - Get 7.1): the iteration the team's
/// backlog sits in and where new work goes. Only what the app reads is kept.
/// </summary>
/// <param name="BacklogIteration">
/// The backlog iteration: "only work items assigned to an iteration equal to or under this backlog iteration appear in the
/// team's backlogs and boards" (Microsoft's docs). Its <c>path</c> is relative to the project (<c>""</c> for the root in
/// the documented sample).
/// </param>
/// <param name="DefaultIteration">The iteration new work items go to (unread by the app; kept for the docs).</param>
/// <param name="DefaultIterationMacro">The macro, when the default follows one (<c>@currentIteration</c>).</param>
/// <param name="BugsBehavior">Where bugs sit: <c>off</c>, <c>asRequirements</c> or <c>asTasks</c>, as sent.</param>
public sealed record TeamSetting(
    TeamSettingsIteration? BacklogIteration,
    TeamSettingsIteration? DefaultIteration,
    string? DefaultIterationMacro,
    string? BugsBehavior);

/// <summary>
/// A team's backlog configuration (<c>{project}/{team}/_apis/work/backlogconfiguration</c>, Backlog Configuration - Get):
/// its levels with their work item types (already the team's: the bugs setting moves Bug between the requirement and
/// task levels), the fields by role (the order field) and each type's states by category.
/// </summary>
/// <param name="BacklogFields">The fields by role: <c>typeFields["Order"]</c> is the backlog order field.</param>
/// <param name="BugsBehavior">Where bugs sit: <c>off</c>, <c>asRequirements</c> or <c>asTasks</c>, as sent.</param>
/// <param name="RequirementBacklog">The requirement level (stories, product backlog items, requirements).</param>
/// <param name="TaskBacklog">The task level.</param>
/// <param name="PortfolioBacklogs">The portfolio levels (features, epics).</param>
/// <param name="WorkItemTypeMappedStates">Each type's states and the category each maps to.</param>
/// <param name="HiddenBacklogs">The ids of the levels the team hides.</param>
public sealed record BacklogConfiguration(
    BacklogFields? BacklogFields,
    string? BugsBehavior,
    BacklogLevelConfiguration? RequirementBacklog,
    BacklogLevelConfiguration? TaskBacklog,
    IReadOnlyList<BacklogLevelConfiguration>? PortfolioBacklogs,
    IReadOnlyList<WorkItemTypeStateInfo>? WorkItemTypeMappedStates,
    IReadOnlyList<string>? HiddenBacklogs = null);

/// <summary>The backlog's fields by role.</summary>
/// <param name="TypeFields">Role (<c>Order</c>, <c>Effort</c>, <c>RemainingWork</c>, <c>Activity</c>) to field reference name.</param>
public sealed record BacklogFields(IReadOnlyDictionary<string, string>? TypeFields)
{
    /// <summary>The reference name of the field the backlog is ordered by; null when the configuration names none.</summary>
    public string? OrderField => FieldOf("Order");

    /// <summary>The field that holds an item's estimate (story points, effort, size); null when none is named.</summary>
    public string? EffortField => FieldOf("Effort");

    /// <summary>The field that holds a task's remaining work; null when none is named.</summary>
    public string? RemainingWorkField => FieldOf("RemainingWork");

    private string? FieldOf(string role) =>
        TypeFields?.FirstOrDefault(f => string.Equals(f.Key, role, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } field ? field : null;
}

/// <summary>One backlog level (Backlogs - List's <c>BacklogLevelConfiguration</c>).</summary>
/// <param name="Id">The level's category (<c>Microsoft.RequirementCategory</c>).</param>
/// <param name="Name">Its name (<c>Stories</c>).</param>
/// <param name="WorkItemTypes">The types on it.</param>
/// <param name="Rank">The level's rank: higher sits above (the task level is lowest).</param>
/// <param name="DefaultWorkItemType">The type a new item on this level gets.</param>
/// <param name="IsHidden">Whether the team hides the level.</param>
/// <param name="ColumnFields">The level's columns, each with its field and that field's name.</param>
public sealed record BacklogLevelConfiguration(
    string? Id,
    string? Name,
    IReadOnlyList<WorkItemTypeReference>? WorkItemTypes,
    int? Rank = null,
    WorkItemTypeReference? DefaultWorkItemType = null,
    bool? IsHidden = null,
    IReadOnlyList<BacklogColumn>? ColumnFields = null);

/// <summary>One column of a backlog level (<c>BacklogColumn</c>).</summary>
/// <param name="ColumnFieldReference">The field it shows.</param>
public sealed record BacklogColumn(WorkItemFieldName? ColumnFieldReference);

/// <summary>A field by its reference name and the name people read (<c>WorkItemFieldReference</c>).</summary>
/// <param name="Name">The name (<c>Story Points</c>).</param>
/// <param name="ReferenceName">The reference name (<c>Microsoft.VSTS.Scheduling.StoryPoints</c>).</param>
public sealed record WorkItemFieldName(string? Name, string? ReferenceName);

/// <summary>A work item type by name.</summary>
/// <param name="Name">The type's name (<c>User Story</c>).</param>
public sealed record WorkItemTypeReference(string? Name);

/// <summary>A type's states and the category each maps to (<c>Proposed</c>, <c>InProgress</c>, <c>Resolved</c>, <c>Completed</c>, <c>Removed</c>).</summary>
/// <param name="WorkItemTypeName">The type.</param>
/// <param name="States">State name to category name.</param>
public sealed record WorkItemTypeStateInfo(string? WorkItemTypeName, IReadOnlyDictionary<string, string>? States);

/// <summary>The body of Reorder Backlog Work Items and Reorder Iteration Work Items (<c>workitemsorder</c>).</summary>
/// <param name="Ids">The items moved.</param>
/// <param name="ParentId">Their parent, 0 for none.</param>
/// <param name="PreviousId">The item that will be before them, 0 for the beginning of the list.</param>
/// <param name="NextId">The item that will be after them, 0 for the end of the list.</param>
/// <param name="IterationPath">
/// The sprint's path: "only used when we reorder from the Iteration Backlog" (Microsoft), so sent only there.
/// </param>
public sealed record ReorderOperation(
    IReadOnlyList<int> Ids,
    int ParentId,
    int PreviousId,
    int NextId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IterationPath = null);

/// <summary>A relation as a create's JSON Patch adds it.</summary>
/// <param name="Rel">The relation type.</param>
/// <param name="Url">The target.</param>
public sealed record WorkItemLinkValue(string Rel, string Url);
