using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// <see cref="WorkItemTextLinks"/>: a link in a work item's text to a work item, pull request or run page of the connected
/// organisation and project opens that item beside; anything else (another or a look-alike host, another organisation or
/// project, another page) is a web address for the browser. And a link command of the wrong type opens nothing.
/// </summary>
public class WorkItemTextLinksTests
{
    private static readonly Guid _projectId = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly AdoOrganization _devAzure = AdoOrganization.Parse("https://dev.azure.com/fabrikam-sample");
    private static readonly AdoOrganization _visualStudio = AdoOrganization.Parse("https://fabrikam-sample.visualstudio.com");

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345/", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/sample%20project/_workitems/edit/12345?src=WorkItemMention", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345#comment-3", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101/_workitems/edit/12345", "workitem:12345")]
    [Arguments("https://DEV.AZURE.COM/fabrikam-sample/Sample%20Project/_workitems/edit/12345", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", "pullrequest:4821")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files", "pullrequest:4821")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9117", "pipelinerun:9117")]
    [Arguments("https://dev.azure.com/fabrikam-sample/_workitems/edit/12345", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_boards/board/t/Sample%20Team/Stories?workitem=12345", "workitem:12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Sample-Project.wiki?pagePath=/Orders/Order%20states&_a=edit#who", "wikipage:Sample-Project.wiki//%2FOrders%2FOrder%20states")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Handbook/41/Order-states?wikiVersion=GBrelease/2.8", "wikipage:Handbook/release%2F2.8/41")]
    public async Task A_page_of_the_connected_project_opens_its_item(string address, string expected)
    {
        await Assert.That(WorkItemTextLinks.ItemOf(In(_devAzure), new Uri(address))?.ToString()).IsEqualTo(expected);
    }

    [Test]
    public async Task The_visualstudio_com_form_works_on_its_own_host_only()
    {
        await Assert.That(WorkItemTextLinks.ItemOf(In(_visualStudio), new Uri("https://fabrikam-sample.visualstudio.com/Sample%20Project/_workitems/edit/77"))?.ToString()).IsEqualTo("workitem:77");
        await Assert.That(WorkItemTextLinks.ItemOf(In(_visualStudio), new Uri("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/77"))).IsNull();
    }

    [Test]
    [Arguments("https://dev.azure.com/other-org/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample-evil/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.com.evil.example/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://evil-dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.co/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("http://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.com:8443/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://user:pw@dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_workitems/edit/12345")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/0")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/1234567890")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12a")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12345/history")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/recentlyupdated")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequests")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/abc")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/%2E%2E")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Sample-Project.wiki")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_wiki/wikis/Other.wiki?pagePath=/Home")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Handbook/41/Home?wikiVersion=GTv2")]
    public async Task Anything_else_is_a_web_address_for_the_browser(string address)
    {
        await Assert.That(WorkItemTextLinks.ItemOf(In(_devAzure), new Uri(address))).IsNull();
    }

    private static ActiveConnection In(AdoOrganization organisation) => new(
        new AdoHttp(new HttpClient(), organisation, new PatCredential("invented")), "Sample Project", _projectId, "Sample Team", Guid.Empty);

    [Test]
    public async Task A_link_command_of_another_parameter_type_opens_nothing_and_does_not_throw()
    {
        var strings = new List<string?>();
        var uris = new List<Uri?>();
        var uri = new Uri("https://example.test/page");

        MarkdownView.Run(new RelayCommand<string?>(strings.Add), uri);
        MarkdownView.Run(new RelayCommand<Uri?>(uris.Add), uri);
        MarkdownView.Run(null, uri);

        await Assert.That(strings).IsEmpty();
        await Assert.That(uris.Single()).IsEqualTo(uri);
    }
}
