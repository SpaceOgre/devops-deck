using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The work item pane's reads and write: one item with every field, its relations and its fields' formats
/// (<c>workitemsbatch</c> with <c>$expand: all</c>, 7.2-preview.1), its comments (newest first, 7.2-preview.4) and a new
/// comment in Markdown.
/// </summary>
public class WorkItemDetailsClientTests
{
    [Test]
    public async Task GetDetails_asks_for_one_item_with_everything_on_the_preview_that_names_formats()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitem-details.json");

        var item = await new WorkItemsClient(ado.Http).GetDetailsAsync(301);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/wit/workitemsbatch?api-version=7.2-preview.1");
        await Assert.That(request.Body).IsEqualTo("""{"ids":[301],"errorPolicy":"omit","$expand":"all"}""");
        await Assert.That(item!.Rev).IsEqualTo(9);
        await Assert.That(item.MultilineFieldsFormat!["System.Description"]).IsEqualTo("markdown");
        await Assert.That(item.MultilineFieldsFormat[WorkItem.AcceptanceCriteriaField]).IsEqualTo("html");
    }

    [Test]
    public async Task Children_are_the_forward_hierarchy_links_in_order_once_each()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitem-details.json");

        var item = await new WorkItemsClient(ado.Http).GetDetailsAsync(301);

        await Assert.That(string.Join(",", item!.ChildIds)).IsEqualTo("305,302");
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/workItems/4150", 4150)]
    [Arguments("https://dev.azure.com/contoso-test/Sample/_apis/wit/workitems/12", 12)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/workItems/0", null)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/workItems/abc", null)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/pullrequests/4150", null)]
    [Arguments("vstfs:///Git/PullRequestId/a%2Fb%2F4821", null)]
    [Arguments(null, null)]
    public async Task A_relations_work_item_id_is_its_addresss_last_segment(string? url, int? expected)
    {
        await Assert.That(WorkItemRelation.WorkItemIdOf(url)).IsEqualTo(expected);
    }

    [Test]
    public async Task GetDetails_gives_null_for_an_item_Azure_DevOps_omits()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":1,"value":[null]}""");

        await Assert.That(await new WorkItemsClient(ado.Http).GetDetailsAsync(301)).IsNull();
    }

    [Test]
    public async Task ListComments_asks_for_the_newest_first_with_a_top()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitem-comments.json");

        var list = await new WorkItemsClient(ado.Http).ListCommentsAsync("Sample Project", 301, 50);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/workItems/301/comments?$top=50&order=desc&$expand=reactions&api-version=7.2-preview.4");
        await Assert.That(list.TotalCount).IsEqualTo(3);
        await Assert.That(string.Join(",", list.Comments!.Select(c => c.EffectiveId))).IsEqualTo("12,11,10");
        await Assert.That(list.Comments![0].Format).IsEqualTo("markdown");
        await Assert.That(list.Comments![0].CreatedBy!.Descriptor).IsNotNull();
        await Assert.That(list.Comments![1].IsDeleted).IsTrue();
    }

    [Test]
    public async Task AddComment_posts_the_text_as_Markdown()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("workitem-comment-added.json");

        var comment = await new WorkItemsClient(ado.Http).AddCommentAsync("Sample Project", 301, "Done, see **#302**.");

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/workItems/301/comments?format=markdown&api-version=7.2-preview.4");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo("""{"text":"Done, see **#302**."}""");
        await Assert.That(comment.EffectiveId).IsEqualTo(13);
    }
}
