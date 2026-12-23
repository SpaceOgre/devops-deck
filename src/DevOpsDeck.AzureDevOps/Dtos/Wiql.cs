namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The body of <c>POST {project}/_apis/wit/wiql</c>.</summary>
/// <param name="Query">The WIQL text.</param>
public sealed record WiqlQuery(string Query);

/// <summary>The answer of a flat WIQL query: the matching work items, ids only.</summary>
/// <param name="WorkItems">The work items, in the query's order.</param>
public sealed record WiqlResult(IReadOnlyList<WorkItemReference>? WorkItems);

/// <summary>A work item by id, as a query returns it.</summary>
/// <param name="Id">The work item id.</param>
/// <param name="Url">Its REST URL.</param>
public sealed record WorkItemReference(int Id, string? Url);

/// <summary>The body of <c>POST _apis/wit/workitemsbatch</c>: at most 200 ids.</summary>
/// <param name="Ids">The ids.</param>
/// <param name="Fields">The fields to return (reference names).</param>
/// <param name="ErrorPolicy"><c>omit</c>: an id that does not exist or cannot be read comes back as null instead of failing the batch.</param>
public sealed record WorkItemBatchRequest(IReadOnlyList<int> Ids, IReadOnlyList<string>? Fields, string? ErrorPolicy)
{
    /// <summary>
    /// <c>$expand</c>: <c>relations</c> adds each work item's links. Sent without <see cref="Fields"/>: Azure DevOps refuses
    /// the two together (assumed; the 7.1 page does not say). Left out when null.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("$expand")]
    public string? Expand { get; init; }
}

/// <summary>A state of a work item type, from <c>wit/workitemtypes/{type}/states</c>, in workflow order.</summary>
/// <param name="Name">The state name (<c>Active</c>).</param>
/// <param name="Color">Its colour as hex without <c>#</c> (<c>007acc</c>).</param>
/// <param name="Category"><c>Proposed</c>, <c>InProgress</c>, <c>Resolved</c>, <c>Completed</c> or <c>Removed</c>.</param>
public sealed record WorkItemStateColor(string Name, string? Color, string? Category);

/// <summary>A work item type, from <c>wit/workitemtypes/{type}</c>; only the fields the app reads.</summary>
/// <param name="Name">The type name (<c>User Story</c>).</param>
/// <param name="Color">Its colour as hex without <c>#</c> (<c>009CCC</c>); a process may leave it out.</param>
/// <param name="Icon">Its icon (<c>icon_insect</c>); the app draws its own icons and does not use it.</param>
public sealed record WorkItemTypeInfo(string? Name, string? Color, WorkItemTypeIcon? Icon);

/// <summary>A work item type's icon.</summary>
/// <param name="Id">The icon's id (<c>icon_book</c>).</param>
/// <param name="Url">Where Azure DevOps serves it.</param>
public sealed record WorkItemTypeIcon(string? Id, string? Url);
