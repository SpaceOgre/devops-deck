using System.Net;
using System.Net.Sockets;
using System.Text;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// The reads off the organisation's own host follow no redirect: a 307 or 308 would send a search's body (the text, the
/// project) again to wherever it names. Run through the app's own handler (<see cref="AdoHttp.CreateHandler"/>) against a
/// server on this machine, the addresses rewritten to it once <see cref="AdoHttp"/> has checked them.
/// </summary>
public class AdoHttpRedirectTests
{
    private static readonly Guid _person = Guid.Parse("7b1d2e00-0000-4000-8000-000000000001");

    [Test]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.PermanentRedirect)]
    [Arguments(HttpStatusCode.Redirect)]
    public async Task A_redirected_search_sends_one_request(HttpStatusCode status)
    {
        using var server = new RedirectingServer(status);
        var http = Http(server);

        var error = await Assert.That(() => new SearchClient(http).SearchCodeAsync("Sample Project", "invoice", 10, CancellationToken.None))
            .Throws<AdoApiException>();

        await Assert.That(error!.StatusCode).IsEqualTo(status);
        await Assert.That(server.Requests).IsEquivalentTo(["POST"]);
    }

    [Test]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.Redirect)]
    public async Task A_redirected_avatar_or_identities_read_sends_one_request_and_fails(HttpStatusCode status)
    {
        using var server = new RedirectingServer(status);
        var http = Http(server);
        var organization = http.Organization;

        await Assert.That(() => http.GetGraphAvatarAsync(organization.GraphAvatarUri("aad.abc"), AdoJsonContext.Default.GraphAvatar, 1024, CancellationToken.None))
            .Throws<AdoApiException>();
        await Assert.That(server.Requests).IsEquivalentTo(["GET"]);

        await Assert.That(() => http.GetIdentitiesAsync(organization.IdentitiesUri([_person]), AdoJsonContext.Default.AdoListIdentityRead, 1024, CancellationToken.None))
            .Throws<AdoApiException>();
        await Assert.That(server.Requests).IsEquivalentTo(["GET", "GET"]);
    }

    [Test]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.PermanentRedirect)]
    public async Task A_redirected_upload_does_not_send_the_file_on(HttpStatusCode status)
    {
        using var server = new RedirectingServer(status);
        var error = await Assert.That(() => new WorkItemsClient(Http(server)).UploadAttachmentAsync("Sample Project", 4101, "a.png", "bytes"u8.ToArray()))
            .Throws<AdoApiException>();

        await Assert.That(error!.StatusCode).IsEqualTo(status);
        await Assert.That(server.Requests).IsEquivalentTo(["POST"]);
        await Assert.That(error.WriteMayHaveArrived).IsFalse();
        await Assert.That(error.Kind).IsEqualTo(AdoErrorKind.Unexpected);
    }

    [Test]
    [Arguments("https://sign-in.example.com/_signin?realm=dev.azure.com")]
    [Arguments("/_signin?realm=dev.azure.com")]
    public async Task An_upload_sent_to_the_sign_in_page_asks_for_a_new_token(string location)
    {
        using var server = new RedirectingServer(HttpStatusCode.Redirect, location);
        var error = await Assert.That(() => new WorkItemsClient(Http(server)).UploadAttachmentAsync("Sample Project", 4101, "a.png", "bytes"u8.ToArray()))
            .Throws<AdoApiException>();

        await Assert.That(error!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(error.WriteMayHaveArrived).IsFalse();
        await Assert.That(server.Requests).IsEquivalentTo(["POST"]);
    }

    [Test]
    public async Task The_organisation_s_own_reads_follow_one_as_before()
    {
        using var server = new RedirectingServer(HttpStatusCode.TemporaryRedirect);
        var http = Http(server);

        var projects = await new CoreClient(http).ListProjectsAsync().ToListAsync();

        await Assert.That(projects).IsEmpty();
        await Assert.That(server.Requests).IsEquivalentTo(["GET", "GET"]);
    }

    private static AdoHttp Http(RedirectingServer server) => new(
        new HttpClient(new ToServer(server.Address, AdoHttp.CreateHandler())),
        AdoOrganization.Parse("https://dev.azure.com/contoso-test"),
        new PatCredential(TestAdo.Pat));

    private sealed class ToServer(Uri server, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri(server, request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }

    // Answers the first request of each pair with a redirect to /elsewhere, and /elsewhere with an empty list.
    private sealed class RedirectingServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<string> _requests = [];
        private readonly HttpStatusCode _status;

        private readonly string? _location;

        public RedirectingServer(HttpStatusCode status, string? location = null)
        {
            (_status, _location) = (status, location);
            _listener.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
            _ = ServeAsync();
        }

        public Uri Address { get; }

        public IReadOnlyList<string> Requests
        {
            get
            {
                lock (_requests)
                {
                    return [.. _requests];
                }
            }
        }

        public void Dispose() => _listener.Dispose();

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    await using var stream = client.GetStream();
                    var read = new byte[64 * 1024];
                    var text = string.Empty;
                    var length = 0;
                    while (!Complete(text = Encoding.ASCII.GetString(read, 0, length)))
                    {
                        var count = await stream.ReadAsync(read.AsMemory(length));
                        if (count == 0)
                        {
                            break;
                        }

                        length += count;
                    }

                    lock (_requests)
                    {
                        _requests.Add(text[..text.IndexOf(' ', StringComparison.Ordinal)]);
                    }

                    const string Body = """{"count":0,"value":[]}""";
                    var answer = text.Contains(" /elsewhere ", StringComparison.Ordinal)
                        ? $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n{Body}"
                        : $"HTTP/1.1 {(int)_status} Moved\r\nLocation: {_location ?? $"{Address}elsewhere"}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException)
            {
                // Disposed at the end of the test.
            }
        }

        private static bool Complete(string request)
        {
            var end = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0)
            {
                return false;
            }

            var header = request.Split("\r\n").FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            return header is null || request.Length - end - 4 >= int.Parse(header.AsSpan(15), System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
