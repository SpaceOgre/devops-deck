using System.Collections.Concurrent;
using System.Net;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>The images that were sent to the invented organisation: a comment that names one shows it.</summary>
internal sealed class InventedImages
{
    private readonly ConcurrentDictionary<string, byte[]> _sent = [];

    /// <summary>An image for a comment on a work item.</summary>
    internal static bool IsNew(HttpRequestMessage request) => request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/attachments", StringComparison.Ordinal);

    /// <summary>Notes an image that was taken.</summary>
    internal async Task TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _sent[NameIn(request)] = await request.Content!.ReadAsByteArrayAsync(cancellationToken);

    /// <summary>The answer to a read of one that was sent, or null.</summary>
    internal HttpResponseMessage? Find(HttpRequestMessage request) =>
        request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.Contains("/_apis/wit/attachments/", StringComparison.Ordinal) && _sent.TryGetValue(NameIn(request), out var content)
            ? new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(content) }
            : null;

    private static string NameIn(HttpRequestMessage request) =>
        request.RequestUri!.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("fileName=", StringComparison.Ordinal)) ?? string.Empty;
}
