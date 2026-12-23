namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// A work item field as Fields - List gives it (<c>WorkItemField2</c>); only what a pick list shows is read.
/// </summary>
/// <param name="ReferenceName">The field's reference name (<c>Custom.OnTest</c>): what a profile stores.</param>
/// <param name="Name">The field's friendly name (<c>Deployed Test</c>).</param>
/// <param name="Type">Its type as Azure DevOps names it (<c>string</c>, <c>dateTime</c>, <c>boolean</c>), or null.</param>
/// <param name="ReadOnly">Whether the field cannot be set (a system field such as <c>System.Id</c>).</param>
public sealed record WorkItemFieldInfo(string? ReferenceName, string? Name, string? Type = null, bool? ReadOnly = null);
