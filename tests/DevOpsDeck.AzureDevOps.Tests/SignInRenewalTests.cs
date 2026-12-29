using System.Net;
using System.Net.Http.Headers;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>What the transport does with a sign-in that ends and is renewed: a read goes again once, a write never.</summary>
public class SignInRenewalTests
{
    private const string FileUrl = "https://dev.azure.com/contoso-test/_apis/wit/attachments/1d2e";

    [Test]
    public async Task A_read_that_is_refused_goes_again_once_with_the_new_token()
    {
        var credential = new Renewing();
        var ado = new TestAdo(credential: credential);
        ado.Handler.Respond(HttpStatusCode.Unauthorized).RespondFixture("connectionData.json");

        await new CoreClient(ado.Http).GetConnectionDataAsync();

        await Assert.That(ado.Handler.Requests.Select(r => r.AuthParameter!)).IsEquivalentTo(["token-1", "token-2"]);
        await Assert.That(credential.Reported).IsEquivalentTo(["token-1"]);
        await Assert.That(ado.Delays).IsEmpty();
    }

    [Test]
    public async Task A_read_refused_twice_is_told_and_not_sent_a_third_time()
    {
        var ado = new TestAdo(credential: new Renewing());
        ado.Handler.Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.Unauthorized);

        var error = await Assert.That(() => new CoreClient(ado.Http).GetConnectionDataAsync()).Throws<AdoApiException>();

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
        await Assert.That(error!.Message).StartsWith(AdoApiException.CliSignInNotAccepted);
        await Assert.That(error.SignIn).IsEqualTo(AdoSignIn.AzureCli);
        await Assert.That(error.NothingWasSent).IsFalse();
    }

    [Test]
    public async Task A_refused_read_does_not_go_again_when_the_sign_in_is_as_good_as_it_gets()
    {
        var ado = new TestAdo(credential: new Renewing { CanRenew = false });
        ado.Handler.Respond(HttpStatusCode.Unauthorized);

        await Assert.That(() => new CoreClient(ado.Http).GetConnectionDataAsync()).Throws<AdoApiException>();

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_refused_write_is_never_sent_a_second_time_but_the_next_one_has_the_new_token()
    {
        foreach (var write in (Func<AdoHttp, Task>[])[
            h => h.PostWithoutBodyAsync("p/_apis/x"),
            h => h.PutWithoutBodyAsync("p/_apis/x"),
            h => h.PatchOnceWithoutBodyAsync("p/_apis/x"),
            h => h.DeleteAsync("p/_apis/x")])
        {
            var ado = new TestAdo(credential: new Renewing());
            ado.Handler.Respond(HttpStatusCode.Unauthorized).RespondJson("{}");

            await Assert.That(() => write(ado.Http)).Throws<AdoApiException>();
            await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);

            await write(ado.Http);
            await Assert.That(ado.Handler.Requests[1].AuthParameter).IsEqualTo("token-2");
        }
    }

    [Test]
    public async Task Without_a_sign_in_nothing_is_sent_and_the_reason_is_told()
    {
        var ado = new TestAdo(credential: new Renewing { Problem = "Not signed in. Run it." });

        foreach (var send in (Func<Task>[])[
            () => new CoreClient(ado.Http).GetConnectionDataAsync(),
            () => ado.Http.DeleteAsync("p/_apis/x"),
            () => ado.Http.GetFileAsync(new Uri(FileUrl), 1024)])
        {
            var error = await Assert.That(send).Throws<AdoApiException>();
            await Assert.That(error!.Message).IsEqualTo("Not signed in. Run it.");
            await Assert.That(error.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
            await Assert.That(error.NothingWasSent).IsTrue();
        }

        await Assert.That(ado.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task A_file_goes_again_once_too_and_one_of_another_host_asks_for_no_token()
    {
        var credential = new Renewing();
        var ado = new TestAdo(credential: credential);
        ado.Handler.Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.OK, "x", "image/png");

        await ado.Http.GetFileAsync(new Uri(FileUrl), 1024);
        await Assert.That(ado.Handler.Requests.Select(r => r.AuthParameter!)).IsEquivalentTo(["token-1", "token-2"]);

        var asked = credential.Asked;
        await Assert.That(() => ado.Http.GetFileAsync(new Uri("https://dev.azure.com.attacker.example/contoso-test/a.png"), 1024)).Throws<ArgumentException>();
        await Assert.That(credential.Asked).IsEqualTo(asked);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task What_the_picture_service_refuses_says_nothing_about_the_sign_in()
    {
        var credential = new Renewing();
        var ado = new TestAdo(credential: credential);
        ado.Handler.Respond(HttpStatusCode.Unauthorized);

        await Assert.That(() => new AvatarClient(ado.Http).GetAvatarAsync("aad.VGVzdA")).Throws<AdoApiException>();

        await Assert.That(credential.Reported).IsEmpty();
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_access_token_is_never_tried_twice_and_keeps_its_words()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Unauthorized);

        var error = await Assert.That(() => new CoreClient(ado.Http).GetConnectionDataAsync()).Throws<AdoApiException>();

        await Assert.That(error!.Message).StartsWith(AdoApiException.TokenNotAccepted);
        await Assert.That(error.SignIn).IsEqualTo(AdoSignIn.AccessToken);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task The_words_of_a_refusal_name_no_token_or_scope_without_an_access_token()
    {
        foreach (var respond in (Action<FakeHandler>[])[
            h => h.Respond(HttpStatusCode.Forbidden),
            h => h.Respond(HttpStatusCode.Unauthorized),
            h => h.Respond(HttpStatusCode.Found, configure: r => r.Headers.Location = new Uri("https://login.example.test/_signin")),
            h => h.Respond(HttpStatusCode.NonAuthoritativeInformation, "<html>", "text/html")])
        {
            var ado = new TestAdo(credential: new Renewing { CanRenew = false });
            respond(ado.Handler);

            var error = await Assert.That(() => new CoreClient(ado.Http).GetConnectionDataAsync()).Throws<AdoApiException>();

            await Assert.That(error!.Message).DoesNotContain("token").And.DoesNotContain("scope");
            await Assert.That(error.SignIn).IsEqualTo(AdoSignIn.AzureCli);
        }
    }

    // Gives token-1, then token-2 once that was refused.
    private sealed class Renewing : IAdoCredential
    {
        private int _token = 1;

        public bool CanRenew { get; init; } = true;

        public string? Problem { get; init; }

        public int Asked { get; private set; }

        public List<string> Reported { get; } = [];

        public AdoSignIn SignIn => AdoSignIn.AzureCli;

        public ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken)
        {
            Asked++;
            return Problem is null ? new(new AuthenticationHeaderValue("Bearer", $"token-{_token}")) : throw new AdoSignInException(AdoErrorKind.SignInRequired, Problem);
        }

        public bool Refused(AuthenticationHeaderValue sent)
        {
            Reported.Add(sent.Parameter!);
            _token = 2;
            return CanRenew;
        }

        public string Redact(string text) => text;
    }
}
