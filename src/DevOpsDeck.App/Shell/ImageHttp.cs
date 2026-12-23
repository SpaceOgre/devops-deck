using System.Net;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The HTTP clients for images on hosts other than the organisation (<see cref="AppServices.AnonymousHttp"/>):
/// they never carry the organisation's token, a credential or a cookie.
/// </summary>
public static class ImageHttp
{
    /// <summary>
    /// The app's client: no credentials (not even the OS's default ones), no cookies kept or sent, at most 3
    /// redirects, compressed responses, pooled connections recycled every 5 minutes.
    /// </summary>
    public static HttpClient CreateAnonymousClient() =>
        new(new SocketsHttpHandler
        {
            UseCookies = false,
            Credentials = null,
            PreAuthenticate = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

    /// <summary>Fixture mode's client: never goes to the network, so every such image shows its placeholder.</summary>
    public static HttpClient CreateOfflineClient() => new(new OfflineHandler());

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            Console.Error.WriteLine($"Fixture mode: no network; not loading {request.RequestUri?.AbsoluteUri}");
            throw new HttpRequestException("Fixture mode has no network.");
        }
    }
}
