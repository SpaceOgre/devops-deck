using System.Net;
using System.Text.Json;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class AdoHttpFailureTests
{
    private static async Task<AdoApiException> CallFailing(TestAdo ado)
    {
        var exception = await Assert.That(() => ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference))
            .Throws<AdoApiException>();
        return exception!;
    }

    [Test]
    public async Task A_connection_lost_while_the_answer_is_read_is_a_network_error()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new DroppedContent() });

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Network);
    }

    private sealed class DroppedContent : HttpContent
    {
        public DroppedContent() => Headers.ContentType = new("application/json");

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new IOException("The connection was reset.");

        protected override Task<Stream> CreateContentReadStreamAsync() => throw new IOException("The connection was reset.");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Test]
    public async Task Http_203_is_sign_in_required()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.NonAuthoritativeInformation, Fixture.Read("signin.html"), "text/html");

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(exception.StatusCode).IsEqualTo(HttpStatusCode.NonAuthoritativeInformation);
    }

    [Test]
    public async Task Html_body_with_status_200_is_sign_in_required()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("signin.html");

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    public async Task Html_body_labelled_as_json_is_sign_in_required()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "﻿\r\n  <html><body>sign in</body></html>", "application/json");

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    public async Task Html_answer_to_a_call_without_result_is_sign_in_required()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("signin.html");

        var exception = await Assert.That(() => ado.Http.DeleteAsync("_apis/x")).Throws<AdoApiException>();

        await Assert.That(exception!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, AdoErrorKind.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden, AdoErrorKind.Forbidden)]
    [Arguments(HttpStatusCode.NotFound, AdoErrorKind.NotFound)]
    [Arguments(HttpStatusCode.InternalServerError, AdoErrorKind.Server)]
    [Arguments(HttpStatusCode.BadGateway, AdoErrorKind.Server)]
    [Arguments(HttpStatusCode.ServiceUnavailable, AdoErrorKind.Server)]
    [Arguments(HttpStatusCode.BadRequest, AdoErrorKind.Unexpected)]
    [Arguments(HttpStatusCode.Conflict, AdoErrorKind.Unexpected)]
    public async Task Status_codes_map_to_kinds(HttpStatusCode status, AdoErrorKind kind)
    {
        var ado = new TestAdo();
        ado.Handler.Respond(status);

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(kind);
        await Assert.That(exception.StatusCode).IsEqualTo(status);
        await Assert.That(exception.RequestPath).IsEqualTo("GET _apis/projects");
        await Assert.That(ado.Delays.Count).IsEqualTo(0);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Json_error_body_is_parsed()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.NotFound, Fixture.Read("error-project-not-found.json"));

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.NotFound);
        await Assert.That(exception.TypeKey).IsEqualTo("ProjectDoesNotExistWithNameException");
        await Assert.That(exception.ServerMessage).StartsWith("TF200016: The following project does not exist: Missing Project.");
        await Assert.That(exception.Message).Contains("TF200016");
    }

    [Test]
    [Arguments(AdoErrorKind.Network, null, true)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.OK, true)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.Found, true)]
    [Arguments(AdoErrorKind.Server, HttpStatusCode.BadGateway, true)]
    [Arguments(AdoErrorKind.RateLimited, HttpStatusCode.ServiceUnavailable, true)]
    [Arguments(AdoErrorKind.RateLimited, HttpStatusCode.TooManyRequests, false)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.RequestTimeout, true)]
    [Arguments(AdoErrorKind.Forbidden, HttpStatusCode.Forbidden, false)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.Conflict, false)]
    [Arguments(AdoErrorKind.SignInRequired, HttpStatusCode.NonAuthoritativeInformation, false)]
    [Arguments(AdoErrorKind.SignInRequired, HttpStatusCode.OK, false)]
    public async Task A_write_may_have_arrived_unless_it_was_refused_or_met_the_sign_in_page(AdoErrorKind kind, HttpStatusCode? status, bool expected) =>
        await Assert.That(new AdoApiException(kind, "It failed.", status).WriteMayHaveArrived).IsEqualTo(expected);

    [Test]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.OK, true)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.NoContent, true)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.Found, false)]
    [Arguments(AdoErrorKind.Unexpected, HttpStatusCode.Conflict, false)]
    [Arguments(AdoErrorKind.Server, HttpStatusCode.BadGateway, false)]
    [Arguments(AdoErrorKind.Network, null, false)]
    [Arguments(AdoErrorKind.SignInRequired, HttpStatusCode.NonAuthoritativeInformation, false)]
    [Arguments(AdoErrorKind.SignInRequired, HttpStatusCode.OK, false)]
    public async Task A_write_was_accepted_when_a_success_could_not_be_read(AdoErrorKind kind, HttpStatusCode? status, bool expected) =>
        await Assert.That(new AdoApiException(kind, "It failed.", status).WriteWasAccepted).IsEqualTo(expected);

    [Test]
    public async Task Html_error_body_is_not_put_in_the_message()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.Unauthorized, Fixture.Read("signin.html"), "text/html");

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Unauthorized);
        await Assert.That(exception.ServerMessage).IsNull();
        await Assert.That(exception.Message).DoesNotContain("<");
    }

    [Test]
    public async Task Token_never_appears_in_the_message()
    {
        var ado = new TestAdo();
        var header = (await new PatCredential(TestAdo.Pat).GetAuthorizationAsync(default)).Parameter!;
        var echo = $$"""{ "message": "Bad token {{TestAdo.Pat}} in header Basic {{header}}", "typeKey": "InvalidAccessException" }""";
        ado.Handler.Respond(HttpStatusCode.Unauthorized, echo);

        var exception = await CallFailing(ado);

        await Assert.That(exception.Message).DoesNotContain(TestAdo.Pat);
        await Assert.That(exception.Message).DoesNotContain(header);
        await Assert.That(exception.ServerMessage!).DoesNotContain(TestAdo.Pat);
        await Assert.That(exception.ToString()).DoesNotContain(TestAdo.Pat);
        await Assert.That(exception.Message).Contains("Bad token *** in header Basic ***");
    }

    [Test]
    [Arguments(HttpStatusCode.NonAuthoritativeInformation)]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.BadRequest)]
    public async Task Token_never_appears_in_any_kind_of_failure(HttpStatusCode status)
    {
        var ado = new TestAdo(maxRetries: 0);
        ado.Handler.Respond(status, $$"""{ "message": "echo {{TestAdo.Pat}}" }""");

        var exception = await CallFailing(ado);

        await Assert.That(exception.ToString()).DoesNotContain(TestAdo.Pat);
    }

    [Test]
    public async Task Long_server_messages_are_cut()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.BadRequest, $$"""{ "message": "{{new string('x', 2000)}}" }""");

        var exception = await CallFailing(ado);

        await Assert.That(exception.ServerMessage!.Length).IsEqualTo(501);
    }

    [Test]
    public async Task Unexpected_json_shape_is_Unexpected()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "count": "many", "value": 3 }""");

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Unexpected);
        await Assert.That(exception.InnerException is JsonException).IsTrue();
    }

    [Test]
    public async Task Empty_body_where_data_was_expected_is_Unexpected()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK);

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    public async Task Network_failure_is_Network()
    {
        var ado = new TestAdo();
        ado.Handler.Throw(new HttpRequestException("No such host is known."));

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Network);
        await Assert.That(exception.Message).Contains("dev.azure.com");
    }

    [Test]
    public async Task Timeout_is_Network()
    {
        var ado = new TestAdo();
        ado.Handler.Throw(new TaskCanceledException("timed out", new TimeoutException()));

        var exception = await CallFailing(ado);

        await Assert.That(exception.Kind).IsEqualTo(AdoErrorKind.Network);
    }
}
