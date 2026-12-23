using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>Fields - List, the profile editor's pick list of work item fields: one GET on the organisation's host.</summary>
public class WorkItemFieldsClientTests
{
    private static readonly string[] _fields =
        ["System.Title:Title:string:False", "System.Id:ID:integer:True", "Custom.OnTest:On Test:dateTime:False", "Custom.OnProd:On Prod:dateTime:", ":No reference name::"];

    [Test]
    public async Task ListFields_reads_the_projects_fields_with_one_get()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wit-fields.json");

        var fields = await new WorkItemsClient(ado.Http).ListFieldsAsync("Sample Project");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/fields?api-version=7.1");
        await Assert.That(fields.Select(f => $"{f.ReferenceName}:{f.Name}:{f.Type}:{f.ReadOnly}")).IsEquivalentTo(_fields);
    }

    [Test]
    public async Task ListFields_escapes_the_project_as_one_path_segment()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"value":[]}""");

        await new WorkItemsClient(ado.Http).ListFieldsAsync("Åland/../x?y");

        await Assert.That(ado.SingleRequest.Uri.Host).IsEqualTo("dev.azure.com");
        await Assert.That(ado.SingleRequest.Uri.AbsolutePath).IsEqualTo("/contoso-test/%C3%85land%2F..%2Fx%3Fy/_apis/wit/fields");
    }
}
