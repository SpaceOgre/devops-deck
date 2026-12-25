using System.Net;
using System.Text;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>The Wiki area's writes (<see cref="WikiClient"/>): a save always names the version it replaces, and nothing is sent twice.</summary>
public class WikiClientWriteTests
{
    private const string Page = """{"path":"/On call","content":"new"}""";
    private const string Pages = "https://dev.azure.com/contoso-test/Sample%20Project/_apis/wiki/wikis/0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01/pages";

    private static readonly Guid _wiki = new("0f3c1d7a-4f0e-4f5e-9a53-6b2f7f0c1a01");

    [Test]
    [Arguments("\"abc123\"")]
    [Arguments("abc123")]
    [Arguments("W/\"abc123\"")]
    public async Task The_version_read_is_the_one_a_save_names_as_it_was_written(string version)
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Page, r => r.Headers.TryAddWithoutValidation("ETag", version));
        ado.Handler.RespondJson(Page, r => r.Headers.TryAddWithoutValidation("ETag", "\"next\""));
        var client = new WikiClient(ado.Http);

        var read = await client.GetPageToEditAsync("Sample Project", _wiki, "/On call", "main");
        var saved = await client.SavePageAsync("Sample Project", _wiki, "/On call", "main", "new", read.Version!, " Said more ");

        await Assert.That(read.Version).IsEqualTo(version);
        await Assert.That(saved.Version).IsEqualTo("\"next\"");
        var sent = ado.Handler.Requests[1];
        await Assert.That(sent.Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(sent.IfMatch).IsEqualTo(version);
        await Assert.That(sent.Body).IsEqualTo("""{"content":"new"}""");
        await Assert.That(sent.Uri.AbsoluteUri).IsEqualTo(
            Pages + "?path=%2FOn%20call&comment=Said%20more&versionDescriptor.version=main&versionDescriptor.versionType=branch&api-version=7.1");
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("*")]
    [Arguments("\"*\"")]
    public async Task A_save_without_a_real_version_is_never_sent(string version)
    {
        var ado = new TestAdo();

        await Assert.That(() => new WikiClient(ado.Http).SavePageAsync("P", _wiki, "/On call", null, "new", version, null)).Throws<ArgumentException>();

        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task A_new_page_names_no_version_and_the_answer_says_whether_it_was_created()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Created, Page);
        ado.Handler.Respond(HttpStatusCode.OK, Page);
        var client = new WikiClient(ado.Http);

        var created = await client.CreatePageAsync("P", _wiki, "/On call", null, "new", null);
        var replaced = await client.CreatePageAsync("P", _wiki, "/On call", null, "new", null);

        await Assert.That(created.IsCreated).IsTrue();
        await Assert.That(replaced.IsCreated).IsFalse();
        await Assert.That(ado.Handler.Requests[0].IfMatch).IsNull();
        await Assert.That(ado.Handler.Requests[0].Uri.Query).IsEqualTo("?path=%2FOn%20call&api-version=7.1");
    }

    [Test]
    public async Task The_page_the_wiki_starts_from_is_never_written()
    {
        var ado = new TestAdo();
        var client = new WikiClient(ado.Http);

        await Assert.That(() => client.SavePageAsync("P", _wiki, WikiClient.Root, null, "new", "v1", null)).Throws<ArgumentException>();
        await Assert.That(() => client.CreatePageAsync("P", _wiki, WikiClient.Root, null, "new", null)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.PreconditionFailed)]
    public async Task A_save_that_is_not_answered_with_the_page_is_not_sent_again(HttpStatusCode status)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(status, "{}", configure: r =>
        {
            r.Headers.RetryAfter = new(TimeSpan.Zero);
            r.Headers.Location = new Uri(Pages);
        });

        await Assert.That(() => new WikiClient(ado.Http).SavePageAsync("P", _wiki, "/On call", null, "new", "v1", null)).Throws<AdoApiException>();

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_picture_is_sent_as_Base64_and_once()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Created, """{"name":"a.png","path":"/.attachments/a.png"}""");
        byte[] picture = [0x89, 0x50, 0x00, 0xFF];

        var uploaded = await new WikiClient(ado.Http).UploadAttachmentAsync("P", _wiki, "main", "a.png", picture);

        await Assert.That(uploaded.Path).IsEqualTo("/.attachments/a.png");
        var sent = ado.SingleRequest;
        await Assert.That(sent.Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(sent.ContentType).IsEqualTo("application/octet-stream");
        await Assert.That(sent.Body).IsEqualTo(Convert.ToBase64String(picture));
        await Assert.That(sent.Uri.Query).IsEqualTo("?name=a.png&versionDescriptor.version=main&versionDescriptor.versionType=branch&api-version=7.1");
    }

    [Test]
    [Arguments("/.attachments/a.png", "/", true)]
    [Arguments("/.attachments/a.png", "/docs", true)]
    [Arguments("/docs/.attachments/a.png", "/docs", true)]
    [Arguments("/docs/.attachments/a.png", "/", false)]
    [Arguments("/.attachments/b.png", "/", false)]
    [Arguments("https://example.com/.attachments/a.png", "/", false)]
    [Arguments("//example.com/.attachments/a.png", "/", false)]
    [Arguments("/.attachments/../a.png", "/", false)]
    [Arguments(null, "/", false)]
    public async Task Only_the_path_of_the_file_sent_goes_into_a_text(string? answered, string folder, bool isTaken) =>
        await Assert.That(AttachmentAddress.OfWiki(answered, folder, "a.png")).IsEqualTo(isTaken ? answered : null);
}
