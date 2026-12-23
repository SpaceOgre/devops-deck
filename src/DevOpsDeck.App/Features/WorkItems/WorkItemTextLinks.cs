using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Which item a link in a work item's text names, decided from its address alone (no request) by the shared parser
/// (<see cref="ItemAddresses"/>, which the command palette uses too): the web page of a work item, a pull request or a
/// pipeline run of the connected organisation and project, as automation writes them in HTML comments ("… triggered by
/// Task 12345"). Such a link opens beside; any other address (another host, a look-alike one, another organisation or
/// project, another page, a commit) opens in the browser.
/// </summary>
public static class WorkItemTextLinks
{
    /// <summary>The item <paramref name="uri"/> is the page of, or null.</summary>
    /// <param name="organisation">The connected organisation: the address must be on its own host and base path (<see cref="AdoOrganization.Owns"/>).</param>
    /// <param name="project">The connected project's name; its id is accepted too.</param>
    /// <param name="projectId">The connected project's id.</param>
    /// <param name="uri">The link's address.</param>
    public static ItemRef? ItemOf(AdoOrganization organisation, string project, Guid projectId, Uri? uri) =>
        ItemAddresses.Parse(organisation, project, projectId, uri) is { IsOpenableItem: true, Id: { } id } address
            ? address.Kind switch
            {
                ItemAddressKind.WorkItem => new ItemRef(WorkItemsFeature.ItemKind, id),
                ItemAddressKind.PullRequest => new ItemRef(PullRequestsFeature.ItemKind, id),
                ItemAddressKind.PipelineRun => new ItemRef(PipelinesFeature.RunItemKind, id),
                _ => null,
            }
            : null;
}
