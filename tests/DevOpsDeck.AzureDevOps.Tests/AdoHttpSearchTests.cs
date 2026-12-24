using System.Net;
using System.Net.Http.Headers;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The third exception to "the credential goes only to the organisation's own host":
/// <see cref="AdoOrganization.IsSearch"/> and <see cref="AdoHttp.PostSearchAsync{T}"/> send it to exactly the three Search
/// addresses the app builds (<see cref="AdoOrganization.SearchUri"/>) for the connected project and refuse everything else
/// before the token is read; <see cref="AdoOrganization.Owns"/> and the other two exceptions do not accept them.
/// </summary>
public class AdoHttpSearchTests
{
    private const string Project = "Sample Project";
    private const string Root = "https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/";
    private const string Built = Root + "workitemsearchresults?api-version=7.1";

    [Test]
    [Arguments("https://dev.azure.com/contoso-test")]
    [Arguments("https://contoso-test.visualstudio.com")]
    public async Task The_three_built_addresses_are_the_documented_ones_for_either_url_form(string organization)
    {
        var org = AdoOrganization.Parse(organization);

        var built = new[] { AdoSearchKind.WorkItems, AdoSearchKind.Code, AdoSearchKind.Wiki }.Select(k => org.SearchUri(Project, k)).ToList();

        await Assert.That(built.Select(u => u.AbsoluteUri)).IsEquivalentTo(
            [Built, Root + "codesearchresults?api-version=7.1", Root + "wikisearchresults?api-version=7.1"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        foreach (var uri in built)
        {
            await Assert.That(org.IsSearch(uri, Project)).IsTrue();
            await Assert.That(org.Owns(uri)).IsFalse();
            await Assert.That(org.IsGraphAvatar(uri)).IsFalse();
            await Assert.That(org.IsIdentitiesRead(uri)).IsFalse();
        }
    }

    [Test]
    [Arguments("Åland Team")]
    [Arguments("A/B")]
    [Arguments("What?#%")]
    [Arguments("Tools (old)!'*")]
    public async Task A_project_name_is_one_escaped_segment(string project)
    {
        var org = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        var uri = org.SearchUri(project, AdoSearchKind.Code);

        await Assert.That(uri.AbsolutePath.Split('/').Length).IsEqualTo(6);
        await Assert.That(org.IsSearch(uri, project)).IsTrue();
        await Assert.That(org.IsSearch(uri, Project)).IsFalse();
    }

    [Test]
    public async Task A_dot_segment_is_no_project()
    {
        var org = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(() => org.SearchUri("..", AdoSearchKind.Code)).Throws<ArgumentException>();
        await Assert.That(() => org.SearchUri(" ", AdoSearchKind.Code)).Throws<ArgumentException>();
        await Assert.That(org.IsSearch(new Uri(Built), "..")).IsFalse();
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com.attacker.example/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://evil-almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://x.almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch-dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://vssps.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("http://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com:8443/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com:443/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://user@almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com@attacker.example/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/other-org/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Other%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project%2F_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test%2FSample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/x/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults/?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/packagesearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/commitsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/other-org/../contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/%2e%2e/search/workitemsearchresults?api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.0")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1&$top=1000")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?x=1&api-version=7.1")]
    [Arguments("https://almsearch.dev.azure.com/contoso-test/Sample%20Project/_apis/search/workitemsearchresults?api-version=7.1#x")]
    public async Task Anything_but_a_built_address_is_refused_before_the_token_is_read(string address)
    {
        var credential = new CountingCredential();
        var ado = new TestAdo(credential: credential);
        var uri = new Uri(address);

        await Assert.That(ado.Http.Organization.IsSearch(uri, Project)).IsFalse();
        await Assert.That(() => Send(ado, uri)).Throws<ArgumentException>();

        await Assert.That(credential.Reads).IsEqualTo(0);
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task A_search_is_a_post_with_the_credential_the_text_and_the_project_filter()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":1,"results":[{"fields":{"system.id":"4101","system.title":"Export invoices"}}],"infoCode":0}""");

        var answer = await new SearchClient(ado.Http).SearchWorkItemsAsync(Project, "invoice", 10, CancellationToken.None);

        var request = ado.Handler.Requests.Single();
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Built);
        await Assert.That(request.Body).IsEqualTo("""{"searchText":"invoice","$skip":0,"$top":10,"filters":{"System.TeamProject":["Sample Project"]}}""");
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
        await Assert.That(answer.Count).IsEqualTo(1);
        await Assert.That(answer.Results![0].Fields!["system.id"].GetString()).IsEqualTo("4101");
    }

    [Test]
    public async Task Code_and_wiki_filter_on_the_project_too()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"results":[]}""").RespondJson("""{"count":0,"results":[]}""");
        var client = new SearchClient(ado.Http);

        await client.SearchCodeAsync(Project, "a", 10, CancellationToken.None);
        await client.SearchWikiAsync(Project, "a", 10, CancellationToken.None);

        await Assert.That(ado.Handler.Requests.Select(r => r.Uri.AbsoluteUri)).IsEquivalentTo(
            [Root + "codesearchresults?api-version=7.1", Root + "wikisearchresults?api-version=7.1"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(ado.Handler.Requests.All(r => r.Body!.Contains("\"filters\":{\"Project\":[\"Sample Project\"]}", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task A_code_search_in_one_repository_filters_on_its_name_beside_the_project()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"results":[]}""");

        await new SearchClient(ado.Http).SearchCodeAsync(Project, "a", 10, CancellationToken.None, repository: "orders-api");

        var request = ado.Handler.Requests.Single();
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(Root + "codesearchresults?api-version=7.1");
        await Assert.That(request.Body).IsEqualTo("""{"searchText":"a","$skip":0,"$top":10,"filters":{"Project":["Sample Project"],"Repository":["orders-api"]}}""");
    }

    /// <summary>The desktop's body stays as it was; the code around a hit is one word more in it.</summary>
    [Test]
    public async Task The_code_around_a_hit_comes_only_when_it_is_asked_for()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"results":[]}""").RespondJson("""{"count":1,"results":[{"fileName":"a.cs","repository":{"id":"7","name":"r"},"matches":{"content":[{"charOffset":3}]}}]}""");
        var client = new SearchClient(ado.Http);

        await client.SearchCodeAsync(Project, "a", 10, CancellationToken.None);
        var answer = await client.SearchCodeAsync(Project, "a", 10, CancellationToken.None, withSnippets: true);

        await Assert.That(ado.Handler.Requests[0].Body).DoesNotContain("includeSnippet");
        await Assert.That(ado.Handler.Requests[1].Body).EndsWith(",\"includeSnippet\":true}");
        await Assert.That(answer.Results![0].Repository!.Id).IsEqualTo("7");
        await Assert.That(answer.Results[0].Matches!.Value.GetProperty("content")[0].GetProperty("charOffset").GetInt32()).IsEqualTo(3);
    }

    [Test]
    public async Task A_refusal_says_its_status_and_keeps_no_organisation_project_or_text_in_the_path()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Forbidden, """{"message":"denied","typeKey":"AccessCheckException"}""");

        var error = await Assert.That(() => new SearchClient(ado.Http).SearchCodeAsync(Project, "secret words", 10, CancellationToken.None))
            .Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.Forbidden);
        await Assert.That(error.RequestPath).IsEqualTo("POST almsearch.dev.azure.com/_apis/search/codesearchresults");
    }

    [Test]
    public async Task A_redirect_is_a_failure_and_a_throttled_search_is_not_retried()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.TemporaryRedirect).Respond(HttpStatusCode.TooManyRequests);
        var client = new SearchClient(ado.Http);

        var redirected = await Assert.That(() => client.SearchWikiAsync(Project, "a", 10, CancellationToken.None)).Throws<AdoApiException>();
        var throttled = await Assert.That(() => client.SearchWikiAsync(Project, "a", 10, CancellationToken.None)).Throws<AdoApiException>();

        await Assert.That(redirected!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(throttled!.Kind).IsEqualTo(AdoErrorKind.RateLimited);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(ado.Delays).IsEmpty();
    }

    [Test]
    public async Task The_other_reads_never_send_the_token_to_the_search_host()
    {
        var credential = new CountingCredential();
        var ado = new TestAdo(credential: credential);
        var uri = new Uri(Built);

        await Assert.That(() => ado.Http.GetFileAsync(uri, 1024, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(() => ado.Http.GetGraphAvatarAsync(uri, AdoJsonContext.Default.GraphAvatar, 1024, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(() => ado.Http.GetIdentitiesAsync(uri, AdoJsonContext.Default.AdoListIdentityRead, 1024, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(credential.Reads).IsEqualTo(0);
    }

    private static Task<WorkItemSearchResponse> Send(TestAdo ado, Uri uri) => ado.Http.PostSearchAsync(
        uri,
        Project,
        new SearchRequest("invoice", 0, 10, new Dictionary<string, IReadOnlyList<string>>()),
        AdoJsonContext.Default.WorkItemSearchResponse,
        1024,
        CancellationToken.None);

    private sealed class CountingCredential : IAdoCredential
    {
        public int Reads { get; private set; }

        public ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return new ValueTask<AuthenticationHeaderValue>(new AuthenticationHeaderValue("Basic", "eA=="));
        }

        public string Redact(string text) => text;
    }
}
