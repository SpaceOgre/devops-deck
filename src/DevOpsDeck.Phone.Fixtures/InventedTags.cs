using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The tags that were created in the invented organisation: every later read of the repository's tags has them, and one that is there
/// already is refused with a 200, as Azure DevOps does. In memory, and gone with the app.
/// </summary>
internal sealed class InventedTags
{
    private const string Prefix = "refs/tags/";

    private readonly Lock _gate = new();
    private readonly List<(string Path, string Name, string Commit)> _made = [];

    /// <summary>A new ref.</summary>
    internal static bool IsNew(HttpRequestMessage request) =>
        request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath is var path && path.Contains("/_apis/git/repositories/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/refs", StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes it.</summary>
    internal async Task<HttpResponseMessage> TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var update = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))![0]!;
        var (name, commit) = ((string)update["name"]!, (string)update["newObjectId"]!);
        lock (_gate)
        {
            var isThere = _made.Any(m => m.Name == name && m.Path == request.RequestUri!.AbsolutePath);
            if (!isThere)
            {
                _made.Add((request.RequestUri!.AbsolutePath, name, commit));
            }

            return Json(request, new JsonObject
            {
                ["count"] = 1,
                ["value"] = new JsonArray(new JsonObject
                {
                    ["name"] = name,
                    ["oldObjectId"] = new string('0', 40),
                    ["newObjectId"] = commit,
                    ["success"] = !isThere,
                    ["updateStatus"] = isThere ? "staleOldObjectId" : "succeeded",
                }),
            });
        }
    }

    /// <summary>The answer to a read of a repository's tags, with those that were created since the app started.</summary>
    internal async Task<HttpResponseMessage> WithMadeAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        // "filter=tags/v2" is every tag that begins so.
        var query = Uri.UnescapeDataString(request.RequestUri!.Query);
        const string Filter = "filter=tags/";
        var at = query.IndexOf(Filter, StringComparison.Ordinal);
        if (request.Method != HttpMethod.Get || !answer.IsSuccessStatusCode || at < 0)
        {
            return answer;
        }

        var begins = Prefix + query[(at + Filter.Length)..].Split('&')[0];
        List<(string Path, string Name, string Commit)> made;
        lock (_gate)
        {
            made = [.. _made.Where(m => m.Path == request.RequestUri.AbsolutePath && m.Name.StartsWith(begins, StringComparison.Ordinal))];
        }

        if (made.Count == 0)
        {
            return answer;
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
        var all = read["value"]!.AsArray();
        made.ForEach(m => all.Add((JsonNode)new JsonObject { ["name"] = m.Name, ["objectId"] = m.Commit }));
        read["count"] = all.Count;
        return Json(request, read.AsObject());
    }

    private static HttpResponseMessage Json(HttpRequestMessage request, JsonObject body) =>
        new(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
