using System.Net;
using System.Text;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The second exception to "the credential goes only to the organisation's own host": <see
/// cref="AdoOrganization.IsIdentitiesRead"/> and <see cref="AdoHttp.GetIdentitiesAsync{T}"/> send it
/// to exactly the Identities - Read Identities address the app builds (<see cref="AdoOrganization.IdentitiesUri"/>) and
/// refuse everything else before anything is sent; <see cref="AdoOrganization.Owns"/>, <see cref="AdoHttp.GetFileAsync"/>
/// and the Graph avatar read do not accept it.
/// </summary>
public class AdoHttpIdentitiesTests
{
    private const string A = "7b1d2e000000400080000000000000a1";
    private const string B = "7b1d2e000000400080000000000000a2";
    private const string Tail = "&queryMembership=None&api-version=7.1";
    private const string Path = "https://vssps.dev.azure.com/contoso-test/_apis/identities";
    private const string Built = Path + "?identityIds=" + A + "," + B + Tail;

    private static readonly Guid[] _ids = [Guid.Parse(A), Guid.Parse(B)];

    [Test]
    [Arguments("https://dev.azure.com/contoso-test")]
    [Arguments("https://contoso-test.visualstudio.com")]
    public async Task The_built_address_is_the_documented_one_on_the_identity_service_for_either_url_form(string organization)
    {
        var org = AdoOrganization.Parse(organization);

        var uri = org.IdentitiesUri(_ids);

        await Assert.That(uri.AbsoluteUri).IsEqualTo(Built);
        await Assert.That(org.IsIdentitiesRead(uri)).IsTrue();
        await Assert.That(org.Owns(uri)).IsFalse();
        await Assert.That(org.IsGraphAvatar(uri)).IsFalse();
    }

    [Test]
    public async Task The_app_builds_only_up_to_the_maximum_of_different_ids()
    {
        var org = AdoOrganization.Parse("https://dev.azure.com/contoso-test");
        var max = Enumerable.Range(1, AdoOrganization.MaxIdentityIds).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();

        await Assert.That(org.IsIdentitiesRead(org.IdentitiesUri(max))).IsTrue();
        await Assert.That(() => org.IdentitiesUri([.. max, Guid.NewGuid()])).Throws<ArgumentException>();
        await Assert.That(() => org.IdentitiesUri([])).Throws<ArgumentException>();
        await Assert.That(() => org.IdentitiesUri([Guid.Empty])).Throws<ArgumentException>();
        await Assert.That(() => org.IdentitiesUri([_ids[0], _ids[0]])).Throws<ArgumentException>();
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]                      // the organisation's own host
    [Arguments("https://vssps.dev.azure.com.attacker.example/contoso-test/_apis/identities?identityIds=" + A + Tail)] // look-alike: a prefix
    [Arguments("https://evil-vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]             // look-alike: a longer name
    [Arguments("https://x.vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]                // a longer host
    [Arguments("https://vssps-dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]                  // one character off
    [Arguments("https://people.example.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]                   // another host
    [Arguments("http://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]                   // http
    [Arguments("https://vssps.dev.azure.com:8443/contoso-test/_apis/identities?identityIds=" + A + Tail)]             // another port
    [Arguments("https://vssps.dev.azure.com:443/contoso-test/_apis/identities?identityIds=" + A + Tail)]              // a port written in
    [Arguments("https://user@vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]             // user info
    [Arguments("https://vssps.dev.azure.com@attacker.example/contoso-test/_apis/identities?identityIds=" + A + Tail)] // user info: another host
    [Arguments("https://vssps.dev.azure.com/other-org/_apis/identities?identityIds=" + A + Tail)]                     // another organisation
    [Arguments("https://vssps.dev.azure.com/contoso-test-other/_apis/identities?identityIds=" + A + Tail)]            // a longer name
    [Arguments("https://vssps.dev.azure.com/_apis/identities?identityIds=" + A + Tail)]                               // no organisation
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/identities?identityIds=" + A + Tail)]            // another path
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities/" + A + "?identityIds=" + A + Tail)]       // an extra segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/x/_apis/identities?identityIds=" + A + Tail)]                // an extra segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities/?identityIds=" + A + Tail)]                 // a trailing slash
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/x/../identities?identityIds=" + A + Tail)]             // dots normalised away
    [Arguments("https://vssps.dev.azure.com/other-org/../contoso-test/_apis/identities?identityIds=" + A + Tail)]     // climbing in
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/%2e%2e/identities?identityIds=" + A + Tail)]           // an escaped dot segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities")]                                         // no query
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?api-version=7.1")]                         // only the version
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A)]                         // the rest left out
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "&api-version=7.1")]   // membership left out
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "&queryMembership=Direct&api-version=7.1")] // membership changed
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "&queryMembership=None&api-version=7.0")]   // version changed
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail + "&searchFilter=General")] // a parameter added
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?searchFilter=General&filterValue=x" + Tail)]  // a search instead
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?descriptors=x" + Tail)]                    // descriptors instead
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?queryMembership=None&identityIds=" + A + "&api-version=7.1")] // reordered
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + Tail)]                     // no id
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=not-a-guid" + Tail)]          // not an id
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=7b1d2e00-0000-4000-8000-0000000000a1" + Tail)] // dashes
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=7B1D2E000000400080000000000000A1" + Tail)] // upper case
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=7b1d2e000000400080000000000000a" + Tail)]  // too short
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=7b1d2e000000400080000000000000a1a" + Tail)] // too long
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=7b1d2e000000400080000000000000ag" + Tail)] // not hex
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=00000000000000000000000000000000" + Tail)] // empty id
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "," + A + Tail)]       // an id twice
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "," + Tail)]           // an empty id
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + "%2C" + B + Tail)]     // an escaped comma
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail + "#x")]          // a fragment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/aad.x/avatars?size=large&api-version=7.1-preview.1")] // the picture address
    [Arguments("file:///C:/contoso-test/_apis/identities")]
    public async Task Every_other_address_is_refused(string url)
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.IsIdentitiesRead(new Uri(url))).IsFalse();
    }

    [Test]
    public async Task More_than_the_maximum_of_ids_is_refused()
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");
        var ids = string.Join(',', Enumerable.Range(1, AdoOrganization.MaxIdentityIds + 1).Select(i => new Guid(i, 0, 0, new byte[8]).ToString("N")));

        await Assert.That(organization.IsIdentitiesRead(new Uri(Path + "?identityIds=" + ids + Tail))).IsFalse();
    }

    [Test]
    public async Task A_relative_address_is_refused()
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.IsIdentitiesRead(new Uri("contoso-test/_apis/identities?identityIds=" + A + Tail, UriKind.Relative))).IsFalse();
    }

    [Test]
    public async Task A_visualstudio_com_organisation_is_refused_another_organisations_address()
    {
        var organization = AdoOrganization.Parse("https://contoso-test.visualstudio.com");

        await Assert.That(organization.IsIdentitiesRead(AdoOrganization.Parse("https://other-org.visualstudio.com").IdentitiesUri(_ids))).IsFalse();
        await Assert.That(organization.IsIdentitiesRead(organization.IdentitiesUri(_ids))).IsTrue();
    }

    [Test]
    public async Task The_address_is_sent_the_credential_once_with_get()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"value":[]}""");

        await ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096);

        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Built);
        await Assert.That(ado.SingleRequest.AuthScheme).IsEqualTo("Basic");
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]
    [Arguments("https://evil-vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]
    [Arguments("http://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail)]
    [Arguments("https://vssps.dev.azure.com/other-org/_apis/identities?identityIds=" + A + Tail)]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=" + A + Tail + "&searchFilter=General")]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/identities?identityIds=not-a-guid" + Tail)]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/x/../identities?identityIds=" + A + Tail)]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/aad.x/avatars?size=large&api-version=7.1-preview.1")]
    public async Task Any_other_address_is_refused_before_anything_is_sent(string url)
    {
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(url), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_picture_read_refuses_the_identities_address()
    {
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    [Arguments(HttpStatusCode.Redirect)]
    [Arguments(HttpStatusCode.MovedPermanently)]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    public async Task A_redirect_answer_is_a_failure(HttpStatusCode status)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(status, configure: r => r.Headers.Location = new Uri("https://attacker.example/identities"));

        var ex = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(ado.Handler.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_redirect_the_handler_followed_is_a_failure()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"count":0,"value":[]}""", Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://attacker.example/identities"),
        });

        var ex = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    public async Task A_sign_in_page_an_error_or_a_big_answer_fails_with_its_kind_and_no_retry()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "<html><body>sign in</body></html>", "text/html");
        ado.Handler.Respond(HttpStatusCode.Forbidden, "{\"message\":\"no\"}");
        ado.Handler.RespondJson("{\"count\":0,\"value\":[],\"x\":\"" + new string('A', 5000) + "\"}");
        ado.Handler.RespondJson("[1,2,3]");
        ado.Handler.Respond(HttpStatusCode.TooManyRequests, "{}");

        var signIn = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();
        var refused = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();
        var big = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();
        var shape = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();
        var throttled = await Assert.That(() => ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096)).Throws<AdoApiException>();

        await Assert.That(signIn!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(refused!.Kind).IsEqualTo(AdoErrorKind.Forbidden);
        await Assert.That(big!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(shape!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(throttled).IsNotNull();
        await Assert.That(ado.Handler.Requests).Count().IsEqualTo(5);
        await Assert.That(refused.RequestPath).DoesNotContain(A);
        await Assert.That(refused.Message).DoesNotContain(A);
    }

    [Test]
    public async Task Its_rate_limit_headers_are_recorded()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"count":0,"value":[]}""", r =>
        {
            r.Headers.Add("X-RateLimit-Resource", "Identity");
            r.Headers.Add("X-RateLimit-Limit", "200");
            r.Headers.Add("X-RateLimit-Remaining", "7");
        });

        await ado.Http.GetIdentitiesAsync(new Uri(Built), AdoJsonContext.Default.AdoListIdentityRead, 4096);

        await Assert.That(ado.Http.LastRateLimit!.Remaining).IsEqualTo(7);
    }

    [Test]
    public async Task The_organisations_file_rule_still_refuses_the_identities_address()
    {
        // Markdown images and attachments go through GetFileAsync: the exception does not reach them.
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetFileAsync(new Uri(Built), 1024)).Throws<ArgumentException>();
        await Assert.That(() => ado.Http.GetFileAsync(new Uri(Path), 1024)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_client_reads_names_and_descriptors_and_leaves_out_what_was_not_asked_for()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""
            {"count":4,"value":[
              {"id":"7b1d2e00-0000-4000-8000-0000000000a1","descriptor":"Microsoft.IdentityModel.Claims.ClaimsIdentity;x\\sam@example.com","subjectDescriptor":"aad.c2Ft","providerDisplayName":"Sam Sample","customDisplayName":null,"isActive":true,"properties":{"Mail":{"$type":"System.String","$value":"sam@example.com"}}},
              {"id":"7B1D2E00-0000-4000-8000-0000000000A2","subjectDescriptor":"vssgp.Z3JvdXA","providerDisplayName":"[proj]\\Release approvers","customDisplayName":"Release approvers","isContainer":true},
              {"id":"7b1d2e00-0000-4000-8000-0000000000a9","providerDisplayName":"Not asked"},
              {"id":"not-a-guid","providerDisplayName":"Broken"}
            ]}
            """);

        var found = await new IdentitiesClient(ado.Http).ReadAsync(_ids);

        await Assert.That(found).Count().IsEqualTo(2);
        await Assert.That(found[0]).IsEqualTo(new IdentityName(_ids[0], "Sam Sample", "aad.c2Ft", false));
        await Assert.That(found[1]).IsEqualTo(new IdentityName(_ids[1], "Release approvers", "vssgp.Z3JvdXA", true));
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Built);
    }
}
