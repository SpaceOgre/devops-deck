using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// A work item as the command palette's result row shows it (<see cref="ItemPeek"/>): from a running list that holds it
/// (mine or the team's: no request), else read by id through <see cref="LinkedWorkItems"/> (one <c>workitemsbatch</c>,
/// plus its type's states and type when not read in the last day: they are kept, so the tab's read after it asks only the
/// batch). Its parent is not read.
/// </summary>
public static class WorkItemPeek
{
    /// <summary>Reads work item <paramref name="id"/>; throws <see cref="AdoApiException"/> when it cannot be read.</summary>
    public static async Task<ItemPeek> ReadAsync(FeatureContext context, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = context.Services;
        var connection = context.RequireConnection();
        if (WorkItemItemTab.Find(RunningWorkItems.Of(connection), id, connection.Project) is not ({ } item, var type))
        {
            var read = await new LinkedWorkItems(connection, services.Sync.Store, services.Time).LoadWithStatesAsync([id], cancellationToken);
            if (read.Count != 1)
            {
                // A batch leaves out an item that does not exist and one the token cannot read alike.
                throw new AdoApiException(AdoErrorKind.NotFound, $"Azure DevOps returned no work item {id}.");
            }

            (item, type) = read[0];
        }

        var row = new WorkItemRowViewModel(id, connection.ItemProject);
        row.UpdateAlone(item, type, services.Time.GetUtcNow(), null, null, null);
        return new ItemPeek(row.Name, row.Title, row.IconKey, row.TypeColour, row.State, row.StateStatus, OpenWorkItemInBrowser.Url(connection, item))
        {
            // A work item is read by its number alone, which is the organisation's.
            OtherProject = WorkItemRules.OtherProjectOf(item, connection.Project),
        };
    }
}
