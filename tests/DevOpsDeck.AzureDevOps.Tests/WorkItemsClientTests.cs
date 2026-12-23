using System.Text.Json;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class WorkItemsClientTests
{
    private static readonly string[] _fields = ["System.Title", "System.State"];

    [Test]
    public async Task QueryIds_posts_the_wiql_to_the_escaped_project_and_returns_the_ids()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiql.json");

        var ids = await new WorkItemsClient(ado.Http).QueryIdsAsync("Sample Project", "SELECT [System.Id] FROM WorkItems WHERE [System.AssignedTo] = @Me");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/wiql?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo("""{"query":"SELECT [System.Id] FROM WorkItems WHERE [System.AssignedTo] = @Me"}""");
        await Assert.That(ids).IsEquivalentTo([301, 305]);
    }

    [Test]
    public async Task QueryIds_with_a_top_sends_it_as_a_query_parameter()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("wiql.json");

        _ = await new WorkItemsClient(ado.Http).QueryIdsAsync("Sample Project", "SELECT [System.Id] FROM WorkItems", 501);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/wiql?$top=501&api-version=7.1");
    }

    [Test]
    public async Task GetBatch_posts_ids_and_fields_with_the_omit_error_policy_and_drops_nulls_and_unasked_items()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitems-batch.json");

        var items = await new WorkItemsClient(ado.Http).GetBatchAsync([301, 302, 305], _fields);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/wit/workitemsbatch?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo("""{"ids":[301,302,305],"fields":["System.Title","System.State"],"errorPolicy":"omit"}""");
        await Assert.That(items.Select(i => i.Id)).IsEquivalentTo([301, 305]);
    }

    [Test]
    public async Task GetBatch_asks_in_calls_of_at_most_200_ids()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"value":[]}""").RespondJson("""{"count":0,"value":[]}""");
        var ids = Enumerable.Range(1, 250).ToArray();

        await new WorkItemsClient(ado.Http).GetBatchAsync(ids, _fields);

        await Assert.That(ado.Handler.Requests).Count().IsEqualTo(2);
        using var first = JsonDocument.Parse(ado.Handler.Requests[0].Body!);
        using var second = JsonDocument.Parse(ado.Handler.Requests[1].Body!);
        await Assert.That(first.RootElement.GetProperty("ids").GetArrayLength()).IsEqualTo(200);
        await Assert.That(second.RootElement.GetProperty("ids").GetArrayLength()).IsEqualTo(50);
        await Assert.That(second.RootElement.GetProperty("ids")[0].GetInt32()).IsEqualTo(201);
    }

    [Test]
    public async Task GetBatch_with_no_ids_sends_nothing()
    {
        var ado = new TestAdo();

        var items = await new WorkItemsClient(ado.Http).GetBatchAsync([], _fields);

        await Assert.That(items).IsEmpty();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task Fields_are_read_through_typed_accessors()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitems-batch.json");

        var items = await new WorkItemsClient(ado.Http).GetBatchAsync([301, 305], _fields);

        var task = items[0];
        await Assert.That(task.Rev).IsEqualTo(7);
        await Assert.That(task.Type).IsEqualTo("Task");
        await Assert.That(task.Title).IsEqualTo("Write the importer");
        await Assert.That(task.State).IsEqualTo("Active");
        await Assert.That(task.AssignedTo!.DisplayName).IsEqualTo("Test User");
        await Assert.That(task.AssignedTo.Id).IsEqualTo("0a1b2c3d-0000-4000-8000-000000000001");
        await Assert.That(task.IterationPath).IsEqualTo(@"Sample Project\Sprint 8");
        await Assert.That(task.Parent).IsEqualTo(300);
        await Assert.That(task.ChangedDate).IsEqualTo(new DateTimeOffset(2026, 12, 12, 10, 15, 30, 123, TimeSpan.Zero));
        await Assert.That(task.Description).IsEqualTo("<div>Read the file &amp; map it.</div>");
        await Assert.That(task.GetString("Custom.Estimate")).IsEqualTo("3.5");

        // Unassigned, no parent, a date without an offset (UTC).
        var bug = items[1];
        await Assert.That(bug.AssignedTo).IsNull();
        await Assert.That(bug.Parent).IsNull();
        await Assert.That(bug.Description).IsNull();
        await Assert.That(bug.ChangedDate).IsEqualTo(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task ListStates_escapes_the_type_and_keeps_the_workflow_order()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitem-states.json");

        var states = await new WorkItemsClient(ado.Http).ListStatesAsync("Sample Project", "User Story");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/workitemtypes/User%20Story/states?api-version=7.1");
        await Assert.That(states.Select(s => s.Name)).IsEquivalentTo(["New", "Active", "Closed", "Removed"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(states[1].Category).IsEqualTo("InProgress");
    }

    [Test]
    public async Task GetType_escapes_the_type_and_reads_its_colour_and_icon()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"name":"User Story","color":"009CCC","icon":{"id":"icon_book","url":"https://dev.azure.com/contoso-test/_apis/wit/workItemIcons/icon_book"},"xmlForm":"<FORM />"}""");

        var type = await new WorkItemsClient(ado.Http).GetTypeAsync("Sample Project", "User Story");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/workitemtypes/User%20Story?api-version=7.1");
        await Assert.That(type.Color).IsEqualTo("009CCC");
        await Assert.That(type.Icon!.Id).IsEqualTo("icon_book");
    }

    [Test]
    public async Task A_state_change_tests_the_revision_before_it_sets_the_state()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"id":301,"rev":8,"fields":{"System.State":"Closed"}}""");

        var updated = await new WorkItemsClient(ado.Http).UpdateAsync(301, WorkItemsClient.StatePatch(7, "Closed"));

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/wit/workitems/301?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json-patch+json");
        await Assert.That(request.Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":7},{"op":"add","path":"/fields/System.State","value":"Closed"}]""");
        await Assert.That(updated.Rev).IsEqualTo(8);
    }

    [Test]
    public async Task Assigning_tests_the_revision_and_sets_the_unique_name()
    {
        var body = JsonSerializer.Serialize(WorkItemsClient.AssignPatch(3, "test.user@example.test"), Json.AdoJsonContext.Default.IReadOnlyListJsonPatchOperation);

        await Assert.That(body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":3},{"op":"add","path":"/fields/System.AssignedTo","value":"test.user@example.test"}]""");
    }

    [Test]
    public async Task Unassigning_tests_the_revision_and_removes_the_field()
    {
        var body = JsonSerializer.Serialize(WorkItemsClient.UnassignPatch(4), Json.AdoJsonContext.Default.IReadOnlyListJsonPatchOperation);

        await Assert.That(body).IsEqualTo("""[{"op":"test","path":"/rev","value":4},{"op":"remove","path":"/fields/System.AssignedTo"}]""");
    }

    [Test]
    public async Task Wiql_literals_double_their_quotes()
    {
        await Assert.That(WorkItemsClient.WiqlLiteral(@"Team's Project\Sprint 1")).IsEqualTo(@"'Team''s Project\Sprint 1'");
    }

    [Test]
    public async Task ListTags_reads_the_project_s_tags_on_the_organisation_s_host()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":2,"value":[{"id":"0a1b2c3d-0000-4000-8000-000000000001","name":"Needs design","url":"https://example.test/1"},{"id":"0a1b2c3d-0000-4000-8000-000000000002","name":"Överföring"}]}""");

        var tags = await new WorkItemsClient(ado.Http).ListTagsAsync("Sample Project");

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/tags?api-version=7.1");
        await Assert.That(tags.Select(t => t.Name!)).IsEquivalentTo(["Needs design", "Överföring"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task TagsPatch_tests_the_revision_and_writes_the_whole_list_or_removes_the_field()
    {
        var some = WorkItemsClient.TagsPatch(7, ["Needs design", "b"]);
        var none = WorkItemsClient.TagsPatch(8, []);

        await Assert.That(some.Select(o => o.Op + " " + o.Path)).IsEquivalentTo(
            ["Test /rev", "Add /fields/System.Tags"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(some[1].Value!.Value.GetString()).IsEqualTo("Needs design; b");
        await Assert.That(none.Select(o => o.Op + " " + o.Path)).IsEquivalentTo(
            ["Test /rev", "Remove /fields/System.Tags"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
