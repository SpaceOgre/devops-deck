using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The approvals that were answered in the invented organisation: an answer is taken as Azure DevOps takes one, once, and every
/// later read of the approval, of the list of those that wait, of its run and of its stages has it. In memory, and gone with the app.
/// </summary>
/// <param name="find">An approval as the fixtures have it, or null.</param>
/// <param name="time">The clock.</param>
internal sealed class InventedApprovals(Func<Guid, CancellationToken, Task<JsonObject?>> find, TimeProvider time)
{
    private const string Approvals = "/_apis/pipelines/approvals";

    // Whom the invented token belongs to.
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Answer> _answers = [];

    /// <summary>An answer to approvals.</summary>
    internal static bool IsAnswer(HttpRequestMessage request) =>
        request.Method == HttpMethod.Patch && request.RequestUri!.AbsolutePath.EndsWith(Approvals, StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes an answer, or refuses it when the approval does not wait for it any more.</summary>
    internal async Task<HttpResponseMessage> TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var update = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))![0]!;
        var id = Guid.Parse((string)update["approvalId"]!);
        if (await find(id, cancellationToken) is not { } approval)
        {
            return Json(request, HttpStatusCode.NotFound, new JsonObject { ["message"] = "The approval does not exist, invented." });
        }

        lock (_gate)
        {
            Follow(approval);
            if ((string?)approval["status"] != "pending" || _answers.ContainsKey(id))
            {
                return Json(request, HttpStatusCode.BadRequest, new JsonObject { ["message"] = "The approval is already completed, invented." });
            }

            var status = (string)update["status"]!;
            var approved = approval["steps"]!.AsArray().Count(s => (string?)s!["status"] == "approved") + (status == "approved" ? 1 : 0);
            var needed = (int)approval["minRequiredApprovers"]! is > 0 and var some ? some : approval["steps"]!.AsArray().Count;
            _answers[id] = new Answer(
                status, (string?)update["comment"], status == "rejected" ? status : approved >= needed ? "approved" : "pending", (int)approval["pipeline"]!["owner"]!["id"]!, time.GetUtcNow());
            Follow(approval);
        }

        return Json(request, HttpStatusCode.OK, new JsonObject { ["count"] = 1, ["value"] = new JsonArray(approval) });
    }

    /// <summary>The answer to a read, with what was answered since the app started.</summary>
    internal async Task<HttpResponseMessage> WithAnswersAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        lock (_gate)
        {
            if (_answers.Count == 0 || !answer.IsSuccessStatusCode || request.Method != HttpMethod.Get
                || !path.Contains(Approvals, StringComparison.OrdinalIgnoreCase) && !path.Contains("/_apis/build/builds", StringComparison.OrdinalIgnoreCase)
                || answer.Content.Headers.ContentType?.MediaType != "application/json")
            {
                return answer;
            }
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        lock (_gate)
        {
            if (read["records"] is JsonArray records)
            {
                Follow(records);
            }
            else if (path.Contains(Approvals, StringComparison.OrdinalIgnoreCase))
            {
                if (read["value"] is JsonArray waiting)
                {
                    waiting.OfType<JsonObject>().ToList().ForEach(Follow);
                    foreach (var over in waiting.Where(a => (string?)a!["status"] != "pending").ToList())
                    {
                        waiting.Remove(over);
                    }

                    read["count"] = waiting.Count;
                }
                else
                {
                    Follow(read.AsObject());
                }
            }
            else if (read["value"] is JsonArray builds)
            {
                foreach (var build in builds.OfType<JsonObject>())
                {
                    if (_answers.Values.FirstOrDefault(a => a.Overall == "rejected" && a.Run == (int?)build["id"]) is { } rejected)
                    {
                        (build["status"], build["result"], build["finishTime"]) = ("completed", "failed", Text(rejected.At));
                    }
                }
            }
        }

        return Json(request, HttpStatusCode.OK, read);
    }

    // Under _gate.
    private void Follow(JsonObject approval)
    {
        if (!Guid.TryParse((string?)approval["id"], out var id) || !_answers.TryGetValue(id, out var mine))
        {
            return;
        }

        var steps = approval["steps"]!.AsArray().OfType<JsonObject>().ToList();
        var step = steps.FirstOrDefault(s => (string?)s["assignedApprover"]!["id"] == Me) ?? steps.First(s => (string?)s["status"] == "pending");
        step["status"] = mine.Status;
        step["comment"] = mine.Comment;
        step["actualApprover"] = new JsonObject { ["id"] = Me, ["displayName"] = "Alex Example", ["uniqueName"] = "alex.example@example.test" };
        step["lastModifiedOn"] = Text(mine.At);
        step["permissions"] = "view";
        approval["status"] = mine.Overall;
        approval["lastModifiedOn"] = Text(mine.At);
    }

    // Under _gate. The stage starts once the approval is given; rejected, it fails and nothing after it runs.
    private void Follow(JsonArray records)
    {
        var all = records.OfType<JsonObject>().ToList();
        foreach (var (id, mine) in _answers.Where(a => a.Value.Overall != "pending"))
        {
            if (all.Find(r => Is(r, "id", id.ToString("D"))) is not { } approval || all.Find(r => Is(r, "id", (string?)approval["parentId"])) is not { } checkpoint
                || all.Find(r => Is(r, "id", (string?)checkpoint["parentId"])) is not { } stage)
            {
                continue;
            }

            var isApproved = mine.Overall == "approved";
            foreach (var check in new[] { approval, checkpoint })
            {
                (check["state"], check["result"], check["finishTime"]) = ("completed", isApproved ? "succeeded" : "failed", Text(mine.At));
            }

            if (isApproved)
            {
                (stage["state"], stage["startTime"]) = ("inProgress", Text(mine.At));
                continue;
            }

            (stage["state"], stage["result"], stage["finishTime"]) = ("completed", "failed", Text(mine.At));
            foreach (var later in all.Where(r => Is(r, "type", "Stage") && (int?)r["order"] > (int?)stage["order"]))
            {
                (later["state"], later["result"]) = ("completed", "skipped");
            }
        }
    }

    private static bool Is(JsonObject record, string property, string? value) => value is not null && string.Equals((string?)record[property], value, StringComparison.OrdinalIgnoreCase);

    private static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(HttpRequestMessage request, HttpStatusCode status, JsonNode body) =>
        new(status) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed record Answer(string Status, string? Comment, string Overall, int Run, DateTimeOffset At);
}
