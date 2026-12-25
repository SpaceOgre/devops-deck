using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>The images that were sent to the invented organisation: a comment that names one shows it.</summary>
internal sealed class InventedImages
{
    private readonly ConcurrentDictionary<string, byte[]> _sent = [];

    /// <summary>An image for a text of a work item or of a pull request.</summary>
    internal static bool IsNew(HttpRequestMessage request) => request.Method == HttpMethod.Post
        && (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/attachments", StringComparison.Ordinal) || IsOnPullRequest(request));

    /// <summary>One of a pull request, whose name is the end of its address.</summary>
    internal static bool IsOnPullRequest(HttpRequestMessage request) => request.RequestUri!.Segments is [.., "pullRequests/", _, "attachments/", _];

    /// <summary>The answer to one of a pull request: where it is now.</summary>
    internal static HttpResponseMessage Answer(HttpRequestMessage request) => new(HttpStatusCode.Created)
    {
        RequestMessage = request,
        Content = new StringContent(new JsonObject { ["id"] = 1, ["url"] = request.RequestUri!.GetLeftPart(UriPartial.Path) }.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    /// <summary>Notes an image that was taken.</summary>
    internal async Task TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _sent[NameIn(request)] = await request.Content!.ReadAsByteArrayAsync(cancellationToken);

    /// <summary>The answer to a read of one that was sent, or null.</summary>
    internal HttpResponseMessage? Find(HttpRequestMessage request) =>
        request.Method == HttpMethod.Get && (request.RequestUri!.AbsolutePath.Contains("/_apis/wit/attachments/", StringComparison.Ordinal) || IsOnPullRequest(request)) && _sent.TryGetValue(NameIn(request), out var content)
            ? new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(content) }
            : null;

    private static string NameIn(HttpRequestMessage request) => IsOnPullRequest(request) ? request.RequestUri!.Segments[^1]
        : request.RequestUri!.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("fileName=", StringComparison.Ordinal)) ?? string.Empty;
}
