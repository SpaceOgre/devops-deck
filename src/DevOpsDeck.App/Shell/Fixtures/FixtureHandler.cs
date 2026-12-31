using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// Answers Azure DevOps requests from the JSON files of a fixture folder, with no network. A request the
/// manifest does not map fails loudly: it is written to stderr and answered with HTTP 501 and a message naming
/// the request, which <c>AdoHttp</c> turns into an error the page shows. Requests are matched on method and
/// path; an entry with a <c>query</c> also needs those query parameters, an entry with a <c>body</c> needs each of those
/// texts in the request's body (ordinal; a dry run and the real run share a path), and the most specific entry wins (the
/// pull request search answers "created by me" and "needs my review" from one path). Writes (<c>PUT</c>,
/// <c>PATCH</c>) are answered like reads and recorded in <see cref="Requests"/>; nothing changes on later reads. A
/// <c>.png</c>, <c>.jpg</c> or <c>.gif</c> file is answered as its bytes with that image type (an attachment), a
/// <c>.txt</c> file as plain text (a job log), and a <c>.blob</c> file as its bytes with <c>application/octet-stream</c>
/// (a file's content at a commit, for the diff). An entry whose path ends in <c>*</c> answers any last segment that has no
/// entry of its own, an entry with <c>after</c> answers only once that many requests of its path were answered, one with
/// <c>echo</c> answers with the request's body, and <c>{fileName}</c> in the answer to a POST is the uploaded file's name. An entry
/// with a <c>host</c> answers requests to that host (the identity service, <c>vssps.dev.azure.com</c>, for profile
/// pictures), its path relative to <c>/{organisation name}/</c> there; a request to any host without such an entry is
/// unmapped like any other.
/// </summary>
public sealed class FixtureHandler : HttpMessageHandler
{
    private readonly string _folder;
    private readonly Uri _organization;
    private readonly string _organizationName;
    private readonly Dictionary<string, List<FixtureResponse>> _responses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private readonly List<string> _requests = [];
    private readonly Dictionary<string, int> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="folder">The fixture folder.</param>
    /// <param name="organizationBase">The organisation's base address; paths without a host are relative to it.</param>
    /// <param name="responses">The manifest's entries.</param>
    /// <param name="organizationName">
    /// The organisation's name, which paths on another host are relative to (<c>/{name}/</c>); the first segment of
    /// <paramref name="organizationBase"/>'s path when left out.
    /// </param>
    public FixtureHandler(string folder, Uri organizationBase, IEnumerable<FixtureResponse> responses, string? organizationName = null)
    {
        ArgumentNullException.ThrowIfNull(organizationBase);
        ArgumentNullException.ThrowIfNull(responses);
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        _organization = organizationBase;
        _organizationName = organizationName ?? organizationBase.AbsolutePath.Trim('/').Split('/')[0];
        foreach (var response in responses)
        {
            var key = Key(response.Method ?? "GET", response.Host, response.Path);
            if (!_responses.TryGetValue(key, out var list))
            {
                _responses[key] = list = [];
            }

            list.Add(response);
        }
    }

    private readonly List<string> _unmapped = [];

    private FixtureWiki Wiki => field ??= new FixtureWiki { Folder = _folder, Meanwhile = WikiChanges };

    /// <summary>Whether a wiki page is answered without its version, for tests.</summary>
    public bool HidesWikiVersions { get; set; }

    /// <summary>Saves of others in the wiki, each arriving right before one's own.</summary>
    public IReadOnlyList<FixtureWikiChange> WikiChanges { get; init; } = [];

    /// <summary>
    /// Whether an entry's <c>delay</c> is waited for (the app: a screenshot of a loading state). Tests turn it off
    /// (<c>DefaultFixtures</c>), so no test waits for a delayed answer, whichever item it selects.
    /// </summary>
    public bool HonoursDelays { get; set; } = true;

    /// <summary>Parts of an address whose requests are answered 403 (<see cref="FixtureManifest.Refused"/>).</summary>
    public IReadOnlyList<string> Refused { get; init; } = [];

    /// <summary>Whether a request signed in with the Azure CLI's token is answered 401.</summary>
    public Func<bool>? RefusesBearer { get; set; }

    /// <summary>The requests that had no fixture, for tests.</summary>
    public IReadOnlyCollection<string> Unmapped
    {
        get
        {
            lock (_gate)
            {
                return [.. _unmapped];
            }
        }
    }

    /// <summary>Every request answered or not, as <c>METHOD path?query</c>, for tests.</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    // {project}/_apis/build/builds/{id}/logs/1: the run's YAML.
    private static bool IsRunYaml(string path) =>
        path.EndsWith("/logs/1", StringComparison.Ordinal) && path.Contains("/_apis/build/builds/", StringComparison.Ordinal);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var uri = request.RequestUri!;
        var host = IsOrganizationHost(uri) ? null : uri.IdnHost.ToLowerInvariant();
        var path = Relative(uri, host);
        var shown = host is null ? path : $"{host}/{path}";
        var key = Key(request.Method.Method, host, path);
        var query = Query(uri);
        lock (_gate)
        {
            _requests.Add($"{request.Method.Method} {shown}{uri.Query}");
        }

        if (request.Headers.Authorization is { Scheme: "Bearer" } && RefusesBearer?.Invoke() == true)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (Refused.Any(part => path.Contains(part, StringComparison.OrdinalIgnoreCase)))
        {
            return Json(HttpStatusCode.Forbidden, """{ "message": "You do not have permission to view this.", "typeKey": "FixtureRefused" }""");
        }

        if (request.Method == HttpMethod.Get && path.Contains("/_apis/git/", StringComparison.OrdinalIgnoreCase))
        {
            if (Wiki.Uploaded(query) is { } uploaded)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(uploaded) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } } };
            }

            if (Wiki.LastChange(query) is { } change)
            {
                return Json(HttpStatusCode.OK, change);
            }
        }

        // An entry of the set answers a write to the wiki before the wiki itself does (one that is refused).
        if (request.Method == HttpMethod.Put && (Candidates(key) is not { } writes || Best(writes, query, string.Empty, before: 0) is null))
        {
            var page = Candidates(Key("GET", host, path)) is { } reads && Best(reads, query, string.Empty, before: 0) is { Status: null } read
                ? await File.ReadAllTextAsync(Path.Combine(_folder, read.File), cancellationToken)
                : null;
            var sent = request.Content is { } sending ? await sending.ReadAsStringAsync(cancellationToken) : string.Empty;
            var version = request.Headers.TryGetValues("If-Match", out var named) ? string.Join(',', named) : null;
            if (Wiki.Write(path, query, version, sent, page) is { } saved)
            {
                return saved;
            }
        }

        // An upload to a name of its own (a pull request's attachment) is answered by the entry whose last segment is "*".
        if (!_responses.ContainsKey(key))
        {
            key = Key(request.Method.Method, host, $"{path[..(path.LastIndexOf('/') + 1)]}*");
        }

        var body = Candidates(key) is { } list && list.Any(c => c.Echo || c.Body is { Count: > 0 }) && request.Content is { } content
            ? await content.ReadAsStringAsync(cancellationToken)
            : string.Empty;
        int before;
        lock (_gate)
        {
            before = _asked.GetValueOrDefault(key);
            _asked[key] = before + 1;
        }

        var response = _responses.TryGetValue(key, out var found) ? Best(found, query, body, before) : null;
        if (response is null && request.Method == HttpMethod.Get && IsRunYaml(path))
        {
            // A run without its YAML, as for a log that is not there: not a fixture that is missing.
            return Json(HttpStatusCode.NotFound, """{ "message": "The log was not found.", "typeKey": "FixtureNoRunYaml" }""");
        }

        if (response is null)
        {
            var message = $"Fixture mode: no fixture for {request.Method.Method} {shown} in {Path.Combine(_folder, FixtureManifest.FileName)}.";
            lock (_gate)
            {
                _unmapped.Add($"{request.Method.Method} {shown}");
            }

            Console.Error.WriteLine(message);
            return Json(HttpStatusCode.NotImplemented, $$"""{ "message": "{{JsonEncodedText.Encode(message)}}", "typeKey": "FixtureMissing" }""");
        }

        if (HonoursDelays && response.Delay is > 0 and var delay)
        {
            await Task.Delay(delay, cancellationToken);
        }

        var answer = await AnswerAsync(request, response, path, query, body, cancellationToken);
        foreach (var (name, value) in response.Headers ?? new Dictionary<string, string>())
        {
            answer.Headers.Add(name, value);
        }

        return answer;
    }

    // What the entry answers with, from its file or the request.
    private async Task<HttpResponseMessage> AnswerAsync(
        HttpRequestMessage request, FixtureResponse response, string path, Dictionary<string, string> query, string body, CancellationToken cancellationToken)
    {
        if (response.Echo)
        {
            return Json((HttpStatusCode)(response.Status ?? 200), body);
        }

        var file = Path.Combine(_folder, response.File);
        if (ImageType(file) is { } imageType)
        {
            // An attachment (an image a description shows): its bytes, as Azure DevOps serves a file.
            var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
            return new HttpResponseMessage((HttpStatusCode)(response.Status ?? 200))
            {
                Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(imageType) } },
            };
        }

        if (string.Equals(Path.GetExtension(file), ".blob", StringComparison.OrdinalIgnoreCase))
        {
            // A file's content (Blobs - Get, Items - Get with download): its bytes exactly as written, whatever they are.
            var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
            return new HttpResponseMessage((HttpStatusCode)(response.Status ?? 200))
            {
                Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } },
            };
        }

        var text = await File.ReadAllTextAsync(file, cancellationToken);
        if (request.Method == HttpMethod.Get && FixtureWiki.IsPages(path))
        {
            var page = Wiki.Read(path, query, (HttpStatusCode)(response.Status ?? 200), text);
            if (HidesWikiVersions)
            {
                page.Headers.Remove("ETag");
            }

            return page;
        }

        if (Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase))
        {
            // A job log: plain text, as Builds - Get Build Log answers with Accept: text/plain.
            return new HttpResponseMessage((HttpStatusCode)(response.Status ?? 200))
            {
                Content = new StringContent(text, Encoding.UTF8, "text/plain"),
            };
        }

        // What was uploaded is answered by its own name.
        var name = Uri.EscapeDataString(query.GetValueOrDefault("fileName") ?? path[(path.LastIndexOf('/') + 1)..]);
        return Json((HttpStatusCode)(response.Status ?? 200), request.Method == HttpMethod.Post ? text.Replace("{fileName}", name, StringComparison.Ordinal) : text);
    }

    private List<FixtureResponse>? Candidates(string key) => _responses.TryGetValue(key, out var list) ? list : null;

    // The entry whose query parameters are all in the request and whose body texts are all in its body, the one with the
    // most of them; an entry without a query or body matches any request.
    private static FixtureResponse? Best(List<FixtureResponse> candidates, Dictionary<string, string> query, string body, int before)
    {
        FixtureResponse? best = null;
        var bestScore = -1;
        foreach (var candidate in candidates)
        {
            var wanted = Parse(candidate.Query);
            var texts = candidate.Body ?? [];
            if (before >= (candidate.After ?? 0)
                && wanted.All(p => query.TryGetValue(p.Key, out var value) && string.Equals(value, p.Value, StringComparison.OrdinalIgnoreCase))
                && texts.All(t => body.Contains(t, StringComparison.Ordinal))
                && Score(candidate) > bestScore)
            {
                best = candidate;
                bestScore = Score(candidate);
            }
        }

        return best;

        static int Score(FixtureResponse entry) => Parse(entry.Query).Count + (entry.Body?.Count ?? 0) + (entry.After is null ? 0 : 1);
    }

    private static Dictionary<string, string> Query(Uri uri) => Parse(uri.Query.TrimStart('?'));

    private static Dictionary<string, string> Parse(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in (query ?? string.Empty).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var name = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
            var value = equals < 0 ? string.Empty : Uri.UnescapeDataString(pair[(equals + 1)..]);
            result[name] = value;
        }

        return result;
    }

    private static string? ImageType(string file) => Path.GetExtension(file).ToUpperInvariant() switch
    {
        ".PNG" => "image/png",
        ".JPG" or ".JPEG" => "image/jpeg",
        ".GIF" => "image/gif",
        _ => null,
    };

    internal static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string Key(string method, string? host, string path) =>
        $"{method.ToUpperInvariant()} {host?.ToLowerInvariant()}|{path.Trim('/')}";

    private bool IsOrganizationHost(Uri uri) => string.Equals(uri.IdnHost, _organization.IdnHost, StringComparison.OrdinalIgnoreCase);

    // On the organisation's host, relative to its base path; on another host, relative to "/{organisation name}/".
    private string Relative(Uri uri, string? host)
    {
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var basePath = host is null ? Uri.UnescapeDataString(_organization.AbsolutePath) : $"/{_organizationName}/";
        return path.StartsWith(basePath, StringComparison.OrdinalIgnoreCase) ? path[basePath.Length..] : path.TrimStart('/');
    }
}
