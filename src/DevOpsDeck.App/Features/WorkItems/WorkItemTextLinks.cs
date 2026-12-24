using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Which item a link in a work item's text names, decided from its address alone (no request) by the shared parser
/// (<see cref="ItemAddresses"/>, which the command palette uses too): the web page of a work item, a pull request or a
/// pipeline run of the connected organisation and a project the app works with, as automation writes them in HTML comments ("… triggered by
/// Task 12345"). Such a link opens beside; any other address (another host, a look-alike one, another organisation or
/// project, another page, a commit) opens in the browser.
/// </summary>
public static class WorkItemTextLinks
{
    /// <summary>The item <paramref name="uri"/> is the page of, or null.</summary>
    /// <param name="connection">
    /// The project the text was read in: the address must be on its organisation's own host and base path
    /// (<see cref="AdoOrganization.Owns"/>), and name that project or another one the app works with, by name or id.
    /// </param>
    /// <param name="uri">The link's address.</param>
    public static ItemRef? ItemOf(ActiveConnection connection, Uri? uri) =>
        ItemAddresses.Parse(connection, uri) is ({ IsOpenableItem: true, Id: { } id } address, var of)
            ? address.Kind switch
            {
                ItemAddressKind.WorkItem => of.Item(WorkItemsFeature.ItemKind, id),
                ItemAddressKind.PullRequest => of.Item(PullRequestsFeature.ItemKind, id),
                ItemAddressKind.PipelineRun => of.Item(PipelinesFeature.RunItemKind, id),
                _ => (ItemRef?)null,
            }
            : null;
}
