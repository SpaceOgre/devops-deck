using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>What the direct work item writes (Assign to me, a state change, their Undo) share.</summary>
internal static class WorkItemUndo
{
    /// <summary>
    /// Sends <paramref name="patch"/>. A failure runs <paramref name="refresh"/> before it is reported: the row may hold a
    /// revision someone else has changed since, and the next try must start from what is there now.
    /// </summary>
    public static async Task<WorkItem> UpdateAsync(
        ActiveConnection connection,
        int id,
        IReadOnlyList<JsonPatchOperation> patch,
        Action? refresh,
        CancellationToken cancellationToken)
    {
        try
        {
            return await connection.WorkItems.UpdateAsync(id, patch, cancellationToken);
        }
        catch (Exception)
        {
            refresh?.Invoke();
            throw;
        }
    }

    /// <summary>
    /// The revision an update answered with, which Undo tests. An answer without one (missing reads as 0) would make Undo
    /// always fail as "changed since": sent, said in <paramref name="done"/>'s words, and no Undo offered.
    /// </summary>
    public static int NewRevision(int rev, string done) =>
        rev > 0 ? rev : throw new ActionDoneWithoutUndoException($"{done} Azure DevOps did not say the work item's new revision, so Undo is not offered.");
}
