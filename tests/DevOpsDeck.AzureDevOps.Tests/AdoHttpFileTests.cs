using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// <see cref="AdoOrganization.Owns"/> and <see cref="AdoHttp.GetFileAsync"/>: the organisation's credential goes to
/// the organisation's own addresses and nowhere else (pull request attachments shown in a description).
/// </summary>
public class AdoHttpFileTests
{
    private const string Attachment =
        "https://dev.azure.com/contoso-test/5a3c1e00-0000-4000-8000-000000000101/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809/attachments/diagram.png";

    [Test]
    [Arguments(Attachment)]
    [Arguments("https://dev.azure.com/contoso-test/_apis/wit/attachments/1d2e?fileName=shot.png")]
    [Arguments("https://DEV.AZURE.COM/Contoso-Test/Sample%20Project/_apis/x.png")]
    [Arguments("https://dev.azure.com:443/contoso-test/a.png")]
    public async Task Owns_the_organisations_own_addresses(string url)
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.Owns(new Uri(url))).IsTrue();
    }

    [Test]
    [Arguments("https://dev.azure.com.attacker.example/contoso-test/a.png")]   // look-alike: the real host as a prefix
    [Arguments("https://evil-dev.azure.com/contoso-test/a.png")]               // look-alike: a longer host
    [Arguments("https://dev-azure.com/contoso-test/a.png")]                    // look-alike: one character off
    [Arguments("https://dev.azure.com@attacker.example/contoso-test/a.png")]   // user info: the host is attacker.example
    [Arguments("https://user:pass@dev.azure.com/contoso-test/a.png")]          // user info on the right host
    [Arguments("https://dev.azure.com/contoso-test-other/a.png")]              // another organisation, a longer name
    [Arguments("https://dev.azure.com/other-org/a.png")]                       // another organisation on the same host
    [Arguments("https://dev.azure.com/contoso-test/../other-org/a.png")]       // dot segments climbing out
    [Arguments("https://dev.azure.com/contoso-test/%2e%2e/other-org/a.png")]   // escaped dot segments
    [Arguments("http://dev.azure.com/contoso-test/a.png")]                     // http: the token would go in clear
    [Arguments("https://dev.azure.com:8443/contoso-test/a.png")]               // another port
    [Arguments("https://images.example.com/contoso-test/a.png")]               // another host altogether
    [Arguments("file:///C:/contoso-test/a.png")]
    public async Task Does_not_own_look_alikes_or_other_hosts(string url)
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.Owns(new Uri(url))).IsFalse();
    }

    [Test]
    public async Task A_relative_address_is_not_owned()
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");

        await Assert.That(organization.Owns(new Uri("contoso-test/a.png", UriKind.Relative))).IsFalse();
    }

    [Test]
    [Arguments("https://contoso-test.visualstudio.com/Sample%20Project/_apis/a.png", true)]
    [Arguments("https://contoso-test.visualstudio.com.attacker.example/a.png", false)]
    [Arguments("https://other.visualstudio.com/a.png", false)]
    [Arguments("https://dev.azure.com/contoso-test/a.png", false)]
    public async Task On_visualstudio_com_any_path_of_the_host_is_owned(string url, bool owned)
    {
        var organization = AdoOrganization.Parse("https://contoso-test.visualstudio.com");

        await Assert.That(organization.Owns(new Uri(url))).IsEqualTo(owned);
    }

    [Test]
    public async Task An_organisation_file_is_read_with_the_credential()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47]) });

        var bytes = await ado.Http.GetFileAsync(new Uri(Attachment), 1024);

        await Assert.That(bytes).IsEquivalentTo(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(Attachment);
        await Assert.That(ado.SingleRequest.AuthScheme).IsEqualTo("Basic");
        await Assert.That(ado.SingleRequest.AuthParameter).IsNotNull();
    }

    [Test]
    [Arguments("https://dev.azure.com.attacker.example/contoso-test/a.png")]
    [Arguments("https://evil-dev.azure.com/contoso-test/a.png")]
    [Arguments("https://dev.azure.com/other-org/a.png")]
    [Arguments("http://dev.azure.com/contoso-test/a.png")]
    [Arguments("https://images.example.com/a.png")]
    public async Task Any_other_address_is_refused_before_anything_is_sent(string url)
    {
        var ado = new TestAdo();

        await Assert.That(() => ado.Http.GetFileAsync(new Uri(url), 1024)).Throws<ArgumentException>();
        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task A_file_over_the_limit_fails_whether_declared_or_streamed()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[100]) });
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new UndeclaredContent(new byte[100]) });

        var declared = await Assert.That(() => ado.Http.GetFileAsync(new Uri(Attachment), 50)).Throws<AdoApiException>();
        var streamed = await Assert.That(() => ado.Http.GetFileAsync(new Uri(Attachment), 50)).Throws<AdoApiException>();

        await Assert.That(declared!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(streamed!.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    public async Task A_sign_in_page_or_a_missing_file_fails_with_its_kind()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "<html><body>sign in</body></html>", "text/html");
        ado.Handler.Respond(HttpStatusCode.NotFound);

        var signIn = await Assert.That(() => ado.Http.GetFileAsync(new Uri(Attachment), 1024)).Throws<AdoApiException>();
        var missing = await Assert.That(() => ado.Http.GetFileAsync(new Uri(Attachment), 1024)).Throws<AdoApiException>();

        await Assert.That(signIn!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(missing!.Kind).IsEqualTo(AdoErrorKind.NotFound);
    }

    // A body with no Content-Length, as a chunked response has: only the streamed count can stop it.
    private sealed class UndeclaredContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            stream.WriteAsync(bytes, 0, bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
