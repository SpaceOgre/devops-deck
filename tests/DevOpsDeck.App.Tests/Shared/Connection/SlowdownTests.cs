using System.Net;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Json;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Connection;

public class SlowdownTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryLog _log = new();

    private AdoRateLimitStatus Status(double? delay, TimeSpan? retryAfter = null, double? remaining = null) =>
        new("Build/Sample Person", 200, remaining, null, retryAfter, _time.GetUtcNow(), delay is { } seconds ? TimeSpan.FromSeconds(seconds) : null);

    private Slowdown Create() => new(_time, _log);

    [Test]
    public async Task A_line_when_it_begins_one_a_minute_while_it_goes_on_and_one_when_it_is_over()
    {
        using var slowdown = Create();

        slowdown.Record(Status(0.2, remaining: 0), HttpStatusCode.OK);
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(25));
            slowdown.Record(Status(i + 1), HttpStatusCode.OK);
        }

        _time.Advance(TimeSpan.FromSeconds(10));
        slowdown.Record(Status(0.5), HttpStatusCode.OK);
        _time.Advance(Slowdown.Quiet - TimeSpan.FromSeconds(1));
        await Assert.That(_log.Lines.Count).IsEqualTo(2);

        _time.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(_log.Lines).IsEquivalentTo(
        [
            "Warning ratelimit: Azure DevOps is holding requests back: this one 0.2 s (limit 200, remaining 0); the app sent 0 requests in the last 5 minutes.",
            "Warning ratelimit: Azure DevOps still holds requests back: 3 held back, longest 3 s, 6 s together since the line before (limit 200); the app sent 0 requests in the last 5 minutes.",
            "Info ratelimit: Azure DevOps no longer holds requests back: 5 held back, longest 3 s, 6.7 s together in all.",
        ]);
    }

    [Test]
    public async Task The_window_says_it_from_a_second_on_and_no_longer_five_minutes_after_the_last()
    {
        using var slowdown = Create();
        var changes = new List<bool>();
        slowdown.PropertyChanged += (_, _) => changes.Add(slowdown.IsSlowed);

        slowdown.Record(Status(0.999), HttpStatusCode.OK);
        await Assert.That(slowdown.IsSlowed).IsFalse();

        slowdown.Record(Status(1), HttpStatusCode.OK);
        _time.Advance(TimeSpan.FromMinutes(3));
        slowdown.Record(Status(2), HttpStatusCode.OK);
        _time.Advance(Slowdown.Quiet - TimeSpan.FromSeconds(1));
        await Assert.That(slowdown.IsSlowed).IsTrue();

        _time.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(slowdown.IsSlowed).IsFalse();
        await Assert.That(changes).IsEquivalentTo([true, false]);
    }

    [Test]
    public async Task A_refusal_is_said_with_its_wait_and_shown_as_long_as_that_and_at_least_five_minutes()
    {
        using var slowdown = Create();

        slowdown.Record(Status(null), HttpStatusCode.TooManyRequests);
        await Assert.That(slowdown.IsSlowed).IsTrue();
        _time.Advance(Slowdown.Quiet);
        await Assert.That(slowdown.IsSlowed).IsFalse();

        slowdown.Record(Status(null, TimeSpan.FromMinutes(12)), HttpStatusCode.ServiceUnavailable);
        _time.Advance(TimeSpan.FromMinutes(11));
        await Assert.That(slowdown.IsSlowed).IsTrue();
        _time.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(slowdown.IsSlowed).IsFalse();
        await Assert.That(_log.Lines).IsEquivalentTo(
        [
            "Warning ratelimit: Azure DevOps refused a request for now (HTTP 429) and does not say how long; the app sent 0 requests in the last 5 minutes.",
            "Warning ratelimit: Azure DevOps refused a request for now (HTTP 503) and asks to wait 720 s; the app sent 0 requests in the last 5 minutes.",
        ]);
    }

    [Test]
    public async Task A_wait_far_ahead_is_shown_for_an_hour_at_most()
    {
        using var slowdown = Create();

        slowdown.Record(Status(null, TimeSpan.FromDays(100)), HttpStatusCode.TooManyRequests);
        slowdown.Record(Status(null, TimeSpan.MaxValue), HttpStatusCode.TooManyRequests);
        _time.Advance(TimeSpan.FromMinutes(59));
        await Assert.That(slowdown.IsSlowed).IsTrue();

        _time.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(slowdown.IsSlowed).IsFalse();
    }

    [Test]
    public async Task What_holds_nothing_back_and_refuses_nothing_is_left_alone()
    {
        using var slowdown = Create();

        slowdown.Record(Status(null, TimeSpan.FromSeconds(30), remaining: 0), HttpStatusCode.OK);
        slowdown.Record(Status(0), HttpStatusCode.OK);
        slowdown.Record(Status(null), HttpStatusCode.ServiceUnavailable);

        await Assert.That(slowdown.IsSlowed).IsFalse();
        await Assert.That(_log.Lines).IsEmpty();
    }

    [Test]
    public async Task The_slowed_down_fixtures_answer_with_the_headers()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "slowed-down");
        await Assert.That(FixtureMode.TryLoad(folder, out var fixtures, out var error)).IsTrue().Because(error ?? string.Empty);
        using var mode = fixtures!;
        using var slowdown = Create();
        using var client = new HttpClient(mode.Handler, disposeHandler: false);
        var http = new AdoHttp(client, mode.Organization, new PatCredential(FixtureMode.Token), new AdoHttpOptions { OnRateLimit = slowdown.Record });

        await new CoreClient(http).GetConnectionDataAsync();

        await Assert.That(slowdown.IsSlowed).IsTrue();
        await Assert.That(mode.Handler.Requests.Count).IsEqualTo(1);
    }
}
