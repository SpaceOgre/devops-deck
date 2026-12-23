using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A work item's update as the dialog describes it: the request <see cref="WorkItemsClient.UpdateAsync"/> sends.</summary>
internal static class WorkItemPatch
{
    public static WriteRequest Request(ActiveConnection connection, int id, IReadOnlyList<JsonPatchOperation> patch)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return WriteRequest.Json(
            connection.Http,
            "PATCH",
            WorkItemsClient.WorkItemPath(id),
            patch,
            AdoJsonContext.Default.IReadOnlyListJsonPatchOperation,
            contentType: AdoHttp.JsonPatchMediaType);
    }
}
