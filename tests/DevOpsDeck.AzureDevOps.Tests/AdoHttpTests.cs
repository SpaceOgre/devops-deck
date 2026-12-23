using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class AdoHttpTests
{
    private const string EmptyList = """{ "count": 0, "value": [] }""";

    [Test]
    public async Task Adds_the_default_api_version()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(EmptyList);

        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/projects?api-version=7.1");
    }

    [Test]
    public async Task A_list_without_value_reads_as_empty()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": 0 }""");

        var projects = await ado.Http.GetListAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(projects).IsEmpty();
    }

    [Test]
    public async Task Api_version_can_be_overridden_per_call()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(EmptyList);

        await ado.Http.GetAsync(
            "_apis/projects",
            AdoJsonContext.Default.AdoListTeamProjectReference,
            new AdoQuery { { "$top", "5" }, { "skipped", null } },
            apiVersion: "7.2-preview.3");

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/_apis/projects?$top=5&api-version=7.2-preview.3");
    }

    [Test]
    public async Task Default_api_version_comes_from_options()
    {
        var handler = new FakeHandler().RespondJson(EmptyList);
        var http = new AdoHttp(
            new HttpClient(handler),
            AdoOrganization.Parse("https://contoso-test.visualstudio.com"),
            new PatCredential(TestAdo.Pat),
            new AdoHttpOptions { ApiVersion = "7.0" });

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(handler.Requests.Single().Uri.AbsoluteUri).IsEqualTo("https://contoso-test.visualstudio.com/_apis/projects?api-version=7.0");
    }

    [Test]
    public async Task Query_values_are_escaped()
    {
        var ado = new TestAdo();

        var uri = ado.Http.BuildUri("_apis/x", new AdoQuery { { "searchCriteria.title", "a&b=c d" } });

        await Assert.That(uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/_apis/x?searchCriteria.title=a%26b%3Dc%20d&api-version=7.1");
    }

    [Test]
    public async Task Query_in_the_path_is_rejected()
    {
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.BuildUri("_apis/x?y=1")).Throws<ArgumentException>();
    }

    [Test]
    public async Task Sends_typed_json_bodies_and_reads_typed_results()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("connectionData.json");
        var body = new IdentityRef("id-1", "Test User", null, null, null);

        var result = await ado.Http.PostAsync(
            "_apis/echo",
            body,
            AdoJsonContext.Default.IdentityRef,
            AdoJsonContext.Default.ConnectionData);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo("""{"id":"id-1","displayName":"Test User"}""");
        await Assert.That(result.AuthenticatedUser.ProviderDisplayName).IsEqualTo("Test User");
    }

    [Test]
    public async Task Put_patch_post_and_delete_use_their_methods()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondFixture("connectionData.json")
            .RespondFixture("connectionData.json")
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.NoContent);
        var body = new IdentityRef("id-1", null, null, null, null);

        await ado.Http.PutAsync("_apis/a", body, AdoJsonContext.Default.IdentityRef, AdoJsonContext.Default.ConnectionData);
        await ado.Http.PatchAsync("_apis/b", body, AdoJsonContext.Default.IdentityRef, AdoJsonContext.Default.ConnectionData);
        await ado.Http.PostWithoutBodyAsync("_apis/c");
        await ado.Http.DeleteAsync("_apis/d");

        var methods = ado.Handler.Requests.Select(r => r.Method.Method).ToArray();
        await Assert.That(string.Join(",", methods)).IsEqualTo("PUT,PATCH,POST,DELETE");
    }

    [Test]
    public async Task Json_patch_is_sent_as_json_patch_media_type()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("connectionData.json");
        JsonPatchOperation[] operations =
        [
            JsonPatchOperation.Test("/rev", 3),
            JsonPatchOperation.Add("/fields/System.State", "Active"),
            JsonPatchOperation.Add("/fields/Microsoft.VSTS.Scheduling.RemainingWork", 1.5),
            JsonPatchOperation.Replace("/fields/System.AssignedTo", null),
            JsonPatchOperation.Remove("/fields/System.Tags"),
        ];

        await ado.Http.PatchJsonPatchAsync("Sample%20Project/_apis/wit/workitems/42", operations, AdoJsonContext.Default.ConnectionData);

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.ContentType).IsEqualTo("application/json-patch+json");
        await Assert.That(request.Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":3},{"op":"add","path":"/fields/System.State","value":"Active"},{"op":"add","path":"/fields/Microsoft.VSTS.Scheduling.RemainingWork","value":1.5},{"op":"replace","path":"/fields/System.AssignedTo","value":null},{"op":"remove","path":"/fields/System.Tags"}]""");
    }

    [Test]
    public async Task Asks_for_json_and_identifies_itself()
    {
        var ado = new TestAdo();
        string? accept = null;
        string? userAgent = null;
        ado.Handler.Respond(request =>
        {
            accept = request.Headers.Accept.ToString();
            userAgent = request.Headers.UserAgent.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(EmptyList) };
        });

        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(accept).IsEqualTo("application/json");
        await Assert.That(userAgent).StartsWith("DevOpsDeck/");
    }

    [Test]
    public async Task Shared_client_uses_http2_by_default()
    {
        using var client = AdoHttp.CreateHttpClient();

        await Assert.That(client.DefaultRequestVersion).IsEqualTo(HttpVersion.Version20);
        await Assert.That(client.DefaultVersionPolicy).IsEqualTo(HttpVersionPolicy.RequestVersionOrLower);
        await Assert.That(client.Timeout).IsEqualTo(TimeSpan.FromSeconds(60));
    }

    [Test]
    public async Task Request_uses_the_clients_http_version()
    {
        var handler = new FakeHandler().RespondJson(EmptyList);
        using var client = new HttpClient(handler) { DefaultRequestVersion = HttpVersion.Version20 };
        var http = new AdoHttp(client, AdoOrganization.Parse("https://dev.azure.com/contoso-test"), new PatCredential(TestAdo.Pat));

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(handler.Requests.Single().Version).IsEqualTo(HttpVersion.Version20);
    }

    [Test]
    public async Task Cancellation_is_passed_through()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(EmptyList);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.That(() => ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference, cancellationToken: cancellation.Token))
            .Throws<OperationCanceledException>();
    }

    [Test]
    public async Task Paging_follows_the_continuation_token_header()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondFixture("projects-page1.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "token/2=="))
            .RespondFixture("projects-page2.json");

        var projects = new List<TeamProjectReference>();
        await foreach (var project in ado.Http.GetPagedAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference))
        {
            projects.Add(project);
        }

        await Assert.That(projects.Count).IsEqualTo(3);
        await Assert.That(projects[2].Name).IsEqualTo("Third Project");
        await Assert.That(ado.Handler.Requests[0].Uri.Query).IsEqualTo("?api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).IsEqualTo("?continuationToken=token%2F2%3D%3D&api-version=7.1");
    }

    [Test]
    public async Task Paging_stops_when_the_server_repeats_a_token()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondFixture("projects-page1.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "same"))
            .RespondFixture("projects-page2.json", r => r.Headers.Add(AdoHttp.ContinuationTokenHeader, "same"));

        var count = 0;
        await foreach (var _ in ado.Http.GetPagedAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference))
        {
            count++;
        }

        await Assert.That(count).IsEqualTo(3);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Skip_paging_requests_pages_until_a_short_one()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("teams.json").RespondJson(EmptyList);

        var names = new List<string>();
        await foreach (var team in ado.Http.GetPagedBySkipAsync("_apis/projects/p/teams", AdoJsonContext.Default.AdoListWebApiTeam, pageSize: 2))
        {
            names.Add(team.Name);
        }

        await Assert.That(names.Count).IsEqualTo(2);
        await Assert.That(ado.Handler.Requests[0].Uri.Query).IsEqualTo("?$top=2&$skip=0&api-version=7.1");
        await Assert.That(ado.Handler.Requests[1].Uri.Query).IsEqualTo("?$top=2&$skip=2&api-version=7.1");
    }

    [Test]
    public async Task Envelope_maps_to_AdoList()
    {
        var list = JsonSerializer.Deserialize(Fixture.Read("teams.json"), AdoJsonContext.Default.AdoListWebApiTeam)!;

        await Assert.That(list.Count).IsEqualTo(2);
        await Assert.That(list.Value.Count).IsEqualTo(2);
    }
}
