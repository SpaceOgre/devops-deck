using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The comments that were sent to the invented organisation: each is answered as Azure DevOps answers one, and is there when the
/// comments are read again. In memory, and gone with the app.
/// </summary>
internal sealed class InventedComments(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<JsonObject>> _sent = new(StringComparer.OrdinalIgnoreCase);
    private int _number = 9000;

    /// <summary>A comment on a work item, or a new thread of a pull request.</summary>
    internal static bool IsNew(HttpRequestMessage request) => request.Method == HttpMethod.Post && (IsDiscussion(request) || IsThreads(request));

    /// <summary>Takes a new comment.</summary>
    internal async Task<HttpResponseMessage> TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        JsonObject added;
        lock (_gate)
        {
            added = IsDiscussion(request) ? Comment(++_number, (string)body["text"]!) : Thread(++_number, (string)body["comments"]![0]!["content"]!);
            if (!_sent.TryGetValue(request.RequestUri!.AbsolutePath, out var list))
            {
                _sent[request.RequestUri.AbsolutePath] = list = [];
            }

            list.Add(added);
        }

        return Json(request, added);
    }

    /// <summary>The answer to a read of comments, with those that were sent.</summary>
    internal async Task<HttpResponseMessage> WithSentAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        List<JsonObject> sent;
        lock (_gate)
        {
            if (request.Method != HttpMethod.Get || !answer.IsSuccessStatusCode || !_sent.TryGetValue(request.RequestUri!.AbsolutePath, out var list))
            {
                return answer;
            }

            sent = [.. list.Select(c => (JsonObject)c.DeepClone())];
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
        var all = read[IsDiscussion(request) ? "comments" : "value"]!.AsArray();
        foreach (var one in sent)
        {
            // The newest first, as it is asked for.
            all.Insert(0, one);
        }

        read["count"] = all.Count;
        if (read["totalCount"] is { } total)
        {
            read["totalCount"] = (int)total + sent.Count;
        }

        return Json(request, read);
    }

    private static bool IsDiscussion(HttpRequestMessage request) =>
        request.RequestUri!.AbsolutePath is var path && path.Contains("/_apis/wit/workItems/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/comments", StringComparison.OrdinalIgnoreCase);

    private static bool IsThreads(HttpRequestMessage request) => request.RequestUri!.AbsolutePath.EndsWith("/threads", StringComparison.OrdinalIgnoreCase);

    private static HttpResponseMessage Json(HttpRequestMessage request, JsonNode body) =>
        new(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    // The person the invented token belongs to.
    private static JsonObject Me() => new()
    {
        ["displayName"] = "Alex Example",
        ["id"] = "5a3c1e00-0000-4000-8000-000000000001",
        ["descriptor"] = "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAx",
        ["uniqueName"] = "alex.example@example.test",
    };

    private string Now() => time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private JsonObject Comment(int id, string text) => new()
    {
        ["commentId"] = id,
        ["id"] = id,
        ["version"] = 1,
        ["text"] = text,
        ["createdBy"] = Me(),
        ["createdDate"] = Now(),
        ["modifiedDate"] = Now(),
        ["isDeleted"] = false,
        ["format"] = "markdown",
    };

    private JsonObject Thread(int id, string text) => new()
    {
        ["id"] = id,
        ["isDeleted"] = false,
        ["status"] = "active",
        ["publishedDate"] = Now(),
        ["lastUpdatedDate"] = Now(),
        ["comments"] = new JsonArray(new JsonObject
        {
            ["id"] = 1,
            ["parentCommentId"] = 0,
            ["commentType"] = "text",
            ["author"] = Me(),
            ["content"] = text,
            ["publishedDate"] = Now(),
            ["isDeleted"] = false,
        }),
    };
}
