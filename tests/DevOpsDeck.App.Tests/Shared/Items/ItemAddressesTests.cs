using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>
/// <see cref="ItemAddresses"/>: every address form the app reads, on both hosts, with and without the project, query
/// strings and fragments; and the refusals: another organisation, look-alike hosts, http, another port, user info and
/// escaped slashes are never the connection's (never read with the token).
/// </summary>
public class ItemAddressesTests
{
    private const string Project = "Sample Project";
    private static readonly Guid _projectId = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly AdoOrganization _devAzure = AdoOrganization.Parse("https://dev.azure.com/fabrikam-sample");
    private static readonly AdoOrganization _visualStudio = AdoOrganization.Parse("https://fabrikam-sample.visualstudio.com");

    [Test]
    // Work items: the edit page (documented), with a slash, query or fragment, project by name in any case or by id.
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150/", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/sample%20project/_workitems/edit/4150?src=WorkItemMention", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150#comment-3", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101/_workitems/edit/4150", "WorkItem", "4150")]
    [Arguments("https://DEV.AZURE.COM/fabrikam-sample/Sample%20Project/_workitems/edit/4150", "WorkItem", "4150")]
    // Without the project: an id is unique in the organisation (documented).
    [Arguments("https://dev.azure.com/fabrikam-sample/_workitems/edit/4150", "WorkItem", "4150")]
    // The old form, and boards, backlogs, sprints and queries naming a work item (assumed).
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems?_a=edit&id=4150", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_boards/board/t/Sample%20Team/Stories?workitem=4150", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_backlogs/backlog/Sample%20Team/Stories?workitem=4150", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_sprints/taskboard/Sample%20Team/Sample%20Project/Sprint%2023?workitem=4150", "WorkItem", "4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_queries/query/5a3c1e00-0000-4000-8000-0000000000f1/?workitem=4150", "WorkItem", "4150")]
    // Pull requests (documented), with a file or the Files section.
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821", "PullRequest", "4821")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=overview", "PullRequest", "4821")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files&path=/src/Export/RetryBudget.cs", "PullRequest", "4821")]
    // Without the project: "_git/{repository}" names the project of the same name (assumed).
    [Arguments("https://dev.azure.com/fabrikam-sample/_git/Sample%20Project/pullrequest/4821", "PullRequest", "4821")]
    // Runs (documented), with the log view; the old index page (assumed).
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9132", "PipelineRun", "9132")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9132&view=results", "PipelineRun", "9132")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9117&view=logs&j=5a3c1e00-0000-4000-8000-0000000000a1&t=5a3c1e00-0000-4000-8000-0000000000b1", "PipelineRun", "9117")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/index?buildId=9132", "PipelineRun", "9132")]
    // A commit and a pipeline: recognised, opened in the browser (the app has no place for them by id).
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/3A7B1D22E5F6A7B8C9D0E1F2A3B4C5D6E7F81092", "Commit", "3a7b1d22e5f6a7b8c9d0e1f2a3b4c5d6e7f81092")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build?definitionId=51", "Pipeline", "51")]
    public async Task Every_form_of_the_connected_project_names_its_item(string address, string kind, string id)
    {
        var parsed = ItemAddresses.Parse(_devAzure, Project, _projectId, address);

        await Assert.That(parsed).IsNotNull();
        await Assert.That(parsed!.Scope).IsEqualTo(ItemAddressScope.ThisProject);
        await Assert.That(parsed.Kind.ToString()).IsEqualTo(kind);
        await Assert.That(parsed.Id).IsEqualTo(id);
    }

    [Test]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_workitems/edit/77", "WorkItem", "77")]
    [Arguments("https://fabrikam-sample.visualstudio.com/DefaultCollection/Sample%20Project/_workitems/edit/77", "WorkItem", "77")]
    [Arguments("https://FABRIKAM-SAMPLE.visualstudio.com/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files", "PullRequest", "4821")]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_build/results?buildId=9132", "PipelineRun", "9132")]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_boards/board/t/Sample%20Team/Stories/?workitem=77", "WorkItem", "77")]
    public async Task The_visualstudio_com_form_reads_the_same(string address, string kind, string id)
    {
        var parsed = ItemAddresses.Parse(_visualStudio, Project, _projectId, address);

        await Assert.That(parsed!.Scope).IsEqualTo(ItemAddressScope.ThisProject);
        await Assert.That(parsed.Kind.ToString()).IsEqualTo(kind);
        await Assert.That(parsed.Id).IsEqualTo(id);
    }

    [Test]
    public async Task Each_host_is_only_its_own_organisations()
    {
        await Assert.That(ItemAddresses.Parse(_visualStudio, Project, _projectId, "https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/77")!.Scope)
            .IsEqualTo(ItemAddressScope.OtherOrganisation);
        await Assert.That(ItemAddresses.Parse(_devAzure, Project, _projectId, "https://fabrikam-sample.visualstudio.com/Sample%20Project/_workitems/edit/77")!.Scope)
            .IsEqualTo(ItemAddressScope.OtherOrganisation);
    }

    [Test]
    public async Task A_pull_request_address_keeps_its_file_and_section()
    {
        var file = ItemAddresses.Parse(_devAzure, Project, _projectId,
            "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files&path=%2Fsrc%2FExport%2FRetry%2BBudget.cs")!;
        var files = ItemAddresses.Parse(_devAzure, Project, _projectId,
            "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821?_a=files")!;
        var plain = ItemAddresses.Parse(_devAzure, Project, _projectId,
            "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821")!;

        await Assert.That(file.File).IsEqualTo("/src/Export/Retry+Budget.cs");
        await Assert.That(file.FilesSection).IsTrue();
        await Assert.That(files.File).IsNull();
        await Assert.That(files.FilesSection).IsTrue();
        await Assert.That(plain.File).IsNull();
        await Assert.That(plain.FilesSection).IsFalse();
        await Assert.That(plain.IsOpenableItem).IsTrue();
    }

    [Test]
    // Another organisation, and every look-alike: never the connection's, so never read with the token.
    [Arguments("https://dev.azure.com/other-org/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample-evil/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://dev.azure.com.evil.test/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://evil-dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://dev.azure.co/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://fabrikam-sample.visualstudio.com.evil.test/Sample%20Project/_workitems/edit/4150")]
    [Arguments("http://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://dev.azure.com:8443/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://user:pw@dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://user@dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4821")]
    [Arguments("https://dev.azure.com@evil.test/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample%2F..%2Fother-org/Sample%20Project/_workitems/edit/4150")]
    [Arguments("https://example.test/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    public async Task Another_organisation_or_host_is_refused(string address)
    {
        var parsed = ItemAddresses.Parse(_devAzure, Project, _projectId, address);

        await Assert.That(parsed).IsNotNull();
        await Assert.That(parsed!.Scope).IsEqualTo(ItemAddressScope.OtherOrganisation);
        await Assert.That(parsed.Kind).IsEqualTo(ItemAddressKind.Page);
        await Assert.That(parsed.IsOpenableItem).IsFalse();
        await Assert.That(parsed.Id).IsNull();
    }

    [Test]
    // The organisation's own host, but not an item the app reads: escaped slashes, odd ids, other pages.
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems%2Fedit%2F4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project%2F_workitems/edit/4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api%5Cx/pullrequest/4821")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/0")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/1234567890")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/12a")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/-4")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150/history")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/recentlyupdated")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequests")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/xyz")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=abc")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/Sample.wiki/12/Home")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project")]
    [Arguments("https://dev.azure.com/fabrikam-sample/")]
    public async Task Any_other_page_of_the_organisation_is_only_a_page(string address)
    {
        var parsed = ItemAddresses.Parse(_devAzure, Project, _projectId, address);

        await Assert.That(parsed!.Scope).IsNotEqualTo(ItemAddressScope.OtherOrganisation);
        await Assert.That(parsed.Kind).IsEqualTo(ItemAddressKind.Page);
        await Assert.That(parsed.IsOpenableItem).IsFalse();
    }

    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_workitems/edit/4150", "WorkItem", "Other Project")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_git/orders-api/pullrequest/4821", "PullRequest", "Other Project")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Other%20Project/_build/results?buildId=9132", "PipelineRun", "Other Project")]
    [Arguments("https://dev.azure.com/fabrikam-sample/_git/orders-api/pullrequest/4821", "PullRequest", "orders-api")]
    [Arguments("https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000999/_workitems/edit/4150", "WorkItem", "5a3c1e00-0000-4000-8000-000000000999")]
    public async Task Another_project_of_the_organisation_is_named_and_not_opened(string address, string kind, string project)
    {
        var parsed = ItemAddresses.Parse(_devAzure, Project, _projectId, address);

        await Assert.That(parsed!.Scope).IsEqualTo(ItemAddressScope.OtherProject);
        await Assert.That(parsed.Kind.ToString()).IsEqualTo(kind);
        await Assert.That(parsed.Project).IsEqualTo(project);
        await Assert.That(parsed.IsOpenableItem).IsFalse();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("4150")]
    [Arguments("#4150")]
    [Arguments("dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("ftp://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4150")]
    [Arguments("file:///C:/fabrikam-sample/_workitems/edit/4150")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample Project/_workitems/edit/4150 and more")]
    public async Task Text_that_is_not_an_absolute_web_address_is_not_an_address(string text)
    {
        await Assert.That(ItemAddresses.Parse(_devAzure, Project, _projectId, text)).IsNull();
    }

    [Test]
    [Arguments("1", 1)]
    [Arguments("4150", 4150)]
    [Arguments("999999999", 999999999)]
    public async Task An_id_is_one_to_nine_digits_above_zero(string text, int id)
    {
        await Assert.That(ItemAddresses.IdOf(text)).IsEqualTo(id);
    }

    [Test]
    [Arguments("0")]
    [Arguments("1234567890")]
    [Arguments("-4")]
    [Arguments("+4")]
    [Arguments(" 4")]
    [Arguments("4a")]
    [Arguments("٤")]
    [Arguments("")]
    public async Task Anything_else_is_no_id(string text)
    {
        await Assert.That(ItemAddresses.IdOf(text)).IsNull();
    }
}
