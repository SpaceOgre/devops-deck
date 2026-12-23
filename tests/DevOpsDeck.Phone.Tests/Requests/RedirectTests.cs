using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>The phone goes only where this app sent it: a redirect is an answer, never an address to go on to.</summary>
public sealed class RedirectTests
{
    [Test]
    [Arguments("https://spsinvented1.vssps.visualstudio.com/_signin?realm=dev.azure.com")]
    [Arguments("https://login.microsoftonline.com/common/oauth2/authorize?client_id=x")]
    [Arguments("/_signin?reply_to=x")]
    public async Task One_to_a_sign_in_page_is_a_token_that_is_not_accepted(string to)
    {
        using var network = Redirecting(HttpStatusCode.Found, to);
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var refused = await Assert.That(async () => await Connection(client).Core.GetConnectionDataAsync()).Throws<AdoApiException>();
        await Assert.That(refused!.Kind).IsEqualTo(AdoErrorKind.SignInRequired);
        await Assert.That(Trouble.Of(refused, ReadSubject.PullRequests, TimeProvider.System).Kind).IsEqualTo(TroubleKind.TokenRefused);
        await Assert.That(network.Sent).IsEqualTo(1);
    }

    [Test]
    [Arguments(HttpStatusCode.MovedPermanently, "https://elsewhere.example.com/secret-path")]
    [Arguments(HttpStatusCode.Found, "https://dev.azure.com/fabrikam-sample/secret-path")]
    [Arguments(HttpStatusCode.TemporaryRedirect, "https://elsewhere.example.com/secret-path")]
    [Arguments(HttpStatusCode.PermanentRedirect, null)]
    public async Task Any_other_is_an_error_in_words(HttpStatusCode status, string? to)
    {
        using var network = Redirecting(status, to);
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var refused = await Assert.That(async () => await Connection(client).Core.GetConnectionDataAsync()).Throws<AdoApiException>();
        var trouble = Trouble.Of(refused!, ReadSubject.PullRequests, TimeProvider.System);
        await Assert.That(trouble.Kind).IsEqualTo(TroubleKind.Other);
        await Assert.That(trouble.Text).IsEqualTo("Azure DevOps sent the app on to another address. The app does not follow that, so pull requests could not be read.");
        await Assert.That(network.Sent).IsEqualTo(1);
    }

    /// <summary>
    /// A 307 asks for the same request once more somewhere else, the question in its body included. A real client with the
    /// network of a real build, which is only led to a server on this machine in place of Azure DevOps.
    /// </summary>
    [Test]
    public async Task A_307_never_sends_a_body_again()
    {
        await using var server = new SendingOnServer("307 Temporary Redirect");
        using var network = new LedElsewhere(server.Address, PhoneSession.Network());
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network);
        var refused = await Assert.That(async () => await Connection(client).WorkItems.QueryIdsAsync("Sample Project", "SELECT [System.Id] FROM WorkItems")).Throws<AdoApiException>();
        await Assert.That((int?)refused!.StatusCode).IsEqualTo(307);
        await Assert.That(server.Requests.Count).IsEqualTo(1);
        await Assert.That(server.Requests[0]).StartsWith("POST /fabrikam-sample/").And.Contains("SELECT [System.Id]");
    }

    /// <summary>The network of a real build itself.</summary>
    [Test]
    [Arguments("302 Found")]
    [Arguments("307 Temporary Redirect")]
    [Arguments("308 Permanent Redirect")]
    public async Task The_network_of_a_real_build_follows_none(string status)
    {
        await using var server = new SendingOnServer(status);
        using var client = new HttpClient(PhoneSession.Network());
        using var body = new StringContent("the question");
        using var answer = await client.PostAsync(new Uri(server.Address, "first"), body);
        await Assert.That((int)answer.StatusCode).IsEqualTo(int.Parse(status[..3], CultureInfo.InvariantCulture));
        await Assert.That(server.Requests.Count).IsEqualTo(1);
        await Assert.That(server.Requests[0]).StartsWith("POST /first ").And.Contains("the question");
    }

    private static StubNetwork Redirecting(HttpStatusCode status, string? to) => new(_ =>
    {
        var answer = new HttpResponseMessage(status);
        answer.Headers.Location = to is null ? null : new Uri(to, UriKind.RelativeOrAbsolute);
        return answer;
    });

    private static ActiveConnection Connection(HttpClient client) => new(
        new AdoHttp(client, Organisation(), new PatCredential("fixture-token"), PhoneSession.Options(TimeProvider.System)),
        "Sample Project", Guid.NewGuid(), "Sample Project Team", Guid.NewGuid());

    private static AdoOrganization Organisation() =>
        AdoOrganization.TryParse("https://dev.azure.com/fabrikam-sample/", out var organisation, out var error) ? organisation : throw new InvalidOperationException(error);

    /// <summary>Sends every request to <paramref name="to"/> instead of the organisation's host, and changes nothing else.</summary>
    private sealed class LedElsewhere(Uri to, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri(to, request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>A server on this machine that keeps each request and sends it on to itself.</summary>
    private sealed class SendingOnServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly string _status;
        private readonly Task _serving;

        internal SendingOnServer(string status)
        {
            _status = status;
            _listener.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
            _serving = ServeAsync();
        }

        internal Uri Address { get; }

        internal List<string> Requests { get; } = [];

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _serving;
            _listener.Dispose();
            _stop.Dispose();
        }

        // All of it: as long as its header says, or up to the last of its parts.
        private static bool IsWhole(string request)
        {
            var end = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0)
            {
                return false;
            }

            const string Length = "Content-Length: ";
            var length = request[..end].Split("\r\n").FirstOrDefault(h => h.StartsWith(Length, StringComparison.OrdinalIgnoreCase));
            return length is null
                ? !request[..end].Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase) || request.EndsWith("\r\n0\r\n\r\n", StringComparison.Ordinal)
                : request.Length - end - 4 >= int.Parse(length[Length.Length..], CultureInfo.InvariantCulture);
        }

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using var caller = await _listener.AcceptTcpClientAsync(_stop.Token);
                    var stream = caller.GetStream();
                    var read = new byte[4096];
                    var text = string.Empty;
                    while (!IsWhole(text) && await stream.ReadAsync(read, _stop.Token) is > 0 and var count)
                    {
                        text += Encoding.ASCII.GetString(read, 0, count);
                    }

                    Requests.Add(text);
                    var answer = $"HTTP/1.1 {_status}\r\nLocation: {Address}second\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), _stop.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // The test is over.
            }
        }
    }
}
