using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>Reading and changing one comment or a pull request's description: the exact requests, and never a second one.</summary>
public class EditTextTests
{
    private const string Base = "https://dev.azure.com/contoso-test/Sample%20Project/_apis/";
    private static readonly Guid _repository = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");
    private static readonly string _comment = $"{Base}git/repositories/{_repository:D}/pullRequests/4821/threads/7/comments/2?api-version=7.1";

    [Test]
    public async Task One_comment_is_read_by_its_own_address()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": 2, "content": "Mine.\r\nTwo", "commentType": "text", "author": { "id": "x" } }""");

        var comment = await new GitClient(ado.Http).GetCommentAsync("Sample Project", _repository, 4821, 7, 2);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(_comment);
        await Assert.That(comment.Content).IsEqualTo("Mine.\r\nTwo");
    }

    [Test]
    public async Task A_comment_and_a_description_are_changed_and_nothing_else_of_them()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("{}");
        ado.Handler.RespondJson("{}");
        var git = new GitClient(ado.Http);

        await git.UpdateCommentAsync("Sample Project", _repository, 4821, 7, 2, "New.\n\n@<ID>");
        await git.UpdateDescriptionAsync("Sample Project", _repository, 4821, "Why");

        await Assert.That(ado.Handler.Requests.All(r => r.Method == HttpMethod.Patch)).IsTrue();
        await Assert.That(ado.Handler.Requests[0].Uri.AbsoluteUri).IsEqualTo(_comment);
        await Assert.That(ado.Handler.Requests[0].Body).Contains("\"content\":\"New.\\n\\n");
        await Assert.That(ado.Handler.Requests[0].Body).DoesNotContain("commentType");
        await Assert.That(ado.Handler.Requests[1].Uri.AbsoluteUri).IsEqualTo($"{Base}git/repositories/{_repository:D}/pullRequests/4821?api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Body).IsEqualTo("""{"description":"Why"}""");
    }

    [Test]
    public async Task A_work_items_comment_is_changed_as_Markdown_after_its_project_is_checked()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":1,"value":[{"id":7,"rev":1,"fields":{"System.TeamProject":"Sample Project"}}]}""");
        ado.Handler.RespondJson("{}");

        var client = new WorkItemsClient(ado.Http, "Sample Project");
        await client.UpdateCommentAsync("Sample Project", await client.CheckProjectAsync(7), 3, "New");

        var sent = ado.Handler.Requests[1];
        await Assert.That(sent.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(sent.Uri.AbsoluteUri).IsEqualTo($"{Base}wit/workItems/7/comments/3?format=markdown&api-version=7.2-preview.4");
        await Assert.That(sent.Body).IsEqualTo("""{"text":"New"}""");
    }

    [Test]
    public async Task An_edit_is_never_sent_again_by_the_client_nor_sent_empty()
    {
        foreach (var send in new Func<GitClient, string, Task>[]
        {
            (g, text) => g.UpdateCommentAsync("Sample Project", _repository, 1, 2, 3, text),
            (g, text) => g.UpdateDescriptionAsync("Sample Project", _repository, 1, text),
        })
        {
            // After a 429 the text that was read is old: it is for the caller to read again.
            var throttled = new TestAdo();
            throttled.Handler.Respond(HttpStatusCode.TooManyRequests, configure: r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero));
            var limited = await Assert.That(() => send(new GitClient(throttled.Http), "Hello")).Throws<AdoApiException>();
            await Assert.That(limited!.WriteMayHaveArrived).IsFalse();
            await Assert.That(throttled.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);

            var ado = new TestAdo();
            ado.Handler.Respond(HttpStatusCode.ServiceUnavailable, configure: r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1)));

            await Assert.That(() => send(new GitClient(ado.Http), " ")).Throws<ArgumentException>();
            var error = await Assert.That(() => send(new GitClient(ado.Http), "Hello")).Throws<AdoApiException>();

            await Assert.That(error!.WriteMayHaveArrived).IsTrue();
            await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Patch);
        }
    }
}
