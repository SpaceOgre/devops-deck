namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// Records the method, address and body of every request with a body, then passes it on. A test can change what the
/// fixtures answer from one refresh to the next: <see cref="MapUri"/> sends a request to another fixture (a new pull
/// request's details answered by an existing one's), <see cref="MapBody"/> rewrites a response's JSON.
/// </summary>
internal sealed class CapturingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly List<(string, string, string)> _bodies = [];
    private readonly List<(string, string)> _sent = [];

    /// <summary>Every request as it was sent (its method and original address), with or without a body, in order.</summary>
    public IReadOnlyList<(string Method, string Uri)> Sent
    {
        get
        {
            lock (_sent)
            {
                return [.. _sent];
            }
        }
    }

    /// <summary>Rewrites a request's address before the fixtures answer it; null leaves it.</summary>
    public Func<string, string>? MapUri { get; set; }

    /// <summary>Answers an empty list (<c>{"count":0,"value":[]}</c>) to the GETs whose address it matches; null for none.</summary>
    public Func<string, bool>? EmptyList { get; set; }

    /// <summary>
    /// Holds the requests whose (original) address it is given until the task it returns completes; null holds nothing.
    /// A test stops something while its request is in flight with it.
    /// </summary>
    public Func<string, Task>? Hold { get; set; }

    /// <summary>
    /// Answers a request with a status of its own (a refusal: 403, 409) instead of the fixtures, given its method and
    /// (original) address; null, or a null status, passes it on.
    /// </summary>
    public Func<string, string, System.Net.HttpStatusCode?>? Status { get; set; }

    /// <summary>
    /// Fails a request as the network would (no answer: <see cref="HttpRequestException"/>), given its method and
    /// (original) address; null, or false, passes it on.
    /// </summary>
    public Func<string, string, bool>? NoAnswer { get; set; }

    /// <summary>Rewrites a response body, given the request's (original) address; null leaves it.</summary>
    public Func<string, string, string>? MapBody { get; set; }

    /// <summary>
    /// Answers a request with this JSON at once, given its (original) address: nothing is waited for on the way, so the
    /// caller goes on without giving up its thread. Null, or a null body, passes it on.
    /// </summary>
    public Func<string, string?>? AtOnce { get; set; }

    public IReadOnlyList<(string Method, string Uri, string Body)> Bodies
    {
        get
        {
            lock (_bodies)
            {
                return [.. _bodies];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_sent)
        {
            _sent.Add((request.Method.Method, request.RequestUri!.AbsoluteUri));
        }

        if (request.Content is { } content)
        {
            var body = await content.ReadAsStringAsync(cancellationToken);
            lock (_bodies)
            {
                _bodies.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, body));
            }
        }

        var uri = request.RequestUri!.AbsoluteUri;
        if (AtOnce?.Invoke(uri) is { } known)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(known, System.Text.Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }

        if (Hold is { } hold)
        {
            await hold(uri);
        }

        if (NoAnswer?.Invoke(request.Method.Method, uri) == true)
        {
            throw new HttpRequestException("No answer (the test's network is down).");
        }

        if (Status?.Invoke(request.Method.Method, uri) is { } status)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"message":"Refused by the test.","typeKey":"TestRefusal"}""", System.Text.Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }

        if (request.Method == HttpMethod.Get && EmptyList?.Invoke(uri) == true)
        {
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"count":0,"value":[]}""", System.Text.Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }

        if (MapUri is { } mapUri)
        {
            request.RequestUri = new Uri(mapUri(uri));
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (MapBody is { } mapBody)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Content = new StringContent(mapBody(uri, text), System.Text.Encoding.UTF8, "application/json");
        }

        return response;
    }
}
