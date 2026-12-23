using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// Opens the organisation's personal access token page, on the organisation's own address
/// (<c>{organisation}/_usersSettings/tokens</c>), where a token's scopes are changed. Sends nothing to Azure DevOps.
/// </summary>
public static class OpenTokensPage
{
    public const string ActionName = "open-tokens";

    public static Uri Url(AdoOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        return new Uri(organization.BaseUri.AbsoluteUri.TrimEnd('/') + "/_usersSettings/tokens");
    }

    public static ActionRequest Create(AdoOrganization organization, Func<Uri, Task<bool>> open) =>
        ActionRequest.OpenInBrowser("your tokens", "your personal access token", Url(organization), open) with { Name = ActionName };
}
