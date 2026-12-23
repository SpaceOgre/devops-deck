using System.Text;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class CredentialTests
{
    [Test]
    public async Task Pat_is_sent_as_Basic_with_an_empty_user_name()
    {
        var ado = new TestAdo(credential: new PatCredential(TestAdo.Pat));
        ado.Handler.RespondFixture("connectionData.json");

        await new CoreClient(ado.Http).GetConnectionDataAsync();

        var request = ado.SingleRequest;
        await Assert.That(request.AuthScheme).IsEqualTo("Basic");
        await Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(request.AuthParameter!))).IsEqualTo(":" + TestAdo.Pat);
    }

    [Test]
    public async Task Bearer_token_is_sent_as_Bearer()
    {
        var ado = new TestAdo(credential: new BearerCredential("fake-access-token"));
        ado.Handler.RespondFixture("connectionData.json");

        await new CoreClient(ado.Http).GetConnectionDataAsync();

        await Assert.That(ado.SingleRequest.AuthScheme).IsEqualTo("Bearer");
        await Assert.That(ado.SingleRequest.AuthParameter).IsEqualTo("fake-access-token");
    }

    [Test]
    public async Task Credential_is_added_per_request_not_to_the_shared_client()
    {
        var handler = new FakeHandler().RespondFixture("connectionData.json");
        using var client = new HttpClient(handler);
        var http = new AdoHttp(client, AdoOrganization.Parse("https://dev.azure.com/contoso-test"), new PatCredential(TestAdo.Pat));

        await new CoreClient(http).GetConnectionDataAsync();

        await Assert.That(client.DefaultRequestHeaders.Authorization).IsNull();
        await Assert.That(handler.Requests.Single().AuthScheme).IsEqualTo("Basic");
    }

    [Test]
    public async Task ToString_never_shows_the_secret()
    {
        await Assert.That(new PatCredential(TestAdo.Pat).ToString()).DoesNotContain(TestAdo.Pat);
        await Assert.That(new BearerCredential("fake-access-token").ToString()).DoesNotContain("fake-access-token");
    }

    [Test]
    public async Task Redact_masks_raw_and_encoded_forms()
    {
        var credential = new PatCredential(TestAdo.Pat);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + TestAdo.Pat));

        var redacted = credential.Redact($"raw {TestAdo.Pat} encoded {encoded}");

        await Assert.That(redacted).IsEqualTo("raw *** encoded ***");
    }

    [Test]
    public async Task Blank_secrets_are_rejected()
    {
        await Assert.That(() => new PatCredential(" ")).Throws<ArgumentException>();
        await Assert.That(() => new BearerCredential("")).Throws<ArgumentException>();
    }
}
