using System.Net;
using System.Text;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The one exception to "the credential goes only to the organisation's own host": <see cref="AdoOrganization.IsGraphAvatar"/>
/// and <see cref="AdoHttp.GetGraphAvatarAsync{T}"/> send it to exactly the Graph avatar address the app builds
/// (<see cref="AdoOrganization.GraphAvatarUri"/>) and refuse everything else before anything is sent;
/// <see cref="AdoOrganization.Owns"/> and <see cref="AdoHttp.GetFileAsync"/> still refuse that host.
/// </summary>
public class AdoHttpGraphAvatarTests
{
    private const string Descriptor = "aad.NWEzYzFlMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDEx";
    private const string Query = "?size=large&api-version=7.1-preview.1";
    private const string Built = "https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query;

    [Test]
    [Arguments("https://dev.azure.com/contoso-test")]
    [Arguments("https://contoso-test.visualstudio.com")]
    public async Task The_built_address_is_the_documented_one_on_the_identity_service_for_either_url_form(string organization)
    {
        var org = AdoOrganization.Parse(organization);

        var uri = org.GraphAvatarUri(Descriptor);

        await Assert.That(uri.AbsoluteUri).IsEqualTo(Built);
        await Assert.That(org.IsGraphAvatar(uri)).IsTrue();
        await Assert.That(org.Owns(uri)).IsFalse();
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]               // the organisation's own host
    [Arguments("https://vssps.dev.azure.com.attacker.example/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)] // look-alike: a prefix
    [Arguments("https://evil-vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]     // look-alike: a longer name
    [Arguments("https://x.vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]        // a longer host
    [Arguments("https://vssps-dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]          // one character off
    [Arguments("https://images.example.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]           // another host
    [Arguments("http://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]           // http
    [Arguments("https://vssps.dev.azure.com:8443/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]     // another port
    [Arguments("https://vssps.dev.azure.com:443/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]      // a port written in
    [Arguments("https://user@vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]     // user info
    [Arguments("https://vssps.dev.azure.com@attacker.example/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)] // user info: another host
    [Arguments("https://vssps.dev.azure.com/other-org/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]             // another organisation
    [Arguments("https://vssps.dev.azure.com/contoso-test-other/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]    // a longer name
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Users/" + Descriptor + "/avatars" + Query)]             // a different path
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + Query)]                       // a shorter path
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/GraphProfile/MemberAvatars/" + Descriptor + Query)]          // the web's own address
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars/more" + Query)]     // an extra segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/x/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]        // an extra segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/a/b/avatars" + Query)]                         // two descriptor segments
    [Arguments("https://vssps.dev.azure.com/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]                       // no organisation
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/../avatars" + Query)]                          // a dot segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/./avatars" + Query)]                           // a dot segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/%2e%2e/avatars" + Query)]                      // an escaped dot segment
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/x/../" + Descriptor + "/avatars" + Query)]     // dots normalised away
    [Arguments("https://vssps.dev.azure.com/other-org/../contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)] // climbing in
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars")]                  // no query
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars?api-version=7.1-preview.1")] // another query
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query + "&format=svg")]   // a parameter added
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars?size=small&api-version=7.1-preview.1")] // another size
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query + "#x")]  // a fragment
    [Arguments("file:///C:/contoso-test/_apis/graph/Subjects/x/avatars")]
    public async Task Every_other_address_is_refused(string url)
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.IsGraphAvatar(new Uri(url))).IsFalse();
    }

    [Test]
    public async Task A_relative_address_is_refused()
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.IsGraphAvatar(new Uri("contoso-test/_apis/graph/Subjects/x/avatars", UriKind.Relative))).IsFalse();
    }

    [Test]
    public async Task A_visualstudio_com_organisation_is_refused_another_organisations_address()
    {
        var organization = AdoOrganization.Parse("https://contoso-test.visualstudio.com");

        await Assert.That(organization.IsGraphAvatar(AdoOrganization.Parse("https://other-org.visualstudio.com").GraphAvatarUri(Descriptor))).IsFalse();
        await Assert.That(organization.IsGraphAvatar(organization.GraphAvatarUri(Descriptor))).IsTrue();
    }

    [Test]
    public async Task The_address_is_sent_the_credential_once_with_get()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"isAutoGenerated":false,"size":"large","value":"iVBORw0KGgo="}""");

        var avatar = await ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096);

        await Assert.That(avatar.Value).IsEqualTo("iVBORw0KGgo=");
        await Assert.That(ado.SingleRequest.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Built);
        await Assert.That(ado.SingleRequest.AuthScheme).IsEqualTo("Basic");
    }

    [Test]
    [Arguments("https://dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]
    [Arguments("https://evil-vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]
    [Arguments("http://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]
    [Arguments("https://vssps.dev.azure.com/other-org/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query)]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/%2e%2e/avatars" + Query)]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/" + Descriptor + "/avatars" + Query + "&format=svg")]
    [Arguments("https://vssps.dev.azure.com/contoso-test/_apis/graph/Subjects/x/../" + Descriptor + "/avatars" + Query)]
    public async Task Any_other_address_is_refused_before_anything_is_sent(string url)
    {
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(url), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    [Arguments(HttpStatusCode.Redirect)]
    [Arguments(HttpStatusCode.MovedPermanently)]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    public async Task A_redirect_answer_is_a_failure(HttpStatusCode status)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(status, configure: r => r.Headers.Location = new Uri("https://attacker.example/avatar"));

        var ex = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(ado.Handler.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_redirect_the_handler_followed_is_a_failure()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"value":"iVBORw0KGgo="}""", Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://attacker.example/avatar"),
        });

        var ex = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();

        await Assert.That(ex!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    public async Task A_sign_in_page_an_error_or_a_big_answer_fails_with_its_kind()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "<html><body>sign in</body></html>", "text/html");
        ado.Handler.Respond(HttpStatusCode.Unauthorized, "{\"message\":\"no\"}");
        ado.Handler.RespondJson("{\"value\":\"" + new string('A', 5000) + "\"}");
        ado.Handler.RespondJson("[1,2,3]");

        var signIn = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();
        var refused = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();
        var big = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();
        var shape = await Assert.That(() => ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096)).Throws<AdoApiException>();

        await Assert.That(signIn!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(refused!.Kind).IsEqualTo(AdoErrorKind.Unauthorized);
        await Assert.That(big!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(shape!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(refused.RequestPath).DoesNotContain(Descriptor);
    }

    [Test]
    public async Task Its_rate_limit_headers_are_recorded()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{"value":"iVBORw0KGgo="}""", r =>
        {
            r.Headers.Add("X-RateLimit-Resource", "Identity");
            r.Headers.Add("X-RateLimit-Limit", "200");
            r.Headers.Add("X-RateLimit-Remaining", "10");
        });

        await ado.Http.GetGraphAvatarAsync(new Uri(Built), AdoJsonContext.Default.GraphAvatar, 4096);

        await Assert.That(ado.Http.LastRateLimit!.Remaining).IsEqualTo(10);
    }

    [Test]
    public async Task The_organisations_file_rule_still_refuses_the_identity_service()
    {
        // Markdown images and attachments go through GetFileAsync: the exception does not reach them.
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetFileAsync(new Uri(Built), 1024)).Throws<ArgumentException>();
        await Assert.That(() => ado.Http.GetFileAsync(new Uri("https://vssps.dev.azure.com/contoso-test/a.png"), 1024)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }
}
