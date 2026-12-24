using System.Net;
using System.Net.Http.Json;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>What is not a listed read does not leave the phone, whatever asks for it.</summary>
public sealed class ReadOnlyHandlerTests
{
    private const string Repository = "5a3c1e00-0000-4000-8000-000000000201";
    private const string Base = "https://dev.azure.com/fabrikam-sample/";
    private const string Search = "https://almsearch.dev.azure.com/fabrikam-sample/";

    private static readonly string[] _methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    [Test]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/git/pullrequests/4821")]
    [Arguments("PUT", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/reviewers/me")]
    [Arguments("DELETE", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/labels/x")]
    [Arguments("POST", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/threads")]
    [Arguments("POST", Base + "Sample%20Project/_apis/git/repositories/" + Repository + "/pullRequests/4821/statuses")]
    [Arguments("PATCH", Base + "_apis/wit/workitemsbatch")]
    [Arguments("POST", Base + "_apis/wit/$batch")]
    [Arguments("PATCH", Base + "_apis/wit/workitems/4110")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workitems/$Task")]
    [Arguments("POST", Base + "Sample%20Project/_apis/pipelines/7/runs")]
    [Arguments("GET", Base + "Sample%20Project/_apis/build/definitions")]
    [Arguments("POST", Base + "Sample%20Project/_apis/build/builds")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/build/builds/9117")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/build/builds/9117/stages/Deploy")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/pipelines/approvals")]
    [Arguments("POST", Base + "Sample%20Project/_apis/pipelines/approvals")]
    [Arguments("PATCH", Base + "Sample%20Project/_apis/test/runs/1")]
    [Arguments("GET", "https://dev.azure.com/another/_apis/connectionData")]
    [Arguments("GET", "https://images.example.com/_apis/connectionData")]
    [Arguments("GET", "http://dev.azure.com/fabrikam-sample/_apis/connectionData")]
    [Arguments("GET", Base + "a%2F_apis%2Fbuild/_apis/git/pullrequests")]
    [Arguments("GET", "https://vssps.dev.azure.com/another/_apis/identities?identityIds=x")]
    [Arguments("DELETE", "https://vssps.dev.azure.com/fabrikam-sample/_apis/graph/Subjects/aad.x/avatars")]
    [Arguments("POST", Search + "Another%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "_apis/search/workitemsearchresults")]
    [Arguments("POST", "https://almsearch.dev.azure.com/another/Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", "http://almsearch.dev.azure.com/fabrikam-sample/Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/search/codesearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/search/wikisearchresults")]
    [Arguments("GET", Search + "Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Search + "Sample%20Project/_apis/wit/wiql")]
    [Arguments("POST", Base + "Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("POST", Base + "Sample%20Project/_apis/wit/workItems/4110/comments")]
    public async Task It_refuses_what_is_not_listed(string method, string address)
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        using var request = new HttpRequestMessage(new HttpMethod(method), address);

        await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    [Arguments("X-HTTP-Method-Override", false)]
    [Arguments("x-http-method-override", true)]
    [Arguments("X-HTTP-Method", false)]
    [Arguments("X-Method-Override", true)]
    public async Task It_refuses_a_listed_post_that_asks_to_be_another_method(string header, bool isOnContent)
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        using var request = new HttpRequestMessage(HttpMethod.Post, Base + "_apis/wit/workitemsbatch") { Content = JsonContent.Create("x") };
        await Assert.That(isOnContent
            ? request.Content.Headers.TryAddWithoutValidation(header, "PATCH")
            : request.Headers.TryAddWithoutValidation(header, "PATCH")).IsTrue();

        await Assert.That(async () => await client.SendAsync(request)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    public async Task Every_listed_request_passes_and_no_other_method_on_its_address_does()
    {
        foreach (var listed in PhoneRequests.All)
        {
            var path = string.Join('/', listed.Path.Split('/').Select(s => s switch
            {
                "{name}" => "x",
                "{n}" => "7",
                "{id}" => Repository,
                _ => s,
            }));
            var uri = listed.Client switch
            {
                "IdentitiesClient.ReadAsync" => Organisation().IdentitiesUri([Guid.Parse(Repository)]),
                "AvatarClient.GetAvatarAsync" => Organisation().GraphAvatarUri("aad.x"),
                "SearchClient.SearchWorkItemsAsync" => Organisation().SearchUri("x", AdoSearchKind.WorkItems),
                "SearchClient.SearchCodeAsync" => Organisation().SearchUri("x", AdoSearchKind.Code),
                _ => new Uri(Base + path),
            };
            await Assert.That(PhoneRequests.Find(Organisation(), "x", listed.Method, uri)).IsNotNull().Because(listed.Path);
            foreach (var method in _methods.Where(m => m != listed.Method))
            {
                await Assert.That(PhoneRequests.Find(Organisation(), "x", method, uri)).IsNull().Because($"{method} {listed.Path}");
            }
        }
    }

    /// <summary>A token that is only being checked has no project yet, so nothing can be searched with it.</summary>
    [Test]
    public async Task Without_a_project_there_is_no_search()
    {
        var uri = Organisation().SearchUri("x", AdoSearchKind.WorkItems);
        await Assert.That(PhoneRequests.Find(Organisation(), "x", "POST", uri)).IsNotNull();
        await Assert.That(PhoneRequests.Find(Organisation(), null, "POST", uri)).IsNull();
    }

    /// <summary>The clients' own writes, asked for through the phone's transport: refused, not sent and not taken for a lost network.</summary>
    [Test]
    public async Task A_client_cannot_write_through_it()
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var http = new AdoHttp(client, Organisation(), new PatCredential("fixture-token"), PhoneSession.Options(TimeProvider.System));
        var connection = new ActiveConnection(http, "Sample Project", Guid.NewGuid(), "Sample Project Team", Guid.NewGuid());
        var repository = Guid.Parse(Repository);

        await Assert.That(async () => await connection.Git.SetThreadStatusAsync("Sample Project", repository, 4821, 1, CommentThreadStatus.Fixed)).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.AddCommentAsync("Sample Project", repository, 4821, 1, "text")).Throws<RequestRefusedException>();
        await Assert.That(async () => await connection.Git.SetVoteAsync("Sample Project", repository, 4821, Guid.NewGuid(), 10)).Throws<RequestRefusedException>();
        await Assert.That(network.Sent).IsEqualTo(0);
    }

    [Test]
    public async Task What_it_says_holds_no_address()
    {
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var refused = await Assert.That(async () => await client.GetAsync(new Uri(Base + "secret-project/_apis/x?text=secret-words"))).Throws<RequestRefusedException>();
        await Assert.That(refused!.Message).DoesNotContain("secret");
    }

    private static AdoOrganization Organisation() =>
        AdoOrganization.TryParse(Base, out var organisation, out var error) ? organisation : throw new InvalidOperationException(error);
}
