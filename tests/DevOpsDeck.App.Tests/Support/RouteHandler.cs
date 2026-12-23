using System.Net;
using System.Text;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// An HTTP handler that answers by path (relative to the organisation, without query; on the identity service relative to
/// <c>/{organisation}/</c> there) and records requests.
/// </summary>
internal sealed class RouteHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _delays = new(StringComparer.Ordinal);

    public List<HttpRequestMessage> Requests { get; } = [];

    public RouteHandler Json(string path, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes[path] = () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return this;
    }

    public RouteHandler Bytes(string path, byte[] bytes, string mediaType, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes[path] = () =>
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
            return new HttpResponseMessage(status) { Content = content };
        };
        return this;
    }

    /// <summary>Answers <paramref name="path"/> with whatever <paramref name="respond"/> builds.</summary>
    public RouteHandler Respond(string path, Func<HttpResponseMessage> respond)
    {
        _routes[path] = respond;
        return this;
    }

    public RouteHandler Status(string path, HttpStatusCode status)
    {
        _routes[path] = () => new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"no\"}", Encoding.UTF8, "application/json") };
        return this;
    }

    public RouteHandler Throw(string path, Exception exception)
    {
        _routes[path] = () => throw exception;
        return this;
    }

    /// <summary>Holds the answer to <paramref name="path"/> until <paramref name="until"/> completes.</summary>
    public RouteHandler Delay(string path, Task until)
    {
        _delays[path] = until;
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var uri = request.RequestUri!;
        var relative = uri.AbsolutePath.TrimStart('/');
        if (uri.Host is "dev.azure.com" or "vssps.dev.azure.com")
        {
            relative = relative[(relative.IndexOf('/', StringComparison.Ordinal) + 1)..];
        }

        if (_delays.TryGetValue(relative, out var delay))
        {
            await delay.WaitAsync(cancellationToken);
        }

        return _routes.TryGetValue(relative, out var respond)
            ? respond()
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"unmapped " + relative + "\"}", Encoding.UTF8, "application/json") };
    }
}
