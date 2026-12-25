using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A work item's page in the browser.</summary>
public static class WorkItemAddress
{
    /// <summary><c>{organisation}/{project}/_workitems/edit/{id}</c>, in the project the item is in.</summary>
    public static Uri Url(ActiveConnection connection, WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(item);
        return WorkItemRules.OtherProjectOf(item, connection.Project) is { } other
            ? new Uri(connection.Organization.BaseUri, $"{AdoPath.Segment(other)}/_workitems/edit/{item.Id.ToString(CultureInfo.InvariantCulture)}")
            : Url(connection, item.Id);
    }

    /// <summary>The page of work item <paramref name="id"/> of the connected project.</summary>
    public static Uri Url(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new Uri($"{connection.ProjectUrl}_workitems/edit/{id.ToString(CultureInfo.InvariantCulture)}");
    }
}
