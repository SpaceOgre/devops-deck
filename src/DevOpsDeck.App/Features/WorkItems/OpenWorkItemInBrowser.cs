using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Opens the work item's page in the browser. Sends nothing to Azure DevOps, so it skips the confirmation. Shortcut: O (Enter focuses the detail pane).</summary>
public static class OpenWorkItemInBrowser
{
    /// <summary>The work item's web page: <c>{organisation}/{project}/_workitems/edit/{id}</c>.</summary>
    public static Uri Url(ActiveConnection connection, WorkItemSnapshot item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return WorkItemRules.OtherProjectOf(item, connection.Project) is { } other
            ? new Uri(connection.Organization.BaseUri, $"{AdoPath.Segment(other)}/_workitems/edit/{item.Id.ToString(CultureInfo.InvariantCulture)}")
            : Url(connection, item.Id);
    }

    /// <summary>Work item <paramref name="id"/>'s web page.</summary>
    public static Uri Url(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new Uri(
            $"{connection.ProjectUrl}_workitems/edit/{id.ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>Opens work item <paramref name="id"/> (named <paramref name="name"/>: <c>User Story 4110</c>) in the browser.</summary>
    public static ActionRequest Create(ActiveConnection connection, int id, string name, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(name, "the work item's", Url(connection, id), launcher.OpenAsync);
    }

    /// <summary>A parent's page: in its own project when the list holds it (<paramref name="held"/>), else by its id.</summary>
    public static ActionRequest Create(ActiveConnection connection, WorkItemSnapshot? held, int id, string name, IUrlLauncher launcher) =>
        held is null ? Create(connection, id, name, launcher) : Create(connection, held, launcher);

    public static ActionRequest Create(ActiveConnection connection, WorkItemSnapshot item, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(item.Name, "the work item's", Url(connection, item), launcher.OpenAsync);
    }
}
