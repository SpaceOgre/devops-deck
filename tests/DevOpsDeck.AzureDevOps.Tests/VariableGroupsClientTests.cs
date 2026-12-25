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
    public async Task What_may_be_managed_is_asked_for_by_itself_and_only_ids_are_kept()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 2, "value": [ { "id": 7, "name": "a", "variables": { "Log.Level": { "value": "Debug" } } }, { "id": 3 } ] }""");

        var ids = await new VariableGroupsClient(ado.Http).ListManageableAsync("Sample Project", 1001);

        await Assert.That(ids).IsEquivalentTo([7, 3]);
        await Assert.That(ado.SingleRequest.Uri.Query).Contains("actionFilter=manage");
    }

    [Test]
    public async Task A_group_goes_back_as_it_came_with_its_nulls_and_what_the_app_does_not_know()
    {
        const string Group = """{"id":7,"type":"Vsts","name":"å","odd":{"Deep":[1,2.50,null]},"variables":{"Password":{"value":null,"isSecret":true},"Log.Level":{"value":" a\r\nb ","isReadOnly":true}},"description":null}""";
        var ado = new TestAdo();
        ado.Handler.RespondJson(Group).RespondJson("""{"id":7}""");
        var client = new VariableGroupsClient(ado.Http);

        var read = await client.GetAsync("Sample Project", 7);
        await client.UpdateAsync(7, read!);

        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/distributedtask/variablegroups/7?api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(ado.Handler.Requests[1].Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/distributedtask/variablegroups/7?api-version=7.1");
        await Assert.That(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(ado.Handler.Requests[1].Body!), System.Text.Json.Nodes.JsonNode.Parse(Group))).IsTrue();
        await Assert.That(ado.Handler.Requests[1].Body!).Contains("\"value\":null");
        await Assert.That(ado.Handler.Requests[1].Body!).Contains("2.50");
    }

    [Test]
    [Arguments(System.Net.HttpStatusCode.ServiceUnavailable)]
    [Arguments(System.Net.HttpStatusCode.TooManyRequests)]
    [Arguments(System.Net.HttpStatusCode.TemporaryRedirect)]
    public async Task A_save_is_never_sent_twice(System.Net.HttpStatusCode answer)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}", r =>
        {
            r.StatusCode = answer;
            r.Headers.Location = new Uri("https://elsewhere.example.test/");
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
        });

        await Assert.That(async () => await new VariableGroupsClient(ado.Http).UpdateAsync(7, [])).Throws<AdoApiException>();
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_throttled_save_was_not_done()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}", r => r.StatusCode = System.Net.HttpStatusCode.TooManyRequests);

        var error = await Assert.That(async () => await new VariableGroupsClient(ado.Http).UpdateAsync(7, [])).Throws<AdoApiException>();
        await Assert.That((error!.Kind, error.WriteMayHaveArrived)).IsEqualTo((AdoErrorKind.RateLimited, false));
    }

    [Test]
    public async Task Names_are_read_by_their_exact_spelling_and_null_is_no_group()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"variables":{"Region":{"value":"a"},"region":{"value":"b"}}}""").RespondJson("null");
        var client = new VariableGroupsClient(ado.Http);

        var variables = (await client.GetAsync("Sample Project", 7))["variables"]!.AsObject();
        await Assert.That((variables.Count, (string?)variables["Region"]!["value"], (string?)variables["region"]!["value"], variables["REGION"])).IsEqualTo((2, "a", "b", null));
        await Assert.That(async () => await client.GetAsync("Sample Project", 7)).Throws<AdoApiException>();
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
