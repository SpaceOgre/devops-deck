using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The comments that were sent to the invented organisation, the texts that comments were changed to, the likes and the reactions: each is answered as Azure
/// DevOps answers one, and is there when the comments are read again. In memory, and gone with the app.
/// </summary>
internal sealed class InventedComments(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<JsonObject>> _sent = new(StringComparer.OrdinalIgnoreCase);

    // By the address of the comment, a sent one's too.
    private readonly Dictionary<string, string> _texts = new(StringComparer.OrdinalIgnoreCase);
    // Whether the invented person likes a comment, by its address: only those that were liked or not liked here.
    private readonly Dictionary<string, bool> _likes = new(StringComparer.OrdinalIgnoreCase);
    // Which reactions the invented person gave or took back here, by the address of the comment.
    private readonly Dictionary<string, Dictionary<string, bool>> _reactions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _overtaken = new(StringComparer.OrdinalIgnoreCase);
    private int _number = 9000;

    /// <summary>A comment on a work item, or a new thread of a pull request.</summary>
    internal static bool IsNew(HttpRequestMessage request) => request.Method == HttpMethod.Post && (IsDiscussion(request) || IsThreads(request));

    /// <summary>Another text for one comment.</summary>
    internal static bool IsChange(HttpRequestMessage request) => request.Method == HttpMethod.Patch && IsOne(request);

    /// <summary>A like of a comment, or the end of one.</summary>
    internal static bool IsLike(HttpRequestMessage request) =>
        (request.Method == HttpMethod.Post || request.Method == HttpMethod.Delete) && request.RequestUri!.AbsolutePath.EndsWith("/likes", StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes a like, or takes it back: Azure DevOps answers with nothing.</summary>
    internal HttpResponseMessage TakeLike(HttpRequestMessage request)
    {
        lock (_gate)
        {
            _likes[request.RequestUri!.AbsolutePath[..^"/likes".Length]] = request.Method == HttpMethod.Post;
        }

        return new(HttpStatusCode.OK) { RequestMessage = request };
    }

    /// <summary>A reaction to a comment on a work item, or the end of one.</summary>
    internal static bool IsReaction(HttpRequestMessage request) =>
        (request.Method == HttpMethod.Put || request.Method == HttpMethod.Delete) && request.RequestUri!.Segments is [.., "reactions/", _];

    /// <summary>Takes a reaction, or takes it back.</summary>
    internal HttpResponseMessage TakeReaction(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        var comment = path[..path.LastIndexOf("/reactions/", StringComparison.OrdinalIgnoreCase)];
        lock (_gate)
        {
            if (!_reactions.TryGetValue(comment, out var mine))
            {
                _reactions[comment] = mine = new(StringComparer.Ordinal);
            }

            mine[request.RequestUri.Segments[^1]] = request.Method == HttpMethod.Put;
        }

        return new(HttpStatusCode.OK) { RequestMessage = request };
    }

    /// <summary>Takes another text for a comment.</summary>
    internal async Task<HttpResponseMessage> ChangeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        var id = int.Parse(request.RequestUri!.Segments[^1], CultureInfo.InvariantCulture);
        var text = (string)(body["text"] ?? body["content"])!;
        lock (_gate)
        {
            _texts[request.RequestUri.AbsolutePath] = text;
        }

        return Json(request, body["text"] is null ? Reply(id, text) : Comment(id, text));
    }

    /// <summary>Somebody changes the comment between the first read of it and the next, once.</summary>
    internal async Task OvertakeAsync(HttpRequestMessage request, Func<HttpRequestMessage, Task<HttpResponseMessage>> read, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method != HttpMethod.Get || !IsOne(request))
        {
            return;
        }

        lock (_gate)
        {
            if (_asked.Add(path) || !_overtaken.Add(path))
            {
                return;
            }
        }

        using var again = new HttpRequestMessage(HttpMethod.Get, request.RequestUri);
        using var answer = await read(again);
        var now = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
        lock (_gate)
        {
            _texts[path] = $"{(string)(now["text"] ?? now["content"])!}\n\nRounding is settled: **two decimals**, also for JPY.";
        }
    }

    /// <summary>One comment that was sent, or null: the others have an answer in the folder.</summary>
    internal HttpResponseMessage? Find(HttpRequestMessage request)
    {
        if (request.Method != HttpMethod.Get || !IsOne(request))
        {
            return null;
        }

        var path = request.RequestUri!.AbsolutePath;
        var parts = path.Split('/');
        lock (_gate)
        {
            // ".../comments/9001", or ".../threads/9001/comments/1".
            var isReply = path.Contains("/threads/", StringComparison.OrdinalIgnoreCase);
            var list = string.Join('/', parts[..^(isReply ? 3 : 1)]);
            var id = int.Parse(isReply ? parts[^3] : parts[^1], CultureInfo.InvariantCulture);
            if (!_sent.TryGetValue(list, out var sent) || sent.Find(c => (int)c["id"]! == id)?.DeepClone() is not JsonObject one)
            {
                return null;
            }

            var comment = isReply ? one["comments"]![0]!.DeepClone().AsObject() : one;
            Follow(comment, path);
            return Json(request, comment);
        }
    }

    // Under _gate.
    private void Follow(JsonObject comment, string path)
    {
        if (_texts.TryGetValue(path, out var text))
        {
            comment[comment.ContainsKey("content") ? "content" : "text"] = text;
        }

        if (_reactions.TryGetValue(path, out var reactions))
        {
            React(comment, reactions);
        }

        if (!_likes.TryGetValue(path, out var likes))
        {
            return;
        }

        var me = Me();
        var id = (string)me["id"]!;
        var all = comment["usersLiked"]?.AsArray() ?? [];
        var others = all.Where(p => !string.Equals((string?)p?["id"], id, StringComparison.OrdinalIgnoreCase)).Select(p => p!.DeepClone()).ToList();
        if (likes)
        {
            others.Add(me);
        }

        comment["usersLiked"] = new JsonArray([.. others]);
    }

    private static void React(JsonObject comment, Dictionary<string, bool> mine)
    {
        var all = (comment["reactions"]?.DeepClone().AsArray()) ?? [];
        foreach (var (type, given) in mine)
        {
            var one = all.OfType<JsonObject>().FirstOrDefault(r => (string?)r["type"] == type);
            if (given == ((bool?)one?["isCurrentUserEngaged"] ?? false))
            {
                continue;
            }

            if (one is null)
            {
                all.Add((JsonNode)new JsonObject { ["type"] = type, ["count"] = 1, ["isCurrentUserEngaged"] = true });
                continue;
            }

            one["count"] = (int)one["count"]! + (given ? 1 : -1);
            one["isCurrentUserEngaged"] = given;
        }

        comment["reactions"] = all;
    }

    // Under _gate.
    private void FollowAll(JsonNode read, string path)
    {
        foreach (var one in (read["comments"] ?? read["value"])!.AsArray().OfType<JsonObject>())
        {
            var at = $"{path}/{(int)(one["id"] ?? one["commentId"])!}";
            if (one["comments"] is JsonArray replies)
            {
                foreach (var reply in replies.OfType<JsonObject>())
                {
                    Follow(reply, $"{at}/comments/{(int)reply["id"]!}");
                }
            }
            else
            {
                Follow(one, at);
            }
        }
    }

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

    /// <summary>The answer to a read of comments, with those that were sent, and as they were changed.</summary>
    internal async Task<HttpResponseMessage> WithSentAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var isList = IsDiscussion(request) || IsThreads(request);
        List<JsonObject> sent;
        lock (_gate)
        {
            if (request.Method != HttpMethod.Get || !answer.IsSuccessStatusCode || !(isList ? _sent.ContainsKey(path) || _texts.Count > 0 || _likes.Count > 0 || _reactions.Count > 0 : _texts.ContainsKey(path)))
            {
                return answer;
            }

            sent = [.. _sent.GetValueOrDefault(path, []).Select(c => (JsonObject)c.DeepClone())];
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
        if (!isList)
        {
            lock (_gate)
            {
                Follow(read.AsObject(), path);
            }

            return Json(request, read);
        }

        var all = read[IsDiscussion(request) ? "comments" : "value"]!.AsArray();
        foreach (var one in sent)
        {
            // The newest first, as it is asked for.
            all.Insert(0, one);
        }

        lock (_gate)
        {
            FollowAll(read, path);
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

    private static bool IsOne(HttpRequestMessage request) =>
        request.RequestUri!.Segments is [.., "comments/", var last] && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out _);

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
        ["comments"] = new JsonArray(Reply(1, text)),
    };

    private JsonObject Reply(int id, string text) => new()
    {
        ["id"] = id,
        ["parentCommentId"] = 0,
        ["commentType"] = "text",
        ["author"] = Me(),
        ["content"] = text,
        ["publishedDate"] = Now(),
        ["isDeleted"] = false,
    };
}
