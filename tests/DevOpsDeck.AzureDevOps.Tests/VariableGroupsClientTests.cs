using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>The Library's variable groups (<see cref="VariableGroupsClient"/>).</summary>
public class VariableGroupsClientTests
{
    [Test]
    public async Task List_reads_every_page_and_what_a_variable_is()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson(
                """
                { "count": 1, "value": [ { "id": 7, "name": "orders Test", "type": "Vsts", "description": "d", "isShared": false,
                  "modifiedBy": { "displayName": "Alex Example" }, "modifiedOn": "2026-12-14T07:12:00.123Z",
                  "variables": { "Log.Level": { "value": "Debug" }, "Password": { "value": null, "isSecret": true }, "Odd": null },
                  "variableGroupProjectReferences": [ { "projectReference": { "id": "5a3c1e00-0000-4000-8000-000000000101", "name": "Sample Project" }, "name": "orders Test" } ] } ] }
                """,
                r => r.Headers.Add("x-ms-continuationtoken", "7"))
            .RespondJson("""{ "count": 1, "value": [ { "id": 3, "name": "vault", "type": "AzureKeyVault", "variables": { "key": { "enabled": true, "isSecret": true, "value": null } } } ] }""");

        var groups = await new VariableGroupsClient(ado.Http).ListAsync("Sample Project", 1001);

        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/distributedtask/variablegroups?$top=100&queryOrder=idDescending&api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).Contains("continuationToken=7");
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(groups.Select(g => $"{g.Id} {g.Type}")).IsEquivalentTo(["7 Vsts", "3 AzureKeyVault"]);
        var first = groups[0];
        await Assert.That((first.Variables!["Log.Level"]!.Value, first.Variables["Log.Level"]!.IsSecret)).IsEqualTo(("Debug", false));
        await Assert.That((first.Variables["Password"]!.Value, first.Variables["Password"]!.IsSecret)).IsEqualTo((null, true));
        await Assert.That(first.Variables["Odd"]).IsNull();
        await Assert.That(first.VariableGroupProjectReferences!.Single().ProjectReference!.Name).IsEqualTo("Sample Project");
    }

    [Test]
    public async Task Printing_a_group_names_no_variable_and_no_value()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 1, "value": [ { "id": 7, "name": "orders Test", "variables": { "Log.Level": { "value": "Debug" } } } ] }""");

        var group = (await new VariableGroupsClient(ado.Http).ListAsync("Sample Project", 1)).Single();

        var printed = $"{group} {group.Variables!["Log.Level"]}";
        await Assert.That(ado.SingleRequest.Uri.Query).StartsWith("?$top=1&");
        await Assert.That(printed).DoesNotContain("Log.Level");
        await Assert.That(printed).DoesNotContain("Debug");
        await Assert.That(printed).DoesNotContain("orders");
    }
}
