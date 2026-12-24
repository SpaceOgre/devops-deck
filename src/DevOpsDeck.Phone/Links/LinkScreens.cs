using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Links;

/// <summary>
/// What an Azure DevOps address opens in the app: the one rule for a link in a text, in the search, and from another app.
/// It is decided from the address alone, and gives a number or a name, never the address.
/// </summary>
public static class LinkScreens
{
    /// <summary>It is a page of some organisation in Azure DevOps, so Android may send it to this app.</summary>
    public static bool IsAzureDevOps(Uri address) => OrganisationOf(address) is not null;

    /// <summary>
    /// The screen for <paramref name="address"/> in the connected project, or null for the browser. Both forms of an
    /// organisation's address name the same one, so it is compared by its name. Without a connection every project is
    /// taken: then nothing is opened, only said.
    /// </summary>
    internal static Screen? For(Uri address, PhoneConnection? connection)
    {
        if (OrganisationOf(address) is not { } theirs)
        {
            return null;
        }

        if (connection is null)
        {
            var project = ItemAddresses.Parse(theirs, string.Empty, Guid.Empty, address)?.Project;
            return For(ItemAddresses.Parse(theirs, project ?? string.Empty, Guid.Empty, address));
        }

        return AdoOrganization.TryParse(connection.Organisation, out var ours, out _) && string.Equals(ours.Name, theirs.Name, StringComparison.OrdinalIgnoreCase)
            ? For(ItemAddresses.Parse(theirs, connection.Project, connection.ProjectId, address))
            : null;
    }

    // A kind that gets a screen is added here, and its form to the filters of the app's LinkActivity.
    private static Screen? For(ItemAddress? address) => address switch
    {
        not { Scope: ItemAddressScope.ThisProject } => null,
        { Kind: ItemAddressKind.WorkItem, Number: { } id } => new WorkItemScreen(id),
        { Kind: ItemAddressKind.PullRequest, Number: { } id, File: { } path } => new FileScreen(id, path),
        { Kind: ItemAddressKind.PullRequest, Number: { } id } => new PullRequestScreen(id, address.FilesSection ? PullRequestTab.Files : PullRequestTab.Overview),
        { Kind: ItemAddressKind.PipelineRun, Number: { } id } => new RunScreen(id),
        { Code: { } code } => For(code),
        _ => null,
    };

    // Of the versions only a branch: a commit or a tag has no place here.
    private static CodeLinkScreen? For(CodeAddress code) => code.Version switch
    {
        null => new CodeLinkScreen(code.Repository, null, code.Path ?? "/"),
        ['G', 'B', _, ..] branch => new CodeLinkScreen(code.Repository, branch[2..], code.Path ?? "/"),
        _ => null,
    };

    // Whose the address says it is; null for another host, http, another port or a name before the host.
    private static AdoOrganization? OrganisationOf(Uri address) =>
        address.IsAbsoluteUri && AdoOrganization.TryParse(address.AbsoluteUri, out var organisation, out _) && organisation.Owns(address) ? organisation : null;
}
