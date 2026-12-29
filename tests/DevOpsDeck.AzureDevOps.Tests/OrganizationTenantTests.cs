using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>Asking an organisation for its tenant: to its own host only, without a credential, and only an id is taken.</summary>
public class OrganizationTenantTests
{
    private const string Tenant = "0a1b2c3d-0000-4000-8000-0000000000aa";
    private const string Other = "0a1b2c3d-0000-4000-8000-0000000000bb";
    private const string None = "00000000-0000-0000-0000-000000000000";

    [Test]
    [Arguments("https://dev.azure.com/contoso-test", "https://dev.azure.com/contoso-test/")]
    [Arguments("https://contoso-test.visualstudio.com", "https://contoso-test.visualstudio.com/")]
    public async Task It_asks_the_organisations_own_address_without_a_credential(string organization, string address)
    {
        var handler = new FakeHandler().Respond(HttpStatusCode.Unauthorized, configure: r => r.Headers.Add(OrganizationTenant.TenantHeader, Tenant));

        var answer = await AskAsync(handler, organization);

        await Assert.That(answer.Value).IsEqualTo(new EntraTenant(Guid.Parse(Tenant)));
        var request = handler.Requests.Single();
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Head);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo(address);
        await Assert.That(request.AuthScheme).IsNull();
        await Assert.That(request.Body).IsNull();
    }

    [Test]
    [Arguments(Tenant, null, Tenant)]
    [Arguments(null, "Bearer authorization_uri=https://login.microsoftonline.com/" + Tenant, Tenant)]
    [Arguments(null, "Bearer authorization_uri=\"https://login.microsoftonline.com/" + Tenant + "\", x=y", Tenant)]
    [Arguments(Tenant, "Bearer authorization_uri=https://login.microsoftonline.com/" + Other, Tenant)]
    [Arguments(None, null, "none")]
    [Arguments(null, null, "not said")]
    [Arguments("contoso & calc", null, "not said")]
    [Arguments("{" + Tenant + "}", null, "not said")]
    [Arguments(null, "Bearer authorization_uri=https://login.microsoftonline.com/common", "not said")]
    [Arguments(null, "Bearer authorization_uri=nothing", "not said")]
    [Arguments(null, "Bearer", "not said")]
    [Arguments(null, "Basic realm=\"" + Tenant + "\"", "not said")]
    public async Task Only_an_id_is_taken_from_the_answer(string? header, string? challenge, string expected)
    {
        var handler = new FakeHandler().Respond(HttpStatusCode.Redirect, configure: r =>
        {
            r.Headers.Location = new Uri("https://attacker.example/");
            if (header is not null)
            {
                r.Headers.TryAddWithoutValidation(OrganizationTenant.TenantHeader, header);
            }

            if (challenge is not null)
            {
                r.Headers.TryAddWithoutValidation("WWW-Authenticate", challenge);
            }
        });

        var said = await AskAsync(handler) switch
        {
            EntraTenant tenant => tenant.Id.ToString("D"),
            NoEntraTenant => "none",
            TenantNotSaid => "not said",
        };

        await Assert.That(said).IsEqualTo(expected);
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task No_answer_is_no_failure_but_a_cancelled_caller_is_told()
    {
        await Assert.That((await AskAsync(new FakeHandler().Throw(new HttpRequestException("no network")))).Value).IsTypeOf<TenantNotSaid>();
        await Assert.That((await AskAsync(new FakeHandler().Throw(new TaskCanceledException()))).Value).IsTypeOf<TenantNotSaid>();
        await Assert.That(() => AskAsync(new FakeHandler().Throw(new TaskCanceledException()), cancellationToken: new CancellationToken(canceled: true)))
            .Throws<OperationCanceledException>();
    }

    private static async Task<TenantAnswer> AskAsync(
        FakeHandler handler, string organization = "https://dev.azure.com/contoso-test", CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient(handler);
        return await OrganizationTenant.AskAsync(http, AdoOrganization.Parse(organization), TimeSpan.FromHours(1), cancellationToken: cancellationToken);
    }
}
