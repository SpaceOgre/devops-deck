using System.Net;
using System.Net.Http.Headers;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class RateLimitTests
{
    private const string EmptyList = """{ "count": 0, "value": [] }""";

    private static void Throttle(HttpResponseMessage response, TimeSpan retryAfter) =>
        response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter);

    [Test]
    public async Task Retries_after_429_with_Retry_After_then_succeeds()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(3)))
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(4)))
            .RespondJson(EmptyList);

        var result = await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(result.Count).IsEqualTo(0);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(3);
        await Assert.That(string.Join(",", ado.Delays)).IsEqualTo("00:00:03,00:00:04");
    }

    [Test]
    public async Task Retried_request_resends_its_body()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(1)))
            .RespondFixture("connectionData.json");

        await ado.Http.PostAsync(
            "_apis/x",
            new IdentityRef("id-1", null, null, null, null),
            AdoJsonContext.Default.IdentityRef,
            AdoJsonContext.Default.ConnectionData);

        await Assert.That(ado.Handler.Requests[0].Body).IsEqualTo("""{"id":"id-1"}""");
        await Assert.That(ado.Handler.Requests[1].Body).IsEqualTo("""{"id":"id-1"}""");
    }

    [Test]
    public async Task Gives_up_after_the_bound()
    {
        var ado = new TestAdo(maxRetries: 2);
        for (var i = 0; i < 3; i++)
        {
            ado.Handler.Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(1)));
        }

        var exception = await Assert.That(() => ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference))
            .Throws<AdoApiException>();

        await Assert.That(exception!.Kind).IsEqualTo(AdoErrorKind.RateLimited);
        await Assert.That(exception.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(1));
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(3);
        await Assert.That(ado.Delays.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Gives_up_at_once_when_asked_to_wait_longer_than_the_cap()
    {
        var ado = new TestAdo(maxRetryDelay: TimeSpan.FromSeconds(10));
        ado.Handler.Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromMinutes(5)));

        var exception = await Assert.That(() => ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference))
            .Throws<AdoApiException>();

        await Assert.That(exception!.Kind).IsEqualTo(AdoErrorKind.RateLimited);
        await Assert.That(exception.RetryAfter).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(ado.Delays.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Without_Retry_After_the_wait_doubles()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.TooManyRequests)
            .Respond(HttpStatusCode.TooManyRequests)
            .RespondJson(EmptyList);

        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(string.Join(",", ado.Delays)).IsEqualTo("00:00:02,00:00:04");
    }

    [Test]
    public async Task Service_unavailable_with_Retry_After_is_retried()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.ServiceUnavailable, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson(EmptyList);

        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_create_is_not_sent_again_after_503_with_Retry_After()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.ServiceUnavailable, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson("""{ "id": 1 }""");

        var error = await Assert.That(() => new WorkItemsClient(ado.Http).CreateAsync("Sample", "User Story", []))
            .Throws<AdoApiException>();

        await Assert.That(error!.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    // Azure DevOps may have started the run, or recorded the answer, before it said 503: sent again, it would deploy twice.
    [Test]
    [Arguments("run")]
    [Arguments("stage")]
    [Arguments("approval")]
    [Arguments("re-queue")]
    public async Task What_starts_a_run_is_not_sent_again_after_503_with_Retry_After_but_is_after_429(string write)
    {
        var unavailable = new TestAdo();
        unavailable.Handler
            .Respond(HttpStatusCode.ServiceUnavailable, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson(EmptyList);
        var error = await Assert.That(() => SendAsync(unavailable, write)).Throws<AdoApiException>();

        await Assert.That(error!.WriteMayHaveArrived).IsTrue();
        await Assert.That(unavailable.Handler.Requests.Count).IsEqualTo(1);

        // 429: Azure DevOps took nothing.
        var limited = new TestAdo();
        limited.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson(write == "run" ? """{ "id": 1 }""" : EmptyList);
        await SendAsync(limited, write);
        await Assert.That(limited.Handler.Requests.Count).IsEqualTo(2);

        static Task SendAsync(TestAdo ado, string write) => write switch
        {
            "run" => new PipelinesClient(ado.Http).RunAsync("Sample", 51, new RunPipelineParameters(null, null, null)),
            "stage" => new BuildClient(ado.Http).RetryStageAsync("Sample", 9119, "deploy_prod"),
            "re-queue" => new GitClient(ado.Http).RequeuePolicyEvaluationAsync(GitClient.RequeuePolicyEvaluation("Sample", Guid.Empty)),
            _ => new ApprovalsClient(ado.Http).UpdateAsync("Sample", [new ApprovalUpdateParameters(Guid.Empty, ApprovalStatus.Approved, null)]),
        };
    }

    [Test]
    public async Task A_dry_run_starts_nothing_and_is_sent_again_after_503()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.ServiceUnavailable, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson("""{ "id": -1 }""");

        await new PipelinesClient(ado.Http).PreviewRunAsync("Sample", 51, new RunPipelineParameters(null, null, null));

        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_create_is_still_sent_again_after_429()
    {
        var ado = new TestAdo();
        ado.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(2)))
            .RespondJson("""{ "id": 1 }""");

        var created = await new WorkItemsClient(ado.Http).CreateAsync("Sample", "User Story", []);

        await Assert.That(created.Id).IsEqualTo(1);
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Cancellation_stops_the_wait()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHandler()
            .Respond(HttpStatusCode.TooManyRequests, configure: r => Throttle(r, TimeSpan.FromSeconds(1)));
        var http = new AdoHttp(
            new HttpClient(handler),
            AdoOrganization.Parse("https://dev.azure.com/contoso-test"),
            new PatCredential(TestAdo.Pat),
            new AdoHttpOptions
            {
                Delay = async (_, token) =>
                {
                    await cancellation.CancelAsync();
                    token.ThrowIfCancellationRequested();
                },
            });

        await Assert.That(() => http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference, cancellationToken: cancellation.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Rate_limit_headers_are_exposed()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(EmptyList, r =>
        {
            r.Headers.Add("X-RateLimit-Resource", "ATCPU");
            r.Headers.Add("X-RateLimit-Limit", "200");
            r.Headers.Add("X-RateLimit-Remaining", "12.5");
            r.Headers.Add("X-RateLimit-Reset", "1797000000");
            Throttle(r, TimeSpan.FromSeconds(7));
        });

        await Assert.That(ado.Http.LastRateLimit).IsNull();
        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        var status = ado.Http.LastRateLimit!;
        await Assert.That(status.Resource).IsEqualTo("ATCPU");
        await Assert.That(status.Limit).IsEqualTo(200);
        await Assert.That(status.Remaining).IsEqualTo(12.5);
        await Assert.That(status.Reset).IsEqualTo(DateTimeOffset.FromUnixTimeSeconds(1797000000));
        await Assert.That(status.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(7));
        // A 200 with Retry-After means "delayed", not "rejected": no retry.
        await Assert.That(ado.Handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Responses_without_rate_limit_headers_keep_the_last_status()
    {
        var ado = new TestAdo();
        ado.Handler
            .RespondJson(EmptyList, r => r.Headers.Add("X-RateLimit-Remaining", "5"))
            .RespondJson(EmptyList);

        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);
        await ado.Http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(ado.Http.LastRateLimit!.Remaining).IsEqualTo(5);
    }

    [Test]
    public async Task The_delay_is_read_in_seconds_and_told()
    {
        var told = new List<(AdoRateLimitStatus Status, HttpStatusCode Code)>();
        var handler = new FakeHandler().RespondJson(EmptyList, r =>
        {
            r.Headers.Add("X-RateLimit-Delay", "2.75");
            r.Headers.Add("X-RateLimit-Remaining", "0");
        });
        var http = Told(handler, told);

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(http.LastRateLimit!.Delay).IsEqualTo(TimeSpan.FromSeconds(2.75));
        await Assert.That(told.Single().Status).IsEqualTo(http.LastRateLimit);
        await Assert.That(told.Single().Code).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task An_answer_with_only_the_delay_is_told_and_replaces_nothing_the_waits_go_by()
    {
        var told = new List<(AdoRateLimitStatus Status, HttpStatusCode Code)>();
        var handler = new FakeHandler()
            .RespondJson(EmptyList, r => Throttle(r, TimeSpan.FromSeconds(60)))
            .RespondJson(EmptyList, r => r.Headers.Add("X-RateLimit-Delay", "1.5"));
        var http = Told(handler, told);

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);
        var asked = http.LastRateLimit;
        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(http.LastRateLimit).IsSameReferenceAs(asked);
        await Assert.That(told.Count).IsEqualTo(2);
        await Assert.That(told[1].Status.Delay).IsEqualTo(TimeSpan.FromSeconds(1.5));
    }

    [Test]
    [Arguments("soon")]
    [Arguments("-1")]
    [Arguments("NaN")]
    [Arguments("1e40")]
    public async Task A_delay_that_is_no_number_of_seconds_is_not_read(string value)
    {
        var told = new List<(AdoRateLimitStatus Status, HttpStatusCode Code)>();
        var handler = new FakeHandler().RespondJson(EmptyList, r => r.Headers.TryAddWithoutValidation("X-RateLimit-Delay", value));
        var http = Told(handler, told);

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(told).IsEmpty();
    }

    [Test]
    public async Task Every_429_is_told_headers_or_not_also_one_that_is_retried_and_a_failing_listener_changes_nothing()
    {
        var told = new List<(AdoRateLimitStatus Status, HttpStatusCode Code)>();
        var handler = new FakeHandler()
            .Respond(HttpStatusCode.TooManyRequests)
            .RespondJson(EmptyList);
        var http = Told(handler, told, fails: true);

        var result = await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);

        await Assert.That(result.Count).IsEqualTo(0);
        await Assert.That(told.Single().Code).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(http.LastRateLimit).IsNull();
    }

    [Test]
    public async Task Every_request_sent_is_counted_retries_too_and_leaves_the_count_after_five_minutes()
    {
        var time = new Clock();
        var sent = new AdoRequestCount(time);
        var handler = new FakeHandler()
            .Respond(HttpStatusCode.TooManyRequests)
            .RespondJson(EmptyList)
            .RespondJson(EmptyList);
        using var client = new HttpClient(handler);
        var http = new AdoHttp(client, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential("token"),
            new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask, Sent = sent });

        await http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);
        await Assert.That(sent.Lately).IsEqualTo(2);

        time.Advance(TimeSpan.FromSeconds(100));
        await http.WithoutRetries().GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);
        time.Advance(TimeSpan.FromSeconds(199));
        await Assert.That(sent.Lately).IsEqualTo(3);

        time.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(sent.Lately).IsEqualTo(1);

        time.Advance(TimeSpan.FromSeconds(100));
        await Assert.That(sent.Lately).IsEqualTo(0);
    }

    private static AdoHttp Told(FakeHandler handler, List<(AdoRateLimitStatus, HttpStatusCode)> told, bool fails = false) => new(
        new HttpClient(handler),
        AdoOrganization.Parse("https://dev.azure.com/sample-org"),
        new PatCredential("token"),
        new AdoHttpOptions
        {
            Delay = (_, _) => Task.CompletedTask,
            OnRateLimit = (status, code) =>
            {
                told.Add((status, code));
                if (fails)
                {
                    throw new InvalidOperationException("listener");
                }
            },
        });

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
