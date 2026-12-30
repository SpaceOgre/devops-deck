using System.Text;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>What the Azure CLI writes, read into the app's own outcomes: none of its text goes further.</summary>
public class AzureCliReplyTests
{
    private const string TenantText = "0a1b2c3d-0000-4000-8000-0000000000aa";
    private const string Marked = "zz-text-of-the-cli-zz";

    private static readonly Guid _tenant = Guid.Parse(TenantText);
    private static readonly AdoOrganization _organization = AdoOrganization.Parse("https://dev.azure.com/sample-org");

    [Test]
    [Arguments("1798535100")]
    [Arguments("\"1798535100\"")]
    public async Task The_token_is_read_with_the_end_that_is_a_number(string ends)
    {
        // expiresOn is a local time of an unknown offset, and here a wrong one.
        var answer = Read($$"""{ "accessToken": "eyJ0.abc-_1.x", "expiresOn": "1999-01-01 00:00:00.000000", "expires_on": {{ends}}, "tenant": "{{TenantText}}", "tokenType": "Bearer" }""");

        await Assert.That(((AzureCliToken)answer.Value!).Value).IsEqualTo("eyJ0.abc-_1.x");
        await Assert.That(((AzureCliToken)answer.Value!).Expires).IsEqualTo(DateTimeOffset.FromUnixTimeSeconds(1798535100));
        await Assert.That(answer.Value!.ToString()).DoesNotContain("eyJ0");
    }

    [Test]
    [Arguments("")]
    [Arguments("null")]
    [Arguments("[]")]
    [Arguments("WARNING: something\n{}")]
    [Arguments("{}")]
    [Arguments("""{ "accessToken": "abc", "expiresOn": "2026-12-14 10:00:00.000000" }""")]
    [Arguments("""{ "accessToken": "abc", "expires_on": 0 }""")]
    [Arguments("""{ "accessToken": "abc", "expires_on": 99999999999999999 }""")]
    [Arguments("""{ "accessToken": "", "expires_on": 1798535100 }""")]
    [Arguments("""{ "accessToken": "a\r\nX-Other: b", "expires_on": 1798535100 }""")]
    [Arguments("""{ "accessToken": 5, "expires_on": 1798535100 }""")]
    public async Task Another_form_is_not_understood(string output) =>
        await Assert.That(Read(output).Value).IsEqualTo(new AzureCliProblem.NotUnderstood());

    [Test]
    public async Task A_token_of_another_tenant_than_asked_is_not_taken() =>
        await Assert.That(Read("""{ "accessToken": "abc", "expires_on": 1798535100, "tenant": "0a1b2c3d-0000-4000-8000-0000000000bb" }""").Value)
            .IsEqualTo(new AzureCliProblem.OtherCompany("sample-org", _tenant));

    [Test]
    [Arguments("ERROR: Please run 'az login' to setup account.", "NotSignedIn", "az login --allow-no-subscriptions")]
    [Arguments("ERROR: AADSTS700082: The refresh token has expired. To re-authenticate, please run: az login", "NotSignedIn", "az login --allow-no-subscriptions --tenant " + TenantText)]
    [Arguments("ERROR: AADSTS50076: use multi-factor authentication. Interactive authentication is needed.", "NotSignedIn", "az login --allow-no-subscriptions --tenant " + TenantText)]
    [Arguments("ERROR: AADSTS50020: User account from identity provider does not exist in tenant. az login", "OtherCompany", "az login --allow-no-subscriptions --tenant " + TenantText)]
    [Arguments("ERROR: AADSTS90002: Tenant not found.", "OtherCompany", "az login --allow-no-subscriptions --tenant " + TenantText)]
    [Arguments("ERROR: AADSTS70043: The refresh token has expired due to sign-in frequency checks.", "NotSignedIn", "az login --allow-no-subscriptions --tenant " + TenantText)]
    [Arguments("ERROR: AADSTS65001: The user has not consented. Send an interactive authorization request. az login", "NotLetIn", null)]
    [Arguments("ERROR: AADSTS500011: The resource principal was not found. az login", "NotLetIn", null)]
    [Arguments("ERROR: AADSTS7000112: Application is disabled.", "NotLetIn", null)]
    [Arguments("ERROR: AADSTS50196: The server ended the request: a loop. Please run: az login", "OtherError", null)]
    [Arguments("ERROR: AADSTS1234567890123: no such number. Please run: az login", "NotSignedIn", "az login --allow-no-subscriptions")]
    [Arguments("ERROR: AADSTS53003: Access has been blocked by Conditional Access policies. az login", "NotLetIn", null)]
    [Arguments("ERROR: HTTPSConnectionPool(host='login.microsoftonline.com', port=443): Max retries exceeded with url: /x", "NotAsked", null)]
    [Arguments("The command failed with an unexpected error. KeyError", "NotUnderstood", null)]
    [Arguments("", "NotUnderstood", null)]
    public async Task What_it_says_when_it_fails_is_one_of_the_known_outcomes(string errors, string outcome, string? command)
    {
        var problem = (AzureCliProblem)AzureCliReply.Read(1, default, $"{Marked} {errors}", _organization, _tenant).Value!;

        await Assert.That(problem.GetType().Name).IsEqualTo(outcome);
        await Assert.That(problem.Login?.Command).IsEqualTo(command);
        await Assert.That(problem.ToString()).DoesNotContain(Marked);
        await Assert.That(problem.Kind).IsEqualTo(outcome == "NotAsked" ? AdoErrorKind.Network : AdoErrorKind.SignInRequired);
    }

    [Test]
    public async Task An_unknown_number_is_named_and_nothing_else_of_the_text()
    {
        var problem = (AzureCliProblem)AzureCliReply.Read(1, default, $"AADSTS50196: {Marked}", _organization, _tenant).Value!;

        await Assert.That(problem.Text).IsEqualTo("Microsoft Entra ID refused your Azure CLI sign-in (AADSTS50196). An access token may still work.");
    }

    [Test]
    public async Task Every_problem_is_a_whole_sentence_told_once_for_all_projects_and_never_asks_to_print_a_token()
    {
        AzureCliProblem[] all =
        [
            new AzureCliProblem.NotInstalled(), new AzureCliProblem.NotSignedIn(null), new AzureCliProblem.NotSignedIn(_tenant),
            new AzureCliProblem.OtherCompany("sample-org", _tenant), new AzureCliProblem.NotLetIn("sample-org"), new AzureCliProblem.NoLongerLetIn("sample-org"), new AzureCliProblem.Expired(_tenant),
            new AzureCliProblem.TookTooLong(), new AzureCliProblem.NotUnderstood(), new AzureCliProblem.AnotherPerson("sample-org", _tenant),
            new AzureCliProblem.NotAsked(AdoErrorKind.Network), new AzureCliProblem.NotAsked(AdoErrorKind.Server), new AzureCliProblem.OtherError(50196),
            new AzureCliProblem.NoOrganization(),
        ];

        foreach (var problem in all)
        {
            await Assert.That(problem.Text).EndsWith(".").And.DoesNotContain("get-access-token");
            await Assert.That(problem.Login?.Command is null or "az login --allow-no-subscriptions" or $"az login --allow-no-subscriptions --tenant {TenantText}").IsTrue();
            var told = false;
            var said = ProjectGroups.TokenOnce(
                [new ProjectNote("One", problem.Text, IsError: true), new ProjectNote("Two", problem.Text, IsError: true)], ref told);
            await Assert.That(said).IsEquivalentTo([new ProjectNote(null, problem.Text, IsError: true)]);
        }

        // Every kind but the one that ends before there is a connection.
        var kinds = typeof(AzureCliProblem).GetNestedTypes().Where(t => t.BaseType == typeof(AzureCliProblem)).Select(t => t.Name).Order(StringComparer.Ordinal);
        await Assert.That(string.Join(',', kinds)).IsEqualTo(
            string.Join(',', all.Select(p => p.GetType().Name).Append(nameof(AzureCliProblem.NoTenant)).Distinct().Order(StringComparer.Ordinal)));
    }

    private static AzureCliAnswer Read(string output) => AzureCliReply.Read(0, Encoding.UTF8.GetBytes(output), Marked, _organization, _tenant);
}
