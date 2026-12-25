using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>A client given the connected project changes an existing work item only when the item is in it.</summary>
public class WorkItemProjectCheckTests
{
    private const string Own = """{"count":1,"value":[{"id":7,"rev":1,"fields":{"System.TeamProject":"sample project"}}]}""";

    private const string Elsewhere = """{"count":1,"value":[{"id":7,"rev":1,"fields":{"System.TeamProject":"Other"}}]}""";

    [Test]
    [Arguments(Elsewhere, AdoErrorKind.OtherProject, "is in Other")]
    [Arguments("""{"count":1,"value":[{"id":7,"rev":1,"fields":{}}]}""", AdoErrorKind.OtherProject, "did not say which project")]
    [Arguments("""{"count":0,"value":[]}""", AdoErrorKind.NotFound, "work item 7 was deleted, or the token cannot read it")]
    public async Task Nothing_is_changed_unless_the_item_is_in_the_connected_project(string answer, AdoErrorKind kind, string said)
    {
        foreach (var write in new Func<WorkItemsClient, Task>[]
        {
            c => c.UpdateAsync(7, WorkItemsClient.StatePatch(1, "Closed")),
            c => c.AddCommentAsync("Sample Project", 7, "Hello"),
            async c => await c.UpdateCommentAsync("Sample Project", await c.CheckProjectAsync(7), 3, "Hello"),
        })
        {
            var ado = new TestAdo();
            ado.Handler.RespondJson(answer);

            var error = await Assert.That(() => write(new WorkItemsClient(ado.Http, "Sample Project"))).Throws<AdoApiException>();

            await Assert.That(error!.Kind).IsEqualTo(kind);
            await Assert.That(error.Message).Contains(said);
            await Assert.That(error.WriteMayHaveArrived).IsFalse();
            await Assert.That(ado.SingleRequest.Body).IsEqualTo("""{"ids":[7],"fields":["System.TeamProject"],"errorPolicy":"omit"}""");
        }
    }

    [Test]
    public async Task The_items_own_project_is_written_to_the_name_compared_ignoring_case()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Own);
        ado.Handler.RespondJson("""{"id":7,"rev":2,"fields":{}}""");

        var updated = await new WorkItemsClient(ado.Http, "Sample Project").UpdateAsync(7, WorkItemsClient.StatePatch(1, "Closed"));

        await Assert.That(updated.Rev).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    private static readonly Guid _projectId = Guid.Parse("00000000-0000-0000-0000-000000000003");

    [Test]
    public async Task A_renamed_projects_items_are_written_and_its_current_name_is_read_once()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Elsewhere);
        ado.Handler.RespondJson("""{"id":"00000000-0000-0000-0000-000000000003","name":"Other","state":"wellFormed"}""");
        ado.Handler.RespondJson("""{"id":7,"rev":2,"fields":{}}""");
        ado.Handler.RespondJson(Elsewhere);
        ado.Handler.RespondJson("""{"id":7,"rev":3,"fields":{}}""");
        var client = new WorkItemsClient(ado.Http, "Sample Project", _projectId);

        await client.UpdateAsync(7, WorkItemsClient.StatePatch(1, "Closed"));
        var second = await client.UpdateAsync(7, WorkItemsClient.StatePatch(2, "Active"));

        await Assert.That(second.Rev).IsEqualTo(3);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(5);
        await Assert.That(ado.Handler.Requests[1].Uri.AbsoluteUri).Contains("/_apis/projects/00000000-0000-0000-0000-000000000003?");
    }

    [Test]
    public async Task A_current_name_that_cannot_be_read_sends_nothing_and_is_asked_again()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Elsewhere);
        ado.Handler.Respond(System.Net.HttpStatusCode.Forbidden, """{"message":"No."}""");
        ado.Handler.RespondJson(Elsewhere);
        ado.Handler.RespondJson("""{"id":"00000000-0000-0000-0000-000000000003","name":"Sample Project 2","state":"wellFormed"}""");
        var client = new WorkItemsClient(ado.Http, "Sample Project", _projectId);

        var first = await Assert.That(() => client.UpdateAsync(7, [])).Throws<AdoApiException>();
        var second = await Assert.That(() => client.UpdateAsync(7, [])).Throws<AdoApiException>();

        await Assert.That(first!.Message).StartsWith("Nothing was sent:");
        await Assert.That(first.NothingWasSent).IsTrue();
        await Assert.That(second!.Kind).IsEqualTo(AdoErrorKind.OtherProject);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(4);
    }

    [Test]
    public async Task A_check_that_could_not_be_read_says_nothing_was_sent()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(System.Net.HttpStatusCode.Forbidden, """{"message":"No."}""");

        var error = await Assert.That(() => new WorkItemsClient(ado.Http, "Sample Project").UpdateAsync(7, [])).Throws<AdoApiException>();

        await Assert.That(error!.Message).StartsWith("Nothing was sent:");
        await Assert.That(error.WriteMayHaveArrived).IsFalse();
    }
}
