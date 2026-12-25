using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The states and long texts that were changed in the invented organisation: a change is answered as Azure DevOps answers one, with the next
/// revision, and only when it tests the one there is; every later read of the work item has it. In memory, and gone with the app.
/// </summary>
internal sealed class InventedWorkItems(Func<int, CancellationToken, Task<JsonObject?>> find)
{
    private const string FieldPath = "/fields/";
    private const string ChangedBy = "System.ChangedBy";

    private readonly Lock _gate = new();

    // By work item: its revision, and the fields that have another value than in the folder.
    private readonly Dictionary<int, (int Rev, Dictionary<string, JsonNode> Fields)> _changed = [];
    private readonly HashSet<string> _overtaken = [];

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

            Change(item, ((string)patch[1]!["path"]!)[FieldPath.Length..], patch[1]!["value"]!, new JsonObject { ["displayName"] = "Alex Example", ["id"] = "5a3c1e00-0000-4000-8000-000000000001" });
        }

        return Answer(request, HttpStatusCode.OK, item);
    }

    /// <summary>Somebody changes the text right before the first change of it arrives.</summary>
    internal async Task OvertakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!IsChange(request))
        {
            return;
        }

        var id = int.Parse(request.RequestUri!.Segments[^1], System.Globalization.CultureInfo.InvariantCulture);
        var path = (string)JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))![1]!["path"]!;
        if (path == $"{FieldPath}System.State" || await find(id, cancellationToken) is not { } item)
        {
            return;
        }

        lock (_gate)
        {
            if (_overtaken.Add($"{id}{path}"))
            {
                Follow(item);
                var field = path[FieldPath.Length..];
                Change(item, field, $"{(string)item["fields"]![field]!}\n\nRounding is settled: **two decimals**, also for JPY.",
                    new JsonObject { ["displayName"] = "Noor Sample", ["id"] = "5a3c1e00-0000-4000-8000-000000000011" });
            }
        }
    }

    // Under _gate.
    private void Change(JsonObject item, string field, JsonNode value, JsonObject by)
    {
        var fields = _changed.TryGetValue((int)item["id"]!, out var before) ? before.Fields : [];
        (fields[field], fields[ChangedBy]) = (value.DeepClone(), by);
        _changed[(int)item["id"]!] = ((int)item["rev"]! + 1, fields);
        Follow(item);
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
            foreach (var (name, value) in now.Fields)
            {
                if (item["fields"] is JsonObject fields && fields.ContainsKey(name))
                {
                    fields[name] = value.DeepClone();
                }
            }
        }
    }

    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status, JsonNode body) =>
        new(status) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
