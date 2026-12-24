using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The states that were changed in the invented organisation: a change is answered as Azure DevOps answers one, with the next
/// revision, and only when it tests the one there is; every later read of the work item has it. In memory, and gone with the app.
/// </summary>
internal sealed class InventedStates(Func<int, CancellationToken, Task<JsonObject?>> find)
{
    private const string State = "System.State";

    private readonly Lock _gate = new();
    private readonly Dictionary<int, (int Rev, string State)> _changed = [];

    /// <summary>A change of a work item.</summary>
    internal static bool IsChange(HttpRequestMessage request) =>
        request.Method == HttpMethod.Patch && request.RequestUri!.AbsolutePath.Contains("/_apis/wit/workitems/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes a change, or refuses it when the item has another revision by now.</summary>
    internal async Task<HttpResponseMessage> TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var id = int.Parse(request.RequestUri!.Segments[^1], System.Globalization.CultureInfo.InvariantCulture);
        var patch = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsArray();
        if (await find(id, cancellationToken) is not { } item)
        {
            return Answer(request, HttpStatusCode.NotFound, new JsonObject { ["message"] = "The work item does not exist, invented." });
        }

        lock (_gate)
        {
            Follow(item);
            if ((int)item["rev"]! != (int)patch[0]!["value"]!)
            {
                return Answer(request, HttpStatusCode.PreconditionFailed, new JsonObject { ["message"] = "The work item has been changed since, invented." });
            }

            _changed[id] = ((int)item["rev"]! + 1, (string)patch[1]!["value"]!);
            Follow(item);
        }

        return Answer(request, HttpStatusCode.OK, item);
    }

    /// <summary>The answer to a read of work items, with what was changed.</summary>
    internal async Task<HttpResponseMessage> WithChangedAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_changed.Count == 0)
            {
                return answer;
            }
        }

        if (!answer.IsSuccessStatusCode || !request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitemsbatch", StringComparison.OrdinalIgnoreCase))
        {
            return answer;
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
        lock (_gate)
        {
            foreach (var item in read["value"]!.AsArray().OfType<JsonObject>())
            {
                Follow(item);
            }
        }

        return Answer(request, HttpStatusCode.OK, read);
    }

    // Under _gate.
    private void Follow(JsonObject item)
    {
        if (_changed.TryGetValue((int)item["id"]!, out var now))
        {
            item["rev"] = now.Rev;
            if (item["fields"] is JsonObject fields && fields.ContainsKey(State))
            {
                fields[State] = now.State;
            }
        }
    }

    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status, JsonNode body) =>
        new(status) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
