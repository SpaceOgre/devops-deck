using System.Net;
using System.Text;

namespace DevOpsDeck.AzureDevOps.Tests.Support;

/// <summary>An <see cref="HttpMessageHandler"/> that answers from a queue and records every request.</summary>
internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();

    public List<RecordedRequest> Requests { get; } = [];

    public FakeHandler Respond(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _responses.Enqueue(respond);
        return this;
    }

    public FakeHandler Respond(HttpStatusCode status, string? body = null, string mediaType = "application/json", Action<HttpResponseMessage>? configure = null) =>
        Respond(_ =>
        {
            var response = new HttpResponseMessage(status);
            if (body is not null)
            {
                response.Content = new StringContent(body, Encoding.UTF8, mediaType);
            }

            configure?.Invoke(response);
            return response;
        });

    public FakeHandler RespondJson(string json, Action<HttpResponseMessage>? configure = null) =>
        Respond(HttpStatusCode.OK, json, configure: configure);

    public FakeHandler RespondFixture(string name, Action<HttpResponseMessage>? configure = null) =>
        Respond(HttpStatusCode.OK, Fixture.Read(name), name.EndsWith(".html", StringComparison.Ordinal) ? "text/html" : "application/json", configure);

    public FakeHandler Throw(Exception exception) => Respond(_ => throw exception);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.Scheme,
            request.Headers.Authorization?.Parameter,
            request.Content?.Headers.ContentType?.MediaType,
            body,
            request.Version)
        {
            IfMatch = request.Headers.TryGetValues("If-Match", out var versions) ? string.Join(", ", versions) : null,
        });

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException($"No response queued for {request.Method} {request.RequestUri}.");
        }

        var response = _responses.Dequeue()(request);
        response.RequestMessage ??= request;
        return response;
    }
}

internal sealed record RecordedRequest(
    HttpMethod Method,
    Uri Uri,
    string? AuthScheme,
    string? AuthParameter,
    string? ContentType,
    string? Body,
    Version Version)
{
    /// <summary>The <c>If-Match</c> header as sent, or null.</summary>
    public string? IfMatch { get; init; }
}
