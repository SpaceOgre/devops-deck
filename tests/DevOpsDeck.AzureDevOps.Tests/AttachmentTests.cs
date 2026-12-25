using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>Uploading a file for a text, and which answered address may be written into it.</summary>
public class AttachmentTests
{
    private const string Id = "5a3c1e00-0000-4000-8000-000000000901";
    private static readonly Guid _repository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");
    private static readonly AdoOrganization _organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

    [Test]
    public async Task A_work_items_file_is_sent_as_its_bytes_with_its_name_in_the_query()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Created, $$"""{ "id": "{{Id}}", "url": "https://dev.azure.com/contoso-test/_apis/wit/attachments/{{Id}}?fileName=a.png" }""");

        var answer = await new WorkItemsClient(ado.Http).UploadAttachmentAsync("Sample Project", 4101, "a.png", "bytes"u8.ToArray());

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/attachments?fileName=a.png&api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/octet-stream");
        await Assert.That(request.Body).IsEqualTo("bytes");
        await Assert.That(answer.Url).EndsWith("?fileName=a.png");
    }

    [Test]
    public async Task A_pull_requests_file_has_its_name_in_the_path_and_an_error_does_not_say_it()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.BadRequest, """{ "message": "No." }""");

        var error = await Assert.ThrowsAsync<AdoApiException>(
            () => new GitClient(ado.Http).UploadAttachmentAsync("Sample Project", _repository, 4821, "secret-plan.png", "bytes"u8.ToArray()));

        await Assert.That(ado.SingleRequest.Uri.AbsolutePath)
            .IsEqualTo($"/contoso-test/Sample%20Project/_apis/git/repositories/{_repository}/pullRequests/4821/attachments/secret-plan.png");
        await Assert.That(error!.RequestPath).DoesNotContain("secret-plan");
        await Assert.That(error.Message).DoesNotContain("secret-plan");
    }

    [Test]
    public async Task An_upload_is_not_sent_again_after_a_503()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.ServiceUnavailable, "{}", configure: r => r.Headers.RetryAfter = new(TimeSpan.FromSeconds(1)));

        var error = await Assert.ThrowsAsync<AdoApiException>(
            () => new WorkItemsClient(ado.Http).UploadAttachmentAsync("Sample Project", 4101, "a.png", "bytes"u8.ToArray()));

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
        await Assert.That(error!.WriteMayHaveArrived).IsTrue();
    }

    [Test]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=a.png", true)]
    [Arguments($"https://dev.azure.com/contoso-test/Sample%20Project/_apis/wit/attachments/{Id}?fileName=a.png", true)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}", true)]
    [Arguments(null, false)]
    [Arguments("", false)]
    [Arguments($"/_apis/wit/attachments/{Id}", false)]
    [Arguments($"http://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}", false)]
    [Arguments($"https://dev.azure.com/other-org/_apis/wit/attachments/{Id}", false)]
    [Arguments($"https://dev.azure.com.example.com/contoso-test/_apis/wit/attachments/{Id}", false)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=b.png", false)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=a.png&x=1", false)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=a.png)%20text", false)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}#a", false)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/attachments/not-an-id", false)]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/workitems/{Id}", false)]
    [Arguments($"https://dev.azure.com/contoso-test/a/b/_apis/wit/attachments/{Id}", false)]
    [Arguments($"https://dev.azure.com/contoso-test/x/../_apis/wit/attachments/{Id}", false)]
    public async Task Only_the_organisations_own_address_of_that_file_is_used(string? answered, bool used) =>
        await Assert.That(AttachmentAddress.OfWorkItem(_organization, answered, "a.png") is not null).IsEqualTo(used);

    [Test]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=blå.png", "blå.png", "?fileName=bl%C3%A5.png")]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=bl%c3%a5.png", "blå.png", "?fileName=bl%")]
    [Arguments($"https://dev.azure.com/contoso-test/Sample Project/_apis/wit/attachments/{Id}?fileName=a.png", "a.png", "/Sample%20Project/_apis/")]
    [Arguments($"https://dev.azure.com/contoso-test/Sample (old)/_apis/wit/attachments/{Id}?fileName=a.png", "a.png", "/Sample%20%28old%29/_apis/")]
    public async Task An_address_is_taken_however_the_answer_escapes_it_and_written_so_that_it_can_stand_in_a_text(string answered, string file, string written)
    {
        var address = AttachmentAddress.OfWorkItem(_organization, answered, file);
        await Assert.That(address?.AbsoluteUri).Contains(written);
        await Assert.That(address!.AbsoluteUri.All(c => char.IsAscii(c) && c is not (' ' or '(' or ')'))).IsTrue();
    }

    [Test]
    [Arguments($"https://dev.azure.com/contoso-test/x/%2e%2e/_apis/wit/attachments/{Id}")]
    [Arguments($"https://dev.azure.com:443/contoso-test/_apis/wit/attachments/{Id}")]
    [Arguments($"https://dev.azure.com/contoso-test\\_apis\\wit\\attachments\\{Id}")]
    [Arguments($" https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}")]
    [Arguments($"https://dev.azure.com/contoso-test/_apis/wit/attachments/{Id}?fileName=a.png)")]
    public async Task An_answer_that_only_becomes_the_address_once_tidied_is_refused(string answered) =>
        await Assert.That(AttachmentAddress.OfWorkItem(_organization, answered, "a.png")).IsNull();

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/attachments/a.png", true)]
    [Arguments("https://dev.azure.com/contoso-test/5a3c1e00-0000-4000-8000-000000000101/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/attachments/a.png", true)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000502/pullRequests/4821/attachments/a.png", false)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4822/attachments/a.png", false)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/attachments/b.png", false)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/attachments/a.png?x=1", false)]
    [Arguments("https://example.com/contoso-test/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/attachments/a.png", false)]
    public async Task Only_that_pull_requests_file_is_used(string answered, bool used) =>
        await Assert.That(AttachmentAddress.OfPullRequest(_organization, answered, _repository, 4821, "a.png") is not null).IsEqualTo(used);
}
