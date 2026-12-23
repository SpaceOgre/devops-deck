using System.Net;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.People;

/// <summary>
/// <see cref="AvatarSource"/>: one request per person per connection, memory and <c>snapshots.db</c> caches with their
/// ages and cap, every failure quiet "no picture", and the rate limit respected.
/// </summary>
public class AvatarSourceTests
{

    private static readonly PersonKey _noor = new("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample", Descriptor: "aad.Tm9vci1TYW1wbGU+MDE/MQ==");

    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Test]
    public async Task Avatars_asked_together_share_one_request()
    {
        using var test = new AvatarSourceSetup();
        var answer = new TaskCompletionSource();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png)).Delay(At(_noor.Descriptor!), answer.Task);

        var first = test.Source.GetAsync(_noor, CancellationToken.None);
        var second = test.Source.GetAsync(_noor with { Name = "Noor S." }, CancellationToken.None);
        answer.SetResult();

        await Assert.That(await first).IsNotNull();
        await Assert.That(await second).IsSameReferenceAs(await first);
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(test.Source.Peek(_noor)).IsSameReferenceAs(await first);
    }

    [Test]
    public async Task One_caller_giving_up_does_not_stop_the_shared_load()
    {
        using var test = new AvatarSourceSetup();
        var answer = new TaskCompletionSource();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png)).Delay(At(_noor.Descriptor!), answer.Task);
        using var gone = new CancellationTokenSource();

        var leaving = test.Source.GetAsync(_noor, gone.Token);
        var staying = test.Source.GetAsync(_noor, CancellationToken.None);
        await gone.CancelAsync();
        answer.SetResult();

        await Assert.That(() => leaving).Throws<OperationCanceledException>();
        await Assert.That(await staying).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_stored_picture_is_used_for_7_days_without_a_request()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png));
        await test.Source.GetAsync(_noor, CancellationToken.None);

        using var later = test.NewSource();
        test.Time.Advance(TimeSpan.FromDays(6));
        await Assert.That(await later.GetAsync(_noor, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);

        using var muchLater = test.NewSource();
        test.Time.Advance(TimeSpan.FromDays(2));
        await Assert.That(await muchLater.GetAsync(_noor, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(2);
    }

    [Test]
    public async Task A_404_is_no_picture_kept_for_a_day()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Status(At(_noor.Descriptor!), HttpStatusCode.NotFound);

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);

        using var nextRun = test.NewSource();
        test.Time.Advance(TimeSpan.FromHours(23));
        await Assert.That(await nextRun.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);

        using var nextDay = test.NewSource();
        test.Time.Advance(TimeSpan.FromHours(2));
        await nextDay.GetAsync(_noor, CancellationToken.None);
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(2);
        await Assert.That(test.Log.ToString()).IsEmpty();
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task A_refused_token_is_no_picture_for_this_run_only_and_not_stored(HttpStatusCode status)
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Status(At(_noor.Descriptor!), status);

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(await test.Store.GetAvatarAsync(test.Connection.CacheKey, _noor.CacheId!)).IsNull();

        // The next start (a token with another scope, say) asks again at once, and shows the picture.
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png));
        using var nextRun = test.NewSource();
        await Assert.That(await nextRun.GetAsync(_noor, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(2);
    }

    [Test]
    public async Task A_sign_in_page_an_svg_or_a_big_file_is_no_picture()
    {
        using var test = new AvatarSourceSetup();
        var ivo = new PersonKey("5a3c1e00-0000-4000-8000-000000000012", "Ivo Sample", Descriptor: "aad.SXZv");
        var tove = new PersonKey("5a3c1e00-0000-4000-8000-000000000014", "Tove Sample", Descriptor: "aad.VG92ZQ");
        test.Routes
            .Bytes(At(_noor.Descriptor!), "<html><body>Sign in</body></html>"u8.ToArray(), "text/html")
            .Json(At(ivo.Descriptor!), Avatar("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()))
            .Json(At(tove.Descriptor!), Avatar([.. _png, .. new byte[AvatarClient.MaxBytes]]));

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(await test.Source.GetAsync(ivo, CancellationToken.None)).IsNull();
        await Assert.That(await test.Source.GetAsync(tove, CancellationToken.None)).IsNull();
        // A sign-in page is the token refused: for this run only. An SVG in the JSON and a big picture are no picture for
        // a day.
        await Assert.That(await test.Store.GetAvatarAsync(test.Connection.CacheKey, _noor.CacheId!)).IsNull();
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, ivo.CacheId!))!.Image).IsNull();
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, tove.CacheId!))!.Image).IsNull();
    }

    [Test]
    public async Task A_network_failure_is_no_picture_for_this_run_only()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Throw(At(_noor.Descriptor!), new HttpRequestException("offline"));

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(await test.Store.GetAvatarAsync(test.Connection.CacheKey, _noor.CacheId!)).IsNull();
        await Assert.That(test.Log.ToString()).IsEmpty();
    }

    [Test]
    public async Task Every_refusal_is_logged_by_kind_without_the_token_or_the_descriptor()
    {
        using var test = new AvatarSourceSetup();
        var ivo = new PersonKey("5a3c1e00-0000-4000-8000-000000000012", "Ivo Sample", Descriptor: "aad.SXZv");
        test.Routes.Status(At(_noor.Descriptor!), HttpStatusCode.Unauthorized).Status(At(ivo.Descriptor!), HttpStatusCode.Forbidden);

        await test.Source.GetAsync(_noor, CancellationToken.None);
        await test.Source.GetAsync(ivo, CancellationToken.None);

        var lines = test.Log.Lines;
        await Assert.That(lines).Count().IsEqualTo(2);
        await Assert.That(lines[0]).IsEqualTo(
            "Warning avatars: Profile pictures: Azure DevOps refused one for an identity of kind aad (Unauthorized, HTTP 401); initials are shown until the next start.");
        await Assert.That(lines[1]).Contains("(Forbidden, HTTP 403)");
        await Assert.That(test.Log.ToString()).DoesNotContain(AvatarSourceSetup.Token);
        await Assert.That(test.Log.ToString()).DoesNotContain("aad.");
        await Assert.That(test.Log.ToString()).DoesNotContain("SXZv");
    }

    [Test]
    [Arguments(HttpStatusCode.BadRequest)]
    [Arguments(HttpStatusCode.Gone)]
    [Arguments(HttpStatusCode.UnprocessableEntity)]
    [Arguments(HttpStatusCode.Found)]
    public async Task Another_4xx_or_a_redirect_is_no_picture_kept_for_a_day(HttpStatusCode status)
    {
        // A service identity (s2s.) gets 400 from the Graph avatar API.
        using var test = new AvatarSourceSetup();
        var service = new PersonKey("5a3c1e00-0000-4000-8000-000000000031", "Sample Service", Descriptor: "s2s.U2VydmljZQ");
        test.Routes.Status(At(service.Descriptor!), status);

        await Assert.That(await test.Source.GetAsync(service, CancellationToken.None)).IsNull();
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, service.CacheId!))!.Image).IsNull();

        using var nextRun = test.NewSource();
        test.Time.Advance(TimeSpan.FromHours(23));
        await Assert.That(await nextRun.GetAsync(service, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(test.Log.Lines.Single()).Contains($"none for an identity of kind s2s (Unexpected, HTTP {(int)status}); initials are shown for a day.");
    }

    [Test]
    public async Task An_answer_in_a_shape_the_app_cannot_read_is_no_picture_kept_for_a_day()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(_noor.Descriptor!), "[1, 2, 3]");

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, _noor.CacheId!))!.Image).IsNull();
    }

    [Test]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task Throttling_or_a_server_failure_is_no_picture_for_this_run_only(HttpStatusCode status)
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Status(At(_noor.Descriptor!), status);

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(await test.Store.GetAvatarAsync(test.Connection.CacheKey, _noor.CacheId!)).IsNull();
        await Assert.That(test.Log.ToString()).IsEmpty();
    }

    [Test]
    public async Task One_line_is_logged_per_kind_of_identity_and_status_per_run()
    {
        using var test = new AvatarSourceSetup();
        var services = Enumerable.Range(1, 3)
            .Select(i => new PersonKey($"5a3c1e00-0000-4000-8000-00000000004{i}", $"Service {i}", Descriptor: $"s2s.U2VydmljZ{i}"))
            .ToList();
        var ivo = new PersonKey("5a3c1e00-0000-4000-8000-000000000012", "Ivo Sample", Descriptor: "aad.SXZv");
        foreach (var service in services)
        {
            test.Routes.Status(At(service.Descriptor!), HttpStatusCode.BadRequest);
        }

        test.Routes.Status(At(ivo.Descriptor!), HttpStatusCode.BadRequest).Status(At(_noor.Descriptor!), HttpStatusCode.Unauthorized);

        foreach (var person in services.Append(ivo).Append(_noor))
        {
            await test.Source.GetAsync(person, CancellationToken.None);
        }

        var lines = test.Log.Lines;
        await Assert.That(lines).Count().IsEqualTo(3);
        await Assert.That(lines.Count(l => l.Contains("kind s2s (Unexpected, HTTP 400)", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(lines.Count(l => l.Contains("kind aad (Unexpected, HTTP 400)", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(lines.Count(l => l.Contains("kind aad (Unauthorized, HTTP 401)", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    [Arguments("aad.Tm9vcg==", "aad")]
    [Arguments("s2s.U2VydmljZQ", "s2s")]
    [Arguments("VSSGP.abc", "vssgp")]
    [Arguments("noprefix", "unknown")]
    [Arguments(".abc", "unknown")]
    [Arguments("a/b.c", "unknown")]
    [Arguments("averyveryverylongprefix.c", "unknown")]
    [Arguments(null, "unknown")]
    public async Task The_kind_of_identity_is_the_descriptors_prefix_alone(string? descriptor, string kind) =>
        await Assert.That(AvatarSource.KindOf(descriptor)).IsEqualTo(kind);

    [Test]
    public async Task Groups_people_without_a_descriptor_and_no_connection_ask_nothing()
    {
        using var test = new AvatarSourceSetup();
        await Assert.That(await test.Source.GetAsync(new PersonKey("5a3c1e00-0000-4000-8000-000000000011", "Noor Sample"), CancellationToken.None)).IsNull();

        await Assert.That(await test.Source.GetAsync(new PersonKey("5a3c1e00-0000-4000-8000-000000000301", "Release approvers", IsGroup: true, Descriptor: "vssgp.UmVsZWFzZQ"), CancellationToken.None)).IsNull();
        await Assert.That(await test.Source.GetAsync(PersonKey.NameOnly("Noor Sample"), CancellationToken.None)).IsNull();
        using var disconnected = new AvatarSource(() => null, test.Store, test.Time, AvatarSourceSetup.Decode);
        await Assert.That(await disconnected.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).IsEmpty();
    }

    [Test]
    public async Task Nothing_is_asked_while_Azure_DevOps_asks_to_slow_down()
    {
        using var test = new AvatarSourceSetup();
        test.Routes
            .Respond("_apis/connectionData", () =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
                response.Headers.Add("Retry-After", "60");
                return response;
            })
            .Json(At(_noor.Descriptor!), Avatar(_png));
        await test.Connection.Core.GetConnectionDataAsync();
        test.Routes.Requests.Clear();

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).IsEmpty();
    }

    [Test]
    public async Task Disconnecting_deletes_the_connections_pictures_with_its_snapshots()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png));
        await test.Source.GetAsync(_noor, CancellationToken.None);
        await test.Store.SetAvatarAsync("https://dev.azure.com/other-org/", "x", _png, test.Time.GetUtcNow(), test.Time.GetUtcNow().AddDays(-7), AvatarSource.MaxStoredBytes);

        await test.Store.DeleteConnectionAsync(test.Connection.CacheKey);

        await Assert.That(await test.Store.CountAvatarsAsync(test.Connection.CacheKey)).IsEqualTo(0);
        await Assert.That(await test.Store.CountAvatarsAsync("https://dev.azure.com/other-org/")).IsEqualTo(1);
    }

    [Test]
    public async Task The_store_keeps_the_newest_pictures_within_its_cap_and_drops_expired_ones()
    {
        using var store = SqliteSnapshotStore.InMemory();
        var now = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        const string Org = "https://dev.azure.com/sample-org/";

        await store.SetAvatarAsync(Org, "old", new byte[10], now.AddDays(-8), now.AddDays(-30), 25);
        await store.SetAvatarAsync(Org, "a", new byte[10], now.AddMinutes(1), now.AddDays(-7), 25);
        await store.SetAvatarAsync(Org, "none", null, now.AddMinutes(2), now.AddDays(-7), 25);
        await store.SetAvatarAsync(Org, "b", new byte[10], now.AddMinutes(3), now.AddDays(-7), 25);
        await store.SetAvatarAsync(Org, "c", new byte[10], now.AddMinutes(4), now.AddDays(-7), 25);

        await Assert.That(await store.GetAvatarAsync(Org, "old")).IsNull();
        await Assert.That(await store.GetAvatarAsync(Org, "a")).IsNull();
        await Assert.That((await store.GetAvatarAsync(Org, "none"))!.Image).IsNull();
        await Assert.That((await store.GetAvatarAsync(Org, "b"))!.Image).IsNotNull();
        await Assert.That((await store.GetAvatarAsync(Org, "c"))!.Image).IsNotNull();
    }

    [Test]
    public async Task The_picture_is_read_by_the_descriptor_and_kept_by_the_id()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png));

        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNotNull();

        await Assert.That(test.Routes.Requests.Single().RequestUri!.AbsolutePath).IsEqualTo("/sample-org/_apis/graph/Subjects/aad.Tm9vci1TYW1wbGU%2BMDE%2FMQ%3D%3D/avatars");
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, "5a3c1e00-0000-4000-8000-000000000011"))!.Image).IsNotNull();

        // A new descriptor for the same id (Graph says they can change) still finds the kept picture.
        using var nextRun = test.NewSource();
        await Assert.That(await nextRun.GetAsync(_noor with { Descriptor = "aad.bmV3" }, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_person_without_an_id_is_kept_by_the_descriptor()
    {
        using var test = new AvatarSourceSetup();
        var noId = new PersonKey(null, "Sam Sample", Descriptor: "aad.U2Ft");
        test.Routes.Json(At("aad.U2Ft"), Avatar(_png));

        await Assert.That(await test.Source.GetAsync(noId, CancellationToken.None)).IsNotNull();
        await Assert.That((await test.Store.GetAvatarAsync(test.Connection.CacheKey, "aad.U2Ft"))!.Image).IsNotNull();
    }

    [Test]
    public async Task Clearing_forgets_the_connections_pictures_in_memory_and_stored()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png));
        await test.Source.GetAsync(_noor, CancellationToken.None);
        await test.Store.SetAvatarAsync("https://dev.azure.com/other-org/", "x", _png, test.Time.GetUtcNow(), test.Time.GetUtcNow().AddDays(-7), AvatarSource.MaxStoredBytes);

        await test.Source.ClearAsync(test.Connection.CacheKey);

        await Assert.That(test.Source.Peek(_noor)).IsNull();
        await Assert.That(await test.Store.CountAvatarsAsync(test.Connection.CacheKey)).IsEqualTo(0);
        await Assert.That(await test.Store.CountAvatarsAsync("https://dev.azure.com/other-org/")).IsEqualTo(1);
        await Assert.That(await test.Source.GetAsync(_noor, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(2);
    }

    [Test]
    public async Task A_load_in_flight_when_cleared_stores_nothing()
    {
        using var test = new AvatarSourceSetup();
        var answer = new TaskCompletionSource();
        test.Routes.Json(At(_noor.Descriptor!), Avatar(_png)).Delay(At(_noor.Descriptor!), answer.Task);

        var load = test.Source.GetAsync(_noor, CancellationToken.None);
        await test.Source.ClearAsync(test.Connection.CacheKey);
        answer.SetResult();
        await load;

        await Assert.That(await test.Store.CountAvatarsAsync(test.Connection.CacheKey)).IsEqualTo(0);
        await Assert.That(test.Source.Peek(_noor)).IsNull();
    }

    [Test]
    public async Task The_memory_keeps_the_last_500_people()
    {
        using var test = new AvatarSourceSetup();
        for (var i = 0; i <= AvatarSource.MemoryCapacity; i++)
        {
            var id = $"5a3c1e00-0000-4000-8000-{i:D12}";
            test.Routes.Json(At("aad.P" + i), Avatar(_png));
            await test.Source.GetAsync(new PersonKey(id, "P", Descriptor: "aad.P" + i), CancellationToken.None);
        }

        await Assert.That(test.Source.Peek(new PersonKey("5a3c1e00-0000-4000-8000-000000000000", "P", Descriptor: "aad.P0"))).IsNull();
        await Assert.That(test.Source.Peek(new PersonKey($"5a3c1e00-0000-4000-8000-{AvatarSource.MemoryCapacity:D12}", "P", Descriptor: "aad.P" + AvatarSource.MemoryCapacity))).IsNotNull();
    }

    private static string At(string descriptor) => "_apis/graph/Subjects/" + Uri.EscapeDataString(descriptor) + "/avatars";

    private static string Avatar(byte[] bytes) =>
        $$"""{"isAutoGenerated":false,"size":"large","value":"{{Convert.ToBase64String(bytes)}}"}""";
}
