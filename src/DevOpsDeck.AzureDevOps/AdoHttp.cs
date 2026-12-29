using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// The transport every area client (<see cref="CoreClient"/>, <see cref="WorkClient"/>, …) calls through.
/// Builds the URL (organisation base + escaped path + query + <c>api-version</c>), adds the credential per
/// request, sends typed JSON bodies, reads typed results, retries throttled requests a bounded number of
/// times, and turns every failure into one <see cref="AdoApiException"/>.
/// </summary>
/// <remarks>
/// Paths are relative to the organisation (<c>_apis/projects</c>, <c>{project}/_apis/…</c>); escape names
/// with <see cref="AdoPath.Segment"/>. Pass query parameters as an <see cref="AdoQuery"/>, never in the path.
/// </remarks>
public sealed class AdoHttp
{
    /// <summary>The response header that carries the token for the next page.</summary>
    public const string ContinuationTokenHeader = "x-ms-continuationtoken";

    private const string JsonMediaType = "application/json";
    /// <summary>The content type of a JSON Patch body (work item updates).</summary>
    public const string JsonPatchMediaType = "application/json-patch+json";
    private const int MaxServerMessageLength = 500;
    private const string TextMediaType = "text/plain";
    public const string BytesMediaType = "application/octet-stream";
    private const long MaxErrorBodyBytes = 64 * 1024;

    internal static readonly ProductInfoHeaderValue UserAgent = new(
        "DevOpsDeck",
        typeof(AdoHttp).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    // Set on a request whose redirect is not to be followed (RedirectChoiceHandler).
    internal static readonly HttpRequestOptionsKey<bool> NoRedirects = new("DevOpsDeck.NoRedirects");

    private readonly HttpClient _http;
    private readonly IAdoCredential _credential;
    private readonly AdoHttpOptions _options;
    private AdoRateLimitStatus? _lastRateLimit;

    /// <summary>Creates the transport.</summary>
    /// <param name="httpClient">
    /// A shared client: <see cref="CreateHttpClient"/> in the app, one over a fake handler in tests. Its
    /// default headers are not touched; the credential is added to each request.
    /// </param>
    /// <param name="organization">The organisation every path is relative to.</param>
    /// <param name="credential">Supplies the <c>Authorization</c> header.</param>
    /// <param name="options">Retry and version settings; defaults when <see langword="null"/>.</param>
    public AdoHttp(HttpClient httpClient, AdoOrganization organization, IAdoCredential credential, AdoHttpOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(credential);
        _http = httpClient;
        Organization = organization;
        _credential = credential;
        _options = options ?? new AdoHttpOptions();
    }

    /// <summary>The organisation this transport talks to.</summary>
    public AdoOrganization Organization { get; }

    /// <summary>
    /// A transport for the same organisation, with the same client, credential and rules, that never sends a throttled
    /// request again: for a caller that stops at the first one.
    /// </summary>
    public AdoHttp WithoutRetries() => new(_http, Organization, _credential, _options.WithoutRetries());

    /// <summary>How its requests are signed in.</summary>
    public AdoSignIn SignIn => _credential.SignIn;

    /// <summary>The clock its waits go by.</summary>
    public TimeProvider Time => _options.TimeProvider;

    /// <summary>
    /// The rate-limit headers of the latest response that had any, or <see langword="null"/> if none has yet.
    /// The sync engine reads it to slow down before Azure DevOps starts rejecting requests. A response with only
    /// <c>X-RateLimit-Delay</c> says nothing about what is left or how long to wait, so it does not replace this
    /// (<see cref="AdoHttpOptions.OnRateLimit"/> is told of it).
    /// </summary>
    public AdoRateLimitStatus? LastRateLimit => Volatile.Read(ref _lastRateLimit);

    /// <summary>
    /// Called with every person (identity id, subject descriptor) an answer carries both for, while the answer is read
    /// (<see cref="IdentitiesSeen"/>): the app learns descriptors a later payload leaves out. Set by the session that
    /// uses this transport; null: nothing is called. Whatever it throws is ignored.
    /// </summary>
    public Action<string, string>? OnIdentity { get; set; }

    /// <summary>
    /// Called with every person (identity id, sign-in name) an answer carries both for, while the answer is read
    /// (<see cref="IdentitiesSeen"/>): the app shows the sign-in name on a person's card without a request of its own.
    /// Never for a group. Set by the session that uses this transport; null: nothing is called. Whatever it throws is
    /// ignored.
    /// </summary>
    public Action<string, string>? OnSignInName { get; set; }

    /// <summary>
    /// Creates the <see cref="HttpClient"/> the app shares across all calls: HTTP/2 where the server offers it,
    /// compressed responses, pooled connections recycled every 5 minutes (so DNS changes are picked up), and
    /// a <paramref name="timeout"/> per request (default 60 seconds).
    /// </summary>
    public static HttpClient CreateHttpClient(TimeSpan? timeout = null)
    {
        return new HttpClient(CreateHandler())
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = timeout ?? TimeSpan.FromSeconds(60),
        };
    }

    /// <summary>
    /// The handler under <see cref="CreateHttpClient"/>: it follows redirects for the organisation's own requests and none
    /// for the reads off its host.
    /// </summary>
    public static HttpMessageHandler CreateHandler() => new RedirectChoiceHandler();

    /// <summary>GETs <paramref name="path"/> and reads the result as <typeparamref name="T"/>.</summary>
    public async Task<T> GetAsync<T>(
        string path,
        JsonTypeInfo<T> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(HttpMethod.Get, path, query, apiVersion, null, resultType, cancellationToken).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>
    /// GETs <paramref name="path"/> and reads the result as <typeparamref name="T"/>, reading at most
    /// <paramref name="maxBytes"/> of the answer: one declared or read over it fails as <see cref="AdoErrorKind.Unexpected"/>
    /// without being parsed (an answer whose size depends on what a build published: test results, coverage).
    /// </summary>
    public async Task<T> GetBoundedAsync<T>(
        string path,
        JsonTypeInfo<T> resultType,
        long maxBytes,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        var response = await SendAsync(
            HttpMethod.Get,
            path,
            query,
            apiVersion,
            null,
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct, maxBytes),
            JsonMediaType,
            cancellationToken).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>
    /// GETs a list that comes in one <c>{ "count", "value" }</c> envelope (not paged) and returns its items; an
    /// envelope without <c>value</c> is an empty list.
    /// </summary>
    public async Task<IReadOnlyList<T>> GetListAsync<T>(
        string path,
        JsonTypeInfo<AdoList<T>> listType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        var list = await GetAsync(path, listType, query, apiVersion, cancellationToken).ConfigureAwait(false);
        return list.Value ?? [];
    }

    /// <summary>
    /// GETs <paramref name="path"/> as plain text (a build log) and keeps its tail: the last
    /// <see cref="TextTailLimits.MaxLines"/> lines, at most <see cref="TextTailLimits.MaxKeptBytes"/> of them (UTF-8), each
    /// cut at <see cref="TextTailLimits.MaxLineChars"/>. The text is read as a stream, line by line, so a long answer never
    /// sits in memory whole; reading stops once <see cref="TextTailLimits.MaxDownloadBytes"/> have been read
    /// (<see cref="TextTail.ReachedDownloadCap"/>: what is kept is then not the tail). Line numbers are counted over
    /// everything read, so <see cref="TextTail.FirstLine"/> is the kept first line's number. The same checks as a JSON read:
    /// HTTP 203 or an HTML answer (by its content type or a first character <c>&lt;</c>) is
    /// <see cref="AdoErrorKind.SignInRequired"/>, an error status maps to its kind (its body read up to 64 KB for
    /// Azure DevOps's message), throttling is retried, and a failure reaches <see cref="AdoHttpOptions.OnFailure"/>.
    /// </summary>
    public async Task<TextTail> GetTextTailAsync(
        string path,
        TextTailLimits limits,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var response = await SendAsync(
            HttpMethod.Get,
            path,
            query,
            apiVersion,
            null,
            (message, requestPath, ct) => ReadTextTailAsync(message, limits, requestPath, ct),
            TextMediaType,
            cancellationToken).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>POSTs <paramref name="body"/> as JSON and reads the result as <typeparamref name="TResult"/>.</summary>
    public Task<TResult> PostAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendWithResultAsync(HttpMethod.Post, path, JsonBody(body, bodyType, JsonMediaType), resultType, query, apiVersion, cancellationToken);

    /// <summary>
    /// POSTs with no body and ignores the response body: a call whose documentation gives no request body (Pull Request
    /// Comment Likes - Create). Only the status decides.
    /// </summary>
    public Task PostWithoutBodyAsync(
        string path,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<object>(HttpMethod.Post, path, query, apiVersion, null, null, cancellationToken);

    /// <summary>PUTs with no body and ignores the response body (Comments Reactions - Create). Only the status decides.</summary>
    public Task PutWithoutBodyAsync(
        string path,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<object>(HttpMethod.Put, path, query, apiVersion, null, null, cancellationToken);

    /// <summary>PATCHes with <paramref name="body"/> as JSON and reads the result as <typeparamref name="TResult"/>.</summary>
    public Task<TResult> PatchAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendWithResultAsync(HttpMethod.Patch, path, JsonBody(body, bodyType, JsonMediaType), resultType, query, apiVersion, cancellationToken);

    /// <summary>PATCHes with <paramref name="body"/> as JSON and ignores the response body (a stage update answers none).</summary>
    public Task PatchAsync<TBody>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<TBody>(HttpMethod.Patch, path, query, apiVersion, JsonBody(body, bodyType, JsonMediaType), null, cancellationToken);

    /// <summary>
    /// PATCHes with no body and ignores the response body: a call whose documentation gives no request body (Requeue Policy
    /// Evaluation). Only the status decides, so an answer of another shape, or none, is still a success. It starts a build,
    /// so it is sent once, as <see cref="PostOnceAsync"/>.
    /// </summary>
    public Task PatchOnceWithoutBodyAsync(
        string path,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Patch,
            path,
            null,
            apiVersion,
            null,
            (message, requestPath, ct) => ReadAsync<object>(message, null, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false);

    /// <summary>
    /// PATCHes with a JSON Patch document (<c>application/json-patch+json</c>), as work item create and
    /// update take, and reads the result as <typeparamref name="TResult"/>.
    /// </summary>
    public Task<TResult> PatchJsonPatchAsync<TResult>(
        string path,
        IReadOnlyList<JsonPatchOperation> operations,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendWithResultAsync(
            HttpMethod.Patch,
            path,
            JsonBody(operations, AdoJsonContext.Default.IReadOnlyListJsonPatchOperation, JsonPatchMediaType),
            resultType,
            query,
            apiVersion,
            cancellationToken);

    /// <summary>
    /// A JSON Patch POST that must not reach the server twice (a create): a 503 with <c>Retry-After</c> is not sent again,
    /// since it may have been processed. A 429 still is: it was not.
    /// </summary>
    public Task<TResult> PostJsonPatchOnceAsync<TResult>(
        string path,
        IReadOnlyList<JsonPatchOperation> operations,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        JsonPatchOnceAsync(HttpMethod.Post, path, operations, resultType, query, apiVersion, cancellationToken);

    /// <summary>A JSON Patch PATCH that must not reach the server twice (an edit), as <see cref="PostJsonPatchOnceAsync"/>.</summary>
    public Task<TResult> PatchJsonPatchOnceAsync<TResult>(
        string path,
        IReadOnlyList<JsonPatchOperation> operations,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        JsonPatchOnceAsync(HttpMethod.Patch, path, operations, resultType, query, apiVersion, cancellationToken);

    private async Task<TResult> JsonPatchOnceAsync<TResult>(
        HttpMethod method,
        string path,
        IReadOnlyList<JsonPatchOperation> operations,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query,
        string? apiVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(
            method,
            path,
            query,
            apiVersion,
            JsonBody(operations, AdoJsonContext.Default.IReadOnlyListJsonPatchOperation, JsonPatchMediaType),
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>
    /// A POST that must not reach the server twice (a run queued): as <see cref="PostAsync"/>, but a 503 with
    /// <c>Retry-After</c> is not sent again, since it may have been processed. A 429 still is: it was not.
    /// </summary>
    public Task<TResult> PostOnceAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        CancellationToken cancellationToken = default) =>
        SendOnceAsync(HttpMethod.Post, path, JsonBody(body, bodyType, JsonMediaType), resultType, cancellationToken);

    /// <summary>A PATCH that must not reach the server twice (an approval's answer), as <see cref="PostOnceAsync"/>.</summary>
    public Task<TResult> PatchOnceAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        CancellationToken cancellationToken = default) =>
        SendOnceAsync(HttpMethod.Patch, path, JsonBody(body, bodyType, JsonMediaType), resultType, cancellationToken);

    /// <summary>
    /// A PATCH that must not reach the server twice (a stage's retry), as <see cref="PostOnceAsync"/>, ignoring the
    /// response body: only the status decides.
    /// </summary>
    public Task PatchOnceAsync<TBody>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Patch,
            path,
            null,
            null,
            JsonBody(body, bodyType, JsonMediaType),
            (message, requestPath, ct) => ReadAsync<object>(message, null, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false);

    /// <summary>
    /// As <see cref="GetBoundedAsync"/>, with the version the answer names (its <c>ETag</c>), which a later write names in turn.
    /// </summary>
    public async Task<Versioned<T>> GetVersionedAsync<T>(
        string path,
        JsonTypeInfo<T> resultType,
        long maxBytes,
        AdoQuery? query = null,
        CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(resultType);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        var response = await SendAsync(
            HttpMethod.Get,
            path,
            query,
            null,
            null,
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct, maxBytes),
            JsonMediaType,
            cancellationToken).ConfigureAwait(false);
        return new(response.Value!, response.Version, response.IsCreated);
    }

    /// <summary>
    /// PUTs <paramref name="body"/> as JSON, once: never sent again after a 503, nor to where a redirect points. With
    /// <paramref name="ifMatch"/> the service carries it out only while what it replaces still has that version.
    /// </summary>
    /// <param name="path">Where to.</param>
    /// <param name="body">What is sent.</param>
    /// <param name="bodyType">How it is written.</param>
    /// <param name="resultType">What the answer is read as.</param>
    /// <param name="maxBytes">The most of the answer that is read.</param>
    /// <param name="query">The query, or null.</param>
    /// <param name="ifMatch">The version it replaces, as an answer named it; null for what must not exist yet.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<Versioned<TResult>> PutOnceAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        long maxBytes,
        AdoQuery? query,
        string? ifMatch,
        CancellationToken cancellationToken = default)
        where TResult : class
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(
            HttpMethod.Put,
            path,
            query,
            null,
            JsonBody(body, bodyType, JsonMediaType),
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct, maxBytes),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false,
            followRedirects: false,
            ifMatch: ifMatch).ConfigureAwait(false);
        return new(response.Value!, response.Version, response.IsCreated);
    }

    /// <summary>
    /// A PATCH that is sent once and never again, whatever the answer: it replaces what was read right before (a comment's text),
    /// and after the wait of a 429 that read is old. Nor does it go to where a redirect points.
    /// </summary>
    public async Task<TResult> PatchOverReadAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(
            HttpMethod.Patch,
            path,
            query,
            apiVersion,
            JsonBody(body, bodyType, JsonMediaType),
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false,
            followRedirects: false,
            retryThrottled: false).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>
    /// POSTs a file's bytes (<c>application/octet-stream</c>), as <see cref="PostOnceAsync"/>: never sent again after a 503,
    /// nor to where a redirect points, which can be another host.
    /// </summary>
    /// <param name="path">Where to, with the file's name in it when the service wants it there.</param>
    /// <param name="shownPath">The path an error and the log name instead, without the file's name.</param>
    /// <param name="body">The bytes, sent as they are.</param>
    /// <param name="resultType">What the answer is read as.</param>
    /// <param name="query">The query, or null.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task<TResult> PostBytesOnceAsync<TResult>(
        string path,
        string shownPath,
        ReadOnlyMemory<byte> body,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        CancellationToken cancellationToken = default) =>
        SendBytesOnceAsync(HttpMethod.Post, path, shownPath, body, resultType, query, cancellationToken);

    /// <summary>PUTs bytes, as <see cref="PostBytesOnceAsync"/> POSTs them.</summary>
    public Task<TResult> PutBytesOnceAsync<TResult>(
        string path,
        ReadOnlyMemory<byte> body,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        CancellationToken cancellationToken = default) =>
        SendBytesOnceAsync(HttpMethod.Put, path, path, body, resultType, query, cancellationToken);

    private async Task<TResult> SendBytesOnceAsync<TResult>(
        HttpMethod method,
        string path,
        string shownPath,
        ReadOnlyMemory<byte> body,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        ArgumentException.ThrowIfNullOrWhiteSpace(shownPath);
        var response = await SendAsync(
            method,
            path,
            query,
            null,
            () => new ReadOnlyMemoryContent(body) { Headers = { ContentType = new MediaTypeHeaderValue(BytesMediaType) } },
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false,
            $"{method.Method} {shownPath.TrimStart('/')}",
            followRedirects: false).ConfigureAwait(false);
        return response.Value!;
    }

    private async Task<TResult> SendOnceAsync<TResult>(
        HttpMethod method, string path, Func<HttpContent> body, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(
            method,
            path,
            null,
            null,
            body,
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>POSTs a JSON Patch document and ignores the response body (a create with <c>validateOnly</c>): only the status decides.</summary>
    public Task PostJsonPatchAsync(
        string path,
        IReadOnlyList<JsonPatchOperation> operations,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<object>(
            HttpMethod.Post,
            path,
            query,
            apiVersion,
            JsonBody(operations, AdoJsonContext.Default.IReadOnlyListJsonPatchOperation, JsonPatchMediaType),
            null,
            cancellationToken);

    /// <summary>PUTs <paramref name="body"/> as JSON and reads the result as <typeparamref name="TResult"/>.</summary>
    public Task<TResult> PutAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendWithResultAsync(HttpMethod.Put, path, JsonBody(body, bodyType, JsonMediaType), resultType, query, apiVersion, cancellationToken);

    /// <summary>
    /// A PUT that is sent once and never again, whatever the answer: it replaces what was read right before (a variable group), and
    /// after the wait of a 429 that read is old. Nor does it go to where a redirect points, which can be another host.
    /// </summary>
    public async Task<TResult> PutOnceAsync<TBody, TResult>(
        string path,
        TBody body,
        JsonTypeInfo<TBody> bodyType,
        JsonTypeInfo<TResult> resultType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(
            HttpMethod.Put,
            path,
            null,
            null,
            JsonBody(body, bodyType, JsonMediaType),
            (message, requestPath, ct) => ReadAsync(message, resultType, requestPath, ct),
            JsonMediaType,
            cancellationToken,
            retryUnavailable: false,
            followRedirects: false,
            retryThrottled: false).ConfigureAwait(false);
        return response.Value!;
    }

    /// <summary>DELETEs <paramref name="path"/> and ignores the response body.</summary>
    public Task DeleteAsync(
        string path,
        AdoQuery? query = null,
        string? apiVersion = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<object>(HttpMethod.Delete, path, query, apiVersion, null, null, cancellationToken);

    /// <summary>
    /// GETs a list endpoint that pages with the <c>x-ms-continuationtoken</c> response header (projects,
    /// builds, …), yielding every item of every page; the next page is requested only when the caller gets there.
    /// </summary>
    public async IAsyncEnumerable<T> GetPagedAsync<T>(
        string path,
        JsonTypeInfo<AdoList<T>> pageType,
        AdoQuery? query = null,
        string? apiVersion = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pageType);
        var pageQuery = query ?? [];
        while (true)
        {
            var response = await SendAsync(HttpMethod.Get, path, pageQuery, apiVersion, null, pageType, cancellationToken).ConfigureAwait(false);
            foreach (var item in response.Value!.Value ?? [])
            {
                yield return item;
            }

            var token = response.ContinuationToken;
            if (string.IsNullOrEmpty(token)
                || pageQuery.Any(p => p.Key == "continuationToken" && p.Value == token))
            {
                yield break;
            }

            pageQuery = pageQuery.With("continuationToken", token);
        }
    }

    /// <summary>
    /// As <see cref="GetPagedAsync"/>, in a list that ends at <paramref name="max"/> items: no page is asked for once it is
    /// full, so exactly <paramref name="max"/> back means there may be more.
    /// </summary>
    public async Task<IReadOnlyList<T>> GetPagedListAsync<T>(
        string path,
        JsonTypeInfo<AdoList<T>> pageType,
        AdoQuery? query,
        int max,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        var items = new List<T>();
        await foreach (var item in GetPagedAsync(path, pageType, query, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            items.Add(item);
            if (items.Count == max)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>
    /// GETs a list endpoint that pages with <c>$top</c> and <c>$skip</c> (teams, …), yielding every item;
    /// stops at the first page shorter than <paramref name="pageSize"/>.
    /// </summary>
    public async IAsyncEnumerable<T> GetPagedBySkipAsync<T>(
        string path,
        JsonTypeInfo<AdoList<T>> pageType,
        int pageSize = 100,
        AdoQuery? query = null,
        string? apiVersion = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pageType);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        var baseQuery = query ?? [];
        for (var skip = 0; ; skip += pageSize)
        {
            var pageQuery = baseQuery
                .With("$top", pageSize.ToString(CultureInfo.InvariantCulture))
                .With("$skip", skip.ToString(CultureInfo.InvariantCulture));
            var response = await SendAsync(HttpMethod.Get, path, pageQuery, apiVersion, null, pageType, cancellationToken).ConfigureAwait(false);
            var items = response.Value!.Value ?? [];
            foreach (var item in items)
            {
                yield return item;
            }

            if (items.Count < pageSize)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// GETs a file the organisation hosts at an absolute <paramref name="uri"/> (a pull request attachment named in
    /// a description), with the credential, and returns its bytes. The credential goes only to the organisation:
    /// a <paramref name="uri"/> it does not own (<see cref="AdoOrganization.Owns"/>) throws
    /// <see cref="ArgumentException"/> before anything is sent. A body over <paramref name="maxBytes"/>, declared or
    /// read, fails as <see cref="AdoErrorKind.Unexpected"/>; so does an HTML answer (a sign-in page) as
    /// <see cref="AdoErrorKind.SignInRequired"/>. Not retried.
    /// </summary>
    public async Task<byte[]> GetFileAsync(Uri uri, long maxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!Organization.Owns(uri))
        {
            throw new ArgumentException("Only files of the connected organisation are read with its credential.", nameof(uri));
        }

        try
        {
            return await GetFileCoreAsync(uri, maxBytes, cancellationToken).ConfigureAwait(false)
                ?? throw new AdoApiException(
                    AdoErrorKind.Unexpected,
                    $"The file is larger than {maxBytes / (1024 * 1024)} MB, so it was not loaded.",
                    requestPath: $"GET {uri.AbsolutePath.TrimStart('/')}");
        }
        catch (AdoApiException ex) when (Reported(ex))
        {
            throw; // never reached: Reported is false, so the exception goes on untouched
        }
    }

    /// <summary>
    /// GETs the raw bytes of a resource of the organisation (a file's content: a blob, an item at a commit) at
    /// <paramref name="path"/>, relative to the organisation as every call is, so the credential only ever goes to the
    /// organisation's own host and base path. It goes through the same send as every read (<see cref="GetTextTailAsync"/>
    /// included): HTTP 203 or an HTML content type is <see cref="AdoErrorKind.SignInRequired"/>, an error status maps to
    /// its kind (its body read up to 64 KB for Azure DevOps's message), throttling is retried, and a failure reaches
    /// <see cref="AdoHttpOptions.OnFailure"/>. What differs from a text read: the bytes are not decoded (the caller
    /// decides the encoding and whether it is binary), a body starting with <c>&lt;</c> is not taken for a sign-in page (a
    /// file may itself be HTML; Azure DevOps serves a blob as <c>application/octet-stream</c>), and a body over
    /// <paramref name="maxBytes"/>, declared or read, gives null after reading at most that much (not a cut copy: the
    /// caller says the file is too large).
    /// </summary>
    public async Task<byte[]?> GetBytesAsync(
        string path,
        AdoQuery? query,
        long maxBytes,
        string? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(
            HttpMethod.Get,
            path,
            query,
            apiVersion,
            null,
            (message, requestPath, ct) => ReadBytesAsync(message, maxBytes, requestPath, ct),
            BytesMediaType,
            cancellationToken).ConfigureAwait(false);
        return response.Value;
    }

    // Null when the body is larger than maxBytes.
    private async Task<byte[]?> GetFileCoreAsync(Uri uri, long maxBytes, CancellationToken cancellationToken)
    {
        var requestPath = $"GET {uri.AbsolutePath.TrimStart('/')}";
        var authorization = await AuthorizeAsync(requestPath, cancellationToken).ConfigureAwait(false);
        try
        {
            return await GetFileOnceAsync(uri, maxBytes, requestPath, authorization, cancellationToken).ConfigureAwait(false);
        }
        catch (AdoApiException ex) when (IsNotSignedIn(ex))
        {
            if (!_credential.Refused(authorization))
            {
                throw;
            }
        }

        authorization = await AuthorizeAsync(requestPath, cancellationToken).ConfigureAwait(false);
        return await GetFileOnceAsync(uri, maxBytes, requestPath, authorization, cancellationToken).ConfigureAwait(false);
    }

    private async Task<byte[]?> GetFileOnceAsync(
        Uri uri, long maxBytes, string requestPath, AuthenticationHeaderValue authorization, CancellationToken cancellationToken)
    {
        // Checked again right before the credential goes on it.
        if (!Organization.Owns(uri))
        {
            throw new ArgumentException("Only files of the connected organisation are read with its credential.", nameof(uri));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri)
        {
            Version = _http.DefaultRequestVersion,
            VersionPolicy = _http.DefaultVersionPolicy,
        };
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.1));
        request.Headers.UserAgent.Add(UserAgent);

        HttpResponseMessage response;
        try
        {
            _options.Sent?.Add();
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdoApiException(AdoErrorKind.Network, $"Azure DevOps did not answer in time ({Organization.BaseUri.Host}).", requestPath: requestPath, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AdoApiException(AdoErrorKind.Network, $"Could not reach Azure DevOps ({Organization.BaseUri.Host}).", requestPath: requestPath, innerException: ex);
        }

        using (response)
        {
            RecordRateLimit(response);
            if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation)
            {
                throw SignInRequired(response.StatusCode, requestPath);
            }

            // An error's body is read (bounded) for its message; a success over the limit is not read at all.
            var tooLarge = response.Content.Headers.ContentLength > maxBytes;
            if (tooLarge && response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = tooLarge ? [] : await ReadBodyAsync(response.Content, maxBytes, Organization.BaseUri.Host, requestPath, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw Failure(response, bytes ?? [], requestPath);
            }

            if (bytes is null)
            {
                return null;
            }

            // A sign-in page instead of the file.
            if (IsHtml(response, bytes))
            {
                throw SignInRequired(response.StatusCode, requestPath);
            }

            return bytes;
        }
    }

    private static bool IsHtmlContentType(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType is { } type && type.Contains("html", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// GETs a person's profile picture from Microsoft's identity service (Graph "Avatars - Get") at
    /// <paramref name="uri"/>, which must be exactly the address <see cref="AdoOrganization.GraphAvatarUri"/> builds:
    /// the one address off the organisation's own host that is sent its credential. Anything else
    /// (<see cref="AdoOrganization.IsGraphAvatar"/> false) throws <see cref="ArgumentException"/> before anything is
    /// sent, and the request's own address is checked again right before the credential is added. GET only. A redirect
    /// is a failure (<see cref="AdoErrorKind.Unexpected"/>), whether the handler hands back the 3xx or followed it (.NET
    /// drops the <c>Authorization</c> header on a redirect, so the credential never went on). A body over
    /// <paramref name="maxBytes"/>, declared or read, fails as <see cref="AdoErrorKind.Unexpected"/>; an HTML answer as
    /// <see cref="AdoErrorKind.SignInRequired"/>; JSON that does not fit <paramref name="resultType"/> as
    /// <see cref="AdoErrorKind.Unexpected"/>. Not retried. Rate limit headers are recorded in
    /// <see cref="LastRateLimit"/> like the organisation's (Azure DevOps's limits are per user across its services).
    /// </summary>
    public async Task<T> GetGraphAvatarAsync<T>(Uri uri, JsonTypeInfo<T> resultType, long maxBytes, CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetOffHostJsonAsync(OffHostRead.GraphAvatar, uri, resultType, maxBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (AdoApiException ex) when (Reported(ex))
        {
            throw; // never reached: Reported is false, so the exception goes on untouched
        }
    }

    /// <summary>
    /// GETs the identities named by id from Microsoft's identity service (Identities - Read Identities) at
    /// <paramref name="uri"/>, which must be exactly an address <see cref="AdoOrganization.IdentitiesUri"/> builds: the
    /// second address off the organisation's own host that is sent its credential.
    /// The same rules as <see cref="GetGraphAvatarAsync{T}"/>, with its own check: anything
    /// <see cref="AdoOrganization.IsIdentitiesRead"/> does not accept throws <see cref="ArgumentException"/> before
    /// anything is sent, and the request's own address is checked again right before the credential is added. GET only;
    /// a redirect is a failure; not retried; rate limit headers go into <see cref="LastRateLimit"/>. The path kept for
    /// errors and the log leaves the ids out.
    /// </summary>
    public async Task<T> GetIdentitiesAsync<T>(Uri uri, JsonTypeInfo<T> resultType, long maxBytes, CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetOffHostJsonAsync(OffHostRead.Identities, uri, resultType, maxBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (AdoApiException ex) when (Reported(ex))
        {
            throw; // never reached: Reported is false, so the exception goes on untouched
        }
    }

    /// <summary>
    /// POSTs a search to Microsoft's search service (Fetch Work Item, Code or Wiki Search Results) at
    /// <paramref name="uri"/>, which must be exactly the address <see cref="AdoOrganization.SearchUri"/> builds for
    /// <paramref name="project"/>: the third address off the organisation's own host that is sent its credential. A
    /// POST that reads: the only body it takes is a <see cref="SearchRequest"/>, and it is no
    /// part of the action pipeline. The same rules as <see cref="GetGraphAvatarAsync{T}"/>, with its own check: anything
    /// <see cref="AdoOrganization.IsSearch"/> does not accept throws <see cref="ArgumentException"/> before the token is
    /// read, and the request's own address is checked again right before the credential is added. A redirect is a
    /// failure; not retried. The path kept for errors and the log has no organisation, project or search text.
    /// </summary>
    public async Task<T> PostSearchAsync<T>(Uri uri, string project, SearchRequest body, JsonTypeInfo<T> resultType, long maxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await GetOffHostJsonAsync(OffHostRead.Search, uri, resultType, maxBytes, cancellationToken, project, body).ConfigureAwait(false);
        }
        catch (AdoApiException ex) when (Reported(ex))
        {
            throw; // never reached: Reported is false, so the exception goes on untouched
        }
    }

    // Two connection pools, since a SocketsHttpHandler cannot be told per request whether to follow redirects.
    private sealed class RedirectChoiceHandler : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _following = Invoker(followRedirects: true);
        private readonly HttpMessageInvoker _direct = Invoker(followRedirects: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            (request.Options.TryGetValue(NoRedirects, out var none) && none ? _direct : _following).SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _following.Dispose();
                _direct.Dispose();
            }

            base.Dispose(disposing);
        }

        private static HttpMessageInvoker Invoker(bool followRedirects) => new(new SocketsHttpHandler
        {
            AllowAutoRedirect = followRedirects,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            EnableMultipleHttp2Connections = true,
        });
    }

    // The three reads off the organisation's own host. Each has its own check on AdoOrganization; a caller cannot pass one.
    private enum OffHostRead
    {
        GraphAvatar,
        Identities,
        Search,
    }

    private bool IsAllowed(OffHostRead read, Uri uri, string? project) => read switch
    {
        OffHostRead.GraphAvatar => Organization.IsGraphAvatar(uri),
        OffHostRead.Identities => Organization.IsIdentitiesRead(uri),
        OffHostRead.Search => project is not null && Organization.IsSearch(uri, project),
    };

    // Search is the one POST: it has a project and a body, the others neither.
    private async Task<T> GetOffHostJsonAsync<T>(
        OffHostRead read,
        Uri uri,
        JsonTypeInfo<T> resultType,
        long maxBytes,
        CancellationToken cancellationToken,
        string? project = null,
        SearchRequest? search = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(resultType);
        var method = read == OffHostRead.Search ? HttpMethod.Post : HttpMethod.Get;
        var host = read == OffHostRead.Search ? AdoOrganization.SearchServiceHost : AdoOrganization.IdentityServiceHost;
        var refusal = read switch
        {
            OffHostRead.GraphAvatar => "Only the organisation's Graph avatar address is read with its credential off its own host.",
            OffHostRead.Identities => "Only the organisation's identities address, as the app builds it, is read with its credential off its own host.",
            OffHostRead.Search => "Only the organisation's search addresses, as the app builds them, are sent its credential off its own host.",
        };
        if (!IsAllowed(read, uri, project))
        {
            throw new ArgumentException(refusal, nameof(uri));
        }

        // What identifies a person (the descriptor, the ids) and a search's project are left out of the path kept in
        // errors and the log.
        var requestPath = read switch
        {
            OffHostRead.GraphAvatar => "GET " + host + "/_apis/graph/Subjects/…/avatars",
            OffHostRead.Identities => "GET " + host + "/_apis/identities?identityIds=…",
            OffHostRead.Search => "POST " + host + "/_apis/search/" + uri.Segments[^1],
        };
        var what = read switch
        {
            OffHostRead.GraphAvatar => "the profile picture",
            OffHostRead.Identities => "the names of people",
            OffHostRead.Search => "the search",
        };
        using var request = new HttpRequestMessage(method, uri)
        {
            Version = _http.DefaultRequestVersion,
            VersionPolicy = _http.DefaultVersionPolicy,
            Content = search is null ? null : JsonBody(search, AdoJsonContext.Default.SearchRequest, JsonMediaType)(),
        };
        // Not followed: a 307 or 308 would send a search's body again to wherever it names.
        request.Options.Set(NoRedirects, true);

        // Checked again on the request itself, right before the credential goes on it.
        if (request.Method != method || request.RequestUri is not { } target || !IsAllowed(read, target, project))
        {
            throw new ArgumentException(refusal, nameof(uri));
        }

        // What these hosts refuse says nothing about the sign-in: whether they take each kind is not known.
        request.Headers.Authorization = await AuthorizeAsync(requestPath, cancellationToken).ConfigureAwait(false);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        request.Headers.UserAgent.Add(UserAgent);

        HttpResponseMessage response;
        try
        {
            _options.Sent?.Add();
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AdoApiException(AdoErrorKind.Network, $"Azure DevOps did not answer in time ({host}).", requestPath: requestPath, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AdoApiException(AdoErrorKind.Network, $"Could not reach Azure DevOps ({host}).", requestPath: requestPath, innerException: ex);
        }

        using (response)
        {
            RecordRateLimit(response);
            var status = response.StatusCode;
            // A 3xx handed back, or an answer for another address than asked (the handler followed a redirect: the
            // shared client's handler sets the final request on the response).
            if ((int)status is >= 300 and < 400
                || (response.RequestMessage?.RequestUri is { } answered
                    && !string.Equals(answered.AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal)))
            {
                throw new AdoApiException(
                    AdoErrorKind.Unexpected,
                    $"Azure DevOps answered {what} with a redirect, which is not followed.",
                    status,
                    requestPath);
            }

            if (status == HttpStatusCode.NonAuthoritativeInformation)
            {
                throw SignInRequired(status, requestPath);
            }

            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw TooLarge(status);
            }

            var bytes = await ReadBodyAsync(response.Content, maxBytes, host, requestPath, cancellationToken).ConfigureAwait(false)
                ?? throw TooLarge(status);
            if (!response.IsSuccessStatusCode)
            {
                throw Failure(response, bytes, requestPath);
            }

            if (IsHtml(response, bytes))
            {
                throw SignInRequired(status, requestPath);
            }

            try
            {
                return JsonSerializer.Deserialize(bytes, resultType) ?? throw new JsonException("The response was JSON null.");
            }
            catch (JsonException ex)
            {
                throw new AdoApiException(
                    AdoErrorKind.Unexpected,
                    $"Azure DevOps sent {what} in a shape this version of DevOpsDeck does not understand.",
                    status,
                    requestPath,
                    innerException: ex);
            }
        }

        AdoApiException TooLarge(HttpStatusCode status) => new(
            AdoErrorKind.Unexpected,
            read switch
            {
                OffHostRead.GraphAvatar => $"The profile picture is larger than {maxBytes / 1024} KB, so it was not loaded.",
                OffHostRead.Identities => $"The answer with the names of people is larger than {maxBytes / 1024} KB, so it was not read.",
                OffHostRead.Search => $"The search answer is larger than {maxBytes / 1024} KB, so it was not read.",
            },
            status,
            requestPath);
    }

    // As ReadPatientlyAsync, with a connection lost mid-answer told as every other network failure.
    private async Task<byte[]?> ReadBodyAsync(HttpContent content, long maxBytes, string host, string requestPath, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadPatientlyAsync(content, maxBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDropped(ex, cancellationToken))
        {
            throw Dropped(ex, host, requestPath);
        }
    }

    /// <summary>Reads <paramref name="content"/> to the end, or returns null once it passes <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]?> ReadBoundedAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var body = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await ReadBoundedAsync(body, maxBytes, cancellationToken).ConfigureAwait(false);
    }

    // The body of an answer of Azure DevOps: each wait for more of it has a limit (AdoHttpOptions.AnswerPatience).
    private async Task<Stream> PatientBodyAsync(HttpContent content, CancellationToken cancellationToken) =>
        new PatientStream(await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), _options.AnswerPatience, _options.TimeProvider);

    private async Task<byte[]?> ReadPatientlyAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        using var body = await PatientBodyAsync(content, cancellationToken).ConfigureAwait(false);
        return await ReadBoundedAsync(body, maxBytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream body, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Builds the absolute URL for a call; exposed for tests and for links that open in the browser.</summary>
    public Uri BuildUri(string path, AdoQuery? query = null, string? apiVersion = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Contains('?', StringComparison.Ordinal) || path.Contains("://", StringComparison.Ordinal))
        {
            throw new ArgumentException("Pass a relative path; put query parameters in an AdoQuery.", nameof(path));
        }

        var builder = new StringBuilder(Organization.BaseUri.AbsoluteUri).Append(path.TrimStart('/')).Append('?');
        (query ?? []).With("api-version", apiVersion ?? _options.ApiVersion).AppendTo(builder);
        return new Uri(builder.ToString(), UriKind.Absolute);
    }

    private async Task<TResult> SendWithResultAsync<TResult>(
        HttpMethod method,
        string path,
        Func<HttpContent> body,
        JsonTypeInfo<TResult> resultType,
        AdoQuery? query,
        string? apiVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resultType);
        var response = await SendAsync(method, path, query, apiVersion, body, resultType, cancellationToken).ConfigureAwait(false);
        return response.Value!;
    }

    private static Func<HttpContent> JsonBody<T>(T body, JsonTypeInfo<T> bodyType, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(bodyType);
        // Serialized once; a fresh content per attempt, since a sent content cannot be sent again.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, bodyType);
        return () => new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(mediaType, "utf-8") } };
    }

    private Task<Response<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        AdoQuery? query,
        string? apiVersion,
        Func<HttpContent>? body,
        JsonTypeInfo<T>? resultType,
        CancellationToken cancellationToken) =>
        SendAsync(method, path, query, apiVersion, body, (response, requestPath, ct) => ReadAsync(response, resultType, requestPath, ct), JsonMediaType, cancellationToken);

    private async Task<Response<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        AdoQuery? query,
        string? apiVersion,
        Func<HttpContent>? body,
        Func<HttpResponseMessage, string, CancellationToken, Task<Response<T>>> read,
        string accept,
        CancellationToken cancellationToken,
        bool retryUnavailable = true,
        string? shownRequest = null,
        bool followRedirects = true,
        string? ifMatch = null,
        bool retryThrottled = true)
    {
        try
        {
            return await SendCoreAsync(method, path, query, apiVersion, body, read, accept, retryUnavailable, shownRequest, followRedirects, ifMatch, retryThrottled, cancellationToken).ConfigureAwait(false);
        }
        catch (AdoApiException ex) when (Reported(ex))
        {
            throw; // never reached: Reported is false, so the exception goes on untouched
        }
    }

    // Hands a failure to AdoHttpOptions.OnFailure from an exception filter, so the exception is thrown on unchanged.
    private bool Reported(AdoApiException exception)
    {
        try
        {
            _options.OnFailure?.Invoke(exception);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failing observer never changes what the caller sees.
        }

        return false;
    }

    private async Task<Response<T>> SendCoreAsync<T>(
        HttpMethod method,
        string path,
        AdoQuery? query,
        string? apiVersion,
        Func<HttpContent>? body,
        Func<HttpResponseMessage, string, CancellationToken, Task<Response<T>>> read,
        string accept,
        bool retryUnavailable,
        string? shownRequest,
        bool followRedirects,
        string? ifMatch,
        bool retryThrottled,
        CancellationToken cancellationToken)
    {
        var uri = BuildUri(path, query, apiVersion);
        var requestPath = shownRequest ?? $"{method.Method} {path.TrimStart('/')}";

        var isSentAgain = false;

        for (var attempt = 0; ; attempt++)
        {
            // Waited for before anything is sent: a write goes with a sign-in that is good, or not at all.
            var authorization = await AuthorizeAsync(requestPath, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(method, uri)
            {
                Version = _http.DefaultRequestVersion,
                VersionPolicy = _http.DefaultVersionPolicy,
                Content = body?.Invoke(),
            };
            request.Options.Set(NoRedirects, !followRedirects);
            request.Headers.Authorization = authorization;
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
            request.Headers.UserAgent.Add(UserAgent);
            if (ifMatch is not null)
            {
                // As the service wrote it, quoted or not. A write that must not replace anything newer never goes without it.
                if (!request.Headers.TryAddWithoutValidation("If-Match", ifMatch))
                {
                    throw new ArgumentException("The version cannot be sent as a header.", nameof(ifMatch));
                }
            }

            HttpResponseMessage response;
            try
            {
                _options.Sent?.Add();
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AdoApiException(
                    AdoErrorKind.Network,
                    $"Azure DevOps did not answer in time ({Organization.BaseUri.Host}). Check your connection and try again.",
                    requestPath: requestPath,
                    innerException: ex);
            }
            catch (HttpRequestException ex)
            {
                throw new AdoApiException(
                    AdoErrorKind.Network,
                    $"Could not reach Azure DevOps ({Organization.BaseUri.Host}). Check your connection and try again.",
                    requestPath: requestPath,
                    innerException: ex);
            }

            using (response)
            {
                var retryAfter = RecordRateLimit(response);
                if (IsThrottled(response) && (retryUnavailable || response.StatusCode == HttpStatusCode.TooManyRequests))
                {
                    var wait = retryAfter ?? _options.DefaultRetryDelay * Math.Pow(2, attempt);
                    if (!retryThrottled || attempt >= _options.MaxRateLimitRetries || wait > _options.MaxRetryDelay)
                    {
                        throw new AdoApiException(
                            AdoErrorKind.RateLimited,
                            "Azure DevOps is limiting requests right now. Wait a little and try again.",
                            response.StatusCode,
                            requestPath,
                            retryAfter: retryAfter);
                    }

                    await _options.Delay(wait, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    if (!followRedirects && (int)response.StatusCode is >= 300 and < 400)
                    {
                        throw Redirected(response, requestPath);
                    }

                    var answer = await read(response, requestPath, cancellationToken).ConfigureAwait(false);
                    return answer with
                    {
                        Version = response.Headers.TryGetValues("ETag", out var versions) ? versions.FirstOrDefault() : null,
                        IsCreated = response.StatusCode == HttpStatusCode.Created,
                    };
                }
                catch (AdoApiException ex) when (IsNotSignedIn(ex))
                {
                    // Only a read goes again, once: a write is never sent a second time because of the sign-in.
                    if (!_credential.Refused(authorization) || isSentAgain || method != HttpMethod.Get)
                    {
                        throw;
                    }

                    isSentAgain = true;
                    attempt--;
                }
                catch (Exception ex) when (IsDropped(ex, cancellationToken))
                {
                    throw Dropped(ex, Organization.BaseUri.Host, requestPath, " Check your connection and try again.");
                }
            }
        }
    }

    // A sign-in that is not to be had is told as any failure: what was asked for was not sent.
    private async ValueTask<AuthenticationHeaderValue> AuthorizeAsync(string requestPath, CancellationToken cancellationToken)
    {
        try
        {
            return await _credential.GetAuthorizationAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AdoSignInException ex)
        {
            throw new AdoApiException(ex.Kind, ex.Message, requestPath: requestPath, innerException: ex) { NothingWasSent = true, SignIn = SignIn };
        }
    }

    // The organisation answered that it does not know who asks.
    private static bool IsNotSignedIn(AdoApiException error) =>
        error.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired && !error.NothingWasSent;

    // The connection lost, or the wait over, while the answer was read: what was asked may well have been done.
    private static bool IsDropped(Exception error, CancellationToken cancellationToken) =>
        error is HttpRequestException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static AdoApiException Dropped(Exception error, string host, string requestPath, string advice = "") =>
        new(
            AdoErrorKind.Network,
            error is StalledAnswerException
                ? $"Azure DevOps did not answer in time ({host}).{advice}"
                : $"The connection to Azure DevOps was lost while its answer was read ({host}).{advice}",
            requestPath: requestPath,
            innerException: error);

    private async Task<Response<T>> ReadAsync<T>(
        HttpResponseMessage response,
        JsonTypeInfo<T>? resultType,
        string requestPath,
        CancellationToken cancellationToken,
        long? maxBytes = null)
    {
        var status = response.StatusCode;
        if (status == HttpStatusCode.NonAuthoritativeInformation)
        {
            throw SignInRequired(status, requestPath);
        }

        byte[] bytes;
        if (maxBytes is { } max)
        {
            // A bounded read: an error body up to 64 KB, an answer up to the cap; over it, nothing is parsed.
            if (!response.IsSuccessStatusCode)
            {
                throw Failure(response, await ReadPatientlyAsync(response.Content, MaxErrorBodyBytes, cancellationToken).ConfigureAwait(false) ?? [], requestPath);
            }

            bytes = (response.Content.Headers.ContentLength > max
                    ? null
                    : await ReadPatientlyAsync(response.Content, max, cancellationToken).ConfigureAwait(false))
                ?? throw new AdoApiException(
                    AdoErrorKind.Unexpected,
                    $"Azure DevOps sent an answer larger than {max / (1024 * 1024)} MB, so it was not read.",
                    status,
                    requestPath);
        }
        else
        {
            bytes = await ReadPatientlyAsync(response.Content, long.MaxValue, cancellationToken).ConfigureAwait(false) ?? [];
        }

        if (!response.IsSuccessStatusCode)
        {
            throw Failure(response, bytes, requestPath);
        }

        if (IsHtml(response, bytes))
        {
            throw SignInRequired(status, requestPath);
        }

        var continuationToken = response.Headers.TryGetValues(ContinuationTokenHeader, out var values)
            ? values.FirstOrDefault()
            : null;

        if (resultType is null)
        {
            return new(default, continuationToken);
        }

        if (bytes.Length == 0)
        {
            throw new AdoApiException(
                AdoErrorKind.Unexpected,
                "Azure DevOps sent an empty answer where data was expected.",
                status,
                requestPath);
        }

        try
        {
            T value;
            using (IdentitiesSeen.Begin(OnIdentity, OnSignInName))
            {
                value = JsonSerializer.Deserialize(bytes, resultType)
                    ?? throw new JsonException("The response was JSON null.");
            }

            return new(value, continuationToken);
        }
        catch (JsonException ex)
        {
            throw new AdoApiException(
                AdoErrorKind.Unexpected,
                "Azure DevOps sent an answer in a shape this version of DevOpsDeck does not understand.",
                status,
                requestPath,
                innerException: ex);
        }
    }

    private async Task<Response<TextTail>> ReadTextTailAsync(
        HttpResponseMessage response,
        TextTailLimits limits,
        string requestPath,
        CancellationToken cancellationToken)
    {
        var status = response.StatusCode;
        if (status == HttpStatusCode.NonAuthoritativeInformation)
        {
            throw SignInRequired(status, requestPath);
        }

        if (!response.IsSuccessStatusCode)
        {
            var errorBytes = await ReadPatientlyAsync(response.Content, MaxErrorBodyBytes, cancellationToken).ConfigureAwait(false) ?? [];
            throw Failure(response, errorBytes, requestPath);
        }

        if (IsHtmlContentType(response))
        {
            throw SignInRequired(status, requestPath);
        }

        using var stream = await PatientBodyAsync(response.Content, cancellationToken).ConfigureAwait(false);
        var tail = await TextTailReader.ReadAsync(stream, limits, cancellationToken).ConfigureAwait(false);
        if (tail.LooksLikeHtml)
        {
            throw SignInRequired(status, requestPath);
        }

        return new(tail.Tail, null);
    }

    // The same checks as ReadTextTailAsync, then the bytes as sent, or null over the cap.
    private async Task<Response<byte[]?>> ReadBytesAsync(
        HttpResponseMessage response,
        long maxBytes,
        string requestPath,
        CancellationToken cancellationToken)
    {
        var status = response.StatusCode;
        if (status == HttpStatusCode.NonAuthoritativeInformation)
        {
            throw SignInRequired(status, requestPath);
        }

        if (!response.IsSuccessStatusCode)
        {
            var errorBytes = await ReadPatientlyAsync(response.Content, MaxErrorBodyBytes, cancellationToken).ConfigureAwait(false) ?? [];
            throw Failure(response, errorBytes, requestPath);
        }

        if (IsHtmlContentType(response))
        {
            throw SignInRequired(status, requestPath);
        }

        // Over the cap: not read at all when declared, else read up to the cap only.
        var bytes = response.Content.Headers.ContentLength > maxBytes
            ? null
            : await ReadPatientlyAsync(response.Content, maxBytes, cancellationToken).ConfigureAwait(false);
        return new(bytes, null);
    }

    private AdoApiException Failure(HttpResponseMessage response, byte[] bytes, string requestPath)
    {
        var status = response.StatusCode;
        var error = ReadError(response, bytes);
        var serverMessage = error?.Message is { Length: > 0 } message
            ? _credential.Redact(message.Length > MaxServerMessageLength ? message[..MaxServerMessageLength] + "…" : message)
            : null;

        var (kind, text) = (int)status switch
        {
            401 => (AdoErrorKind.Unauthorized,
                IsCli ? AdoApiException.CliSignInNotAccepted : AdoApiException.TokenNotAccepted),
            403 => (AdoErrorKind.Forbidden,
                IsCli
                    ? "Azure DevOps refused access (HTTP 403). Your account lacks a permission."
                    : "Azure DevOps refused access (HTTP 403). The token may be missing a scope, or your account lacks a permission."),
            404 => (AdoErrorKind.NotFound,
                "Azure DevOps could not find it (HTTP 404). It may not exist, or your account cannot see it."),
            429 => (AdoErrorKind.RateLimited,
                "Azure DevOps is limiting requests right now. Wait a little and try again."),
            >= 500 => (AdoErrorKind.Server,
                $"Azure DevOps had a problem on its side (HTTP {(int)status}). Try again in a moment."),
            _ => (AdoErrorKind.Unexpected,
                $"Azure DevOps answered with HTTP {(int)status}."),
        };

        if (serverMessage is not null)
        {
            text += " Azure DevOps says: " + serverMessage;
        }

        return new AdoApiException(kind, text, status, requestPath, serverMessage, error?.TypeKey) { SignIn = SignIn };
    }

    private bool IsCli => SignIn == AdoSignIn.AzureCli;

    private static AdoErrorResponse? ReadError(HttpResponseMessage response, byte[] bytes)
    {
        if (bytes.Length == 0 || IsHtml(response, bytes))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(bytes, AdoJsonContext.Default.AdoErrorResponse);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A request that follows no redirect: one to the sign-in page says what following it would have shown.
    private AdoApiException Redirected(HttpResponseMessage response, string requestPath)
    {
        var to = response.Headers.Location is { } location ? location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?', '#')[0] : string.Empty;
        return to.Split('/').Contains("_signin", StringComparer.OrdinalIgnoreCase)
            ? SignInRequired(response.StatusCode, requestPath)
            : new AdoApiException(
                AdoErrorKind.Unexpected,
                $"Azure DevOps answered with a redirect (HTTP {(int)response.StatusCode}), which is not followed here.",
                response.StatusCode,
                requestPath)
            { IsRedirectNotFollowed = true };
    }

    private AdoApiException SignInRequired(HttpStatusCode status, string requestPath) =>
        new(
            AdoErrorKind.SignInRequired,
            IsCli
                ? "Azure DevOps asked to sign in again: it did not accept your Azure CLI sign-in."
                : "Azure DevOps asked to sign in again: the personal access token is missing or has expired.",
            status,
            requestPath)
        { SignIn = SignIn };

    // Azure DevOps answers an expired or missing token with its HTML sign-in page (often as HTTP 203,
    // sometimes as 200 after a redirect) where JSON was expected.
    private static bool IsHtml(HttpResponseMessage response, byte[] bytes)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var b in bytes)
        {
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF)
            {
                continue; // whitespace or a UTF-8 byte order mark
            }

            return b == (byte)'<';
        }

        return false;
    }

    private static bool IsThrottled(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests
        || (response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter is not null);

    private TimeSpan? RecordRateLimit(HttpResponseMessage response)
    {
        var now = _options.TimeProvider.GetUtcNow();
        TimeSpan? retryAfter = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date > now ? date - now : TimeSpan.Zero,
            _ => null,
        };

        var resource = Header(response, "X-RateLimit-Resource");
        var limit = Number(Header(response, "X-RateLimit-Limit"));
        var remaining = Number(Header(response, "X-RateLimit-Remaining"));
        var resetSeconds = Number(Header(response, "X-RateLimit-Reset"));
        // Azure DevOps holds a request back for up to 30 seconds; anything far above that is not read.
        TimeSpan? delay = Number(Header(response, "X-RateLimit-Delay")) is >= 0 and <= 3600 and var held ? TimeSpan.FromSeconds(held) : null;
        var saysUsage = retryAfter is not null || resource is not null || limit is not null || remaining is not null || resetSeconds is not null;
        if (!saysUsage && delay is null && response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        DateTimeOffset? reset = resetSeconds is { } seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        var status = new AdoRateLimitStatus(resource, limit, remaining, reset, retryAfter, now, delay);
        if (saysUsage)
        {
            Volatile.Write(ref _lastRateLimit, status);
        }

        try
        {
            _options.OnRateLimit?.Invoke(status, response.StatusCode);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failing observer never changes what the caller sees.
        }

        return retryAfter;

        static string? Header(HttpResponseMessage response, string name) =>
            response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

        static double? Number(string? text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private readonly record struct Response<T>(T? Value, string? ContinuationToken)
    {
        /// <summary>The answer's <c>ETag</c> as written, or null.</summary>
        public string? Version { get; init; }

        public bool IsCreated { get; init; }
    }
}
