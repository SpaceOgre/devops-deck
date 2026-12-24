using System.Net;
using System.Net.Http.Headers;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// A changed file's two sides for the diff viewer: Blobs - Get and Items - Get as bytes, bounded
/// (<see cref="AdoHttp.GetBytesAsync"/>), on the organisation's own host only; and the iteration's commits and the
/// change's old object id they are read by.
/// </summary>
public class GitContentTests
{
    private static readonly Guid _repositoryId = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000501");
    private const string Blob = "00000000000000000000000000000000000000AB";
    private const string Commit = "c000000000000000000000000000000000004821";

    private static Func<HttpRequestMessage, HttpResponseMessage> Bytes(byte[] body, string mediaType = "application/octet-stream", bool declareLength = true) => _ =>
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        if (!declareLength)
        {
            content.Headers.ContentLength = null;
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    };

    [Test]
    public async Task A_blob_is_read_by_its_object_id_as_bytes_with_the_token_on_the_organisations_host()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(Bytes([0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n']));

        var bytes = await new GitClient(ado.Http).GetBlobAsync("Sample Project", _repositoryId, Blob, 1024);

        await Assert.That(bytes).IsEquivalentTo(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n' });
        var request = ado.SingleRequest;
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/blobs/00000000000000000000000000000000000000ab?$format=octetstream&api-version=7.1");
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
    }

    [Test]
    public async Task A_file_at_a_commit_is_read_by_path_with_the_path_escaped()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(Bytes("x"u8.ToArray()));

        await new GitClient(ado.Http).GetItemContentAsync("Sample Project", _repositoryId, "/src/Å & B/Retry Policy.cs", Commit, 1024);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/items?path=%2Fsrc%2F%C3%85%20%26%20B%2FRetry%20Policy.cs&versionDescriptor.version={Commit}&versionDescriptor.versionType=commit&download=false&api-version=7.1");
    }

    [Test]
    public async Task A_folder_on_a_branch_is_read_one_level_deep()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":2,"value":[{"objectId":"1","gitObjectType":"tree","path":"/C# å","isFolder":true},{"objectId":"2","gitObjectType":"blob","path":"/C# å/100 %.md"}]}""");

        var items = await new GitClient(ado.Http).ListItemsAsync("Sample Project", _repositoryId, "/C# å", "release/2.8 #1");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/items?scopePath=%2FC%23%20%C3%A5&recursionLevel=oneLevel&versionDescriptor.version=release%2F2.8%20%231&versionDescriptor.versionType=branch&api-version=7.1");
        await Assert.That(items[0]).IsEqualTo(new GitItem("/C# å", true, GitObjectType.Tree, "1"));
        await Assert.That(items[1]).IsEqualTo(new GitItem("/C# å/100 %.md", null, GitObjectType.Blob, "2"));
    }

    [Test]
    public async Task A_file_on_a_branch_is_read_by_path_and_capped()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(Bytes(new byte[2048]));

        await Assert.That(await new GitClient(ado.Http).GetBranchItemContentAsync("Sample Project", _repositoryId, "/a b.cs", "feature/x", 1024)).IsNull();

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            $"https://dev.azure.com/contoso-test/Sample%20Project/_apis/git/repositories/{_repositoryId:D}/items?path=%2Fa%20b.cs&versionDescriptor.version=feature%2Fx&versionDescriptor.versionType=branch&download=false&api-version=7.1");
    }

    [Test]
    [Arguments("abc")]
    [Arguments("00000000000000000000000000000000000000zz")]
    [Arguments("../../_apis/projects?x=0000000000000000000")]
    public async Task Only_a_forty_hex_digit_id_is_put_in_the_address(string id)
    {
        var ado = new TestAdo();
        var git = new GitClient(ado.Http);

        await Assert.That(() => git.GetBlobAsync("Sample Project", _repositoryId, id, 1024)).Throws<ArgumentException>();
        await Assert.That(() => git.GetItemContentAsync("Sample Project", _repositoryId, "/a.cs", id, 1024)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
        await Assert.That(GitClient.IsObjectId(Blob)).IsTrue();
    }

    [Test]
    public async Task A_side_over_the_cap_gives_null_whether_declared_or_streamed()
    {
        var declared = new TestAdo();
        declared.Handler.Respond(Bytes(new byte[2048]));
        var streamed = new TestAdo();
        streamed.Handler.Respond(Bytes(new byte[2048], declareLength: false));
        var exact = new TestAdo();
        exact.Handler.Respond(Bytes(new byte[1024]));

        await Assert.That(await new GitClient(declared.Http).GetBlobAsync("P", _repositoryId, Blob, 1024)).IsNull();
        await Assert.That(await new GitClient(streamed.Http).GetBlobAsync("P", _repositoryId, Blob, 1024)).IsNull();
        await Assert.That((await new GitClient(exact.Http).GetBlobAsync("P", _repositoryId, Blob, 1024))!.Length).IsEqualTo(1024);
    }

    [Test]
    public async Task A_sign_in_page_is_not_taken_for_the_file()
    {
        var html = new TestAdo();
        html.Handler.Respond(HttpStatusCode.OK, "<html><body>Sign in</body></html>", "text/html");
        var nonAuthoritative = new TestAdo();
        nonAuthoritative.Handler.Respond(HttpStatusCode.NonAuthoritativeInformation, "x", "application/octet-stream");

        var first = await Assert.That(() => new GitClient(html.Http).GetBlobAsync("P", _repositoryId, Blob, 1024)).Throws<AdoApiException>();
        var second = await Assert.That(() => new GitClient(nonAuthoritative.Http).GetBlobAsync("P", _repositoryId, Blob, 1024)).Throws<AdoApiException>();
        await Assert.That(first!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(second!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    public async Task A_file_that_is_itself_html_comes_back_as_its_bytes()
    {
        // Azure DevOps serves a blob as application/octet-stream: only that content type says what it is, never a first
        // character '<' (which the text and JSON reads take for a sign-in page).
        var page = "<!DOCTYPE html>\n<html><body>Docs</body></html>\n"u8.ToArray();
        var ado = new TestAdo();
        ado.Handler.Respond(Bytes(page));

        var read = await new GitClient(ado.Http).GetBlobAsync("P", _repositoryId, Blob, 1024);

        await Assert.That(read).IsEquivalentTo(page);
    }

    [Test]
    public async Task A_throttled_read_is_retried_as_every_read_is()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2)))
            .Respond(Bytes([1, 2, 3]));

        var read = await new GitClient(ado.Http).GetBlobAsync("P", _repositoryId, Blob, 1024);

        await Assert.That(read).IsEquivalentTo(new byte[] { 1, 2, 3 });
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests.All(r => r.Uri.Host == "dev.azure.com")).IsTrue();
    }

    [Test]
    public async Task A_missing_side_is_an_error_naming_no_token()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.NotFound, """{ "message": "TF401174: The item could not be found." }""");

        var error = await Assert.That(() => new GitClient(ado.Http).GetItemContentAsync("P", _repositoryId, "/a.cs", Commit, 1024)).Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.NotFound);
        await Assert.That(error.Message).DoesNotContain(TestAdo.Pat);
    }

    [Test]
    public async Task The_iterations_carry_their_commits_and_a_change_its_old_object_id()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            { "count": 1, "value": [ { "id": 3, "description": "Tests",
                "sourceRefCommit": { "commitId": "5000000000000000000000000000000000004821" },
                "targetRefCommit": { "commitId": "7000000000000000000000000000000000004821" },
                "commonRefCommit": { "commitId": "c000000000000000000000000000000000004821" } } ] }
            """);
        ado.Handler.RespondJson("""
            { "changeEntries": [ { "changeTrackingId": 7, "changeId": 1, "changeType": "edit, rename", "originalPath": "/a/Old.cs",
                "item": { "path": "/a/New.cs", "objectId": "aa", "originalObjectId": "bb" } } ] }
            """);
        var git = new GitClient(ado.Http);

        var iteration = (await git.ListIterationsAsync("P", _repositoryId, 4821)).Single();
        var change = (await git.GetIterationChangesAsync("P", _repositoryId, 4821, 3, top: 1000)).ChangeEntries!.Single();

        await Assert.That(iteration.SourceRefCommit!.CommitId).IsEqualTo("5000000000000000000000000000000000004821");
        await Assert.That(iteration.CommonRefCommit!.CommitId).IsEqualTo("c000000000000000000000000000000000004821");
        await Assert.That(iteration.TargetRefCommit!.CommitId).IsEqualTo("7000000000000000000000000000000000004821");
        await Assert.That(change.ChangeTrackingId).IsEqualTo(7);
        await Assert.That(change.Item!.ObjectId).IsEqualTo("aa");
        await Assert.That(change.Item.OriginalObjectId).IsEqualTo("bb");
    }
}
