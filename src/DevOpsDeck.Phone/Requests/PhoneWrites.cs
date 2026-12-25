using System.Text.Json;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.Phone.Requests;

/// <summary>One write the phone app can send.</summary>
/// <param name="Request">The client method that sends it, its method and its path. Where that begins with a name, it is the connected project's.</param>
/// <param name="Query">The whole query, without its question mark: nothing in it is variable.</param>
/// <param name="MediaType">What its body says it is.</param>
/// <param name="IsBody">Whether a body says this and nothing more.</param>
public sealed record PhoneWrite(PhoneRequest Request, string Query, string MediaType, Func<JsonElement, bool> IsBody);

/// <summary>
/// Every write the phone app can send, apart from the reads (<see cref="PhoneRequests"/>). A line here lets nothing out by
/// itself: <see cref="RequestGuard"/> sends a write only when it is one of these and <see cref="Writing.SendStep"/> has just
/// allowed exactly that request (<see cref="WritePermit"/>).
/// </summary>
public static class PhoneWrites
{
    public static IReadOnlyList<PhoneWrite> All { get; } =
    [
        new(new("WorkItemsClient.AddCommentAsync", "POST", "{name}/_apis/wit/workItems/{n}/comments", "a comment on a work item"),
            "format=markdown&api-version=7.2-preview.4", "application/json", IsWorkItemComment),
        new(new("GitClient.CreateThreadAsync", "POST", "{name}/_apis/git/repositories/{id}/pullRequests/{n}/threads", "a comment on a pull request itself"),
            "api-version=7.1", "application/json", IsPullRequestComment),

        // No project is in its address: the client reads which one the work item is in, and sends nothing to another's.
        new(new("WorkItemsClient.UpdateAsync", "PATCH", "_apis/wit/workitems/{n}", "a work item's state, and nothing else of it"),
            "api-version=7.1", AdoHttp.JsonPatchMediaType, IsStateChange),
        new(new("ApprovalsClient.UpdateAsync", "PATCH", "{name}/_apis/pipelines/approvals", "the answer to one approval that waits for the person"),
            "api-version=7.1", "application/json", IsAnswer),
    ];

    /// <summary>The write in <see cref="All"/> that this is, or null.</summary>
    /// <param name="organisation">The connected organisation.</param>
    /// <param name="project">The connected project, the only one that is written to; null while none is chosen: no write.</param>
    /// <param name="method">The request's method.</param>
    /// <param name="uri">Where it goes.</param>
    /// <param name="body">What it says.</param>
    public static PhoneWrite? Find(AdoOrganization organisation, string? project, string method, Uri uri, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        ArgumentNullException.ThrowIfNull(uri);
        if (project is null || !organisation.Owns(uri))
        {
            return null;
        }

        var path = uri.AbsolutePath[organisation.BaseUri.AbsolutePath.Length..];
        var query = uri.Query.TrimStart('?');
        if (All.FirstOrDefault(w => w.Request.Matches(method, path) && string.Equals(w.Query, query, StringComparison.Ordinal)) is not { } write
            || write.Request.Path.StartsWith("{name}/", StringComparison.Ordinal)
                && !string.Equals(Uri.UnescapeDataString(path.Split('/')[0]), project, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var reader = new Utf8JsonReader(body);
            using var json = JsonDocument.ParseValue(ref reader);
            return reader.BytesConsumed == body.Length && write.IsBody(json.RootElement) ? write : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsWorkItemComment(JsonElement body) => Has(body, "text") && IsText(body.GetProperty("text"));

    // One comment, of text, as a new thread that is open. Another property would be a file, a line or an answer to somebody.
    private static bool IsPullRequestComment(JsonElement body) =>
        Has(body, "comments", "status")
        && IsNumber(body.GetProperty("status"), 1)
        && body.GetProperty("comments") is { ValueKind: JsonValueKind.Array } comments
        && comments.GetArrayLength() == 1
        && Has(comments[0], "parentCommentId", "content", "commentType")
        && IsNumber(comments[0].GetProperty("parentCommentId"), 0)
        && IsNumber(comments[0].GetProperty("commentType"), 1)
        && IsText(comments[0].GetProperty("content"));

    // Two operations: the revision that was shown is still the one there is, and the state. Another one would be another field.
    private static bool IsStateChange(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 2
        && IsOperation(body[0], "test", "/rev")
        && body[0].GetProperty("value") is { ValueKind: JsonValueKind.Number } revision
        && revision.TryGetInt32(out var number)
        && number > 0
        && IsOperation(body[1], "add", $"/fields/{WorkItem.StateField}")
        && IsText(body[1].GetProperty("value"));

    // One approval, approved or rejected. Azure DevOps takes several in one request, and has a property that gives an approval to
    // somebody else: neither ever leaves the phone. That it is the one that was shown is the permit's to say.
    private static bool IsAnswer(JsonElement body) =>
        body.ValueKind == JsonValueKind.Array
        && body.GetArrayLength() == 1
        && (Has(body[0], "approvalId", "status") || Has(body[0], "approvalId", "status", "comment") && IsText(body[0].GetProperty("comment")))
        && body[0].GetProperty("approvalId") is { ValueKind: JsonValueKind.String } id
        && Guid.TryParseExact(id.GetString(), "D", out var approval)
        && approval != Guid.Empty
        && body[0].GetProperty("status") is { ValueKind: JsonValueKind.String } status
        && (status.ValueEquals("approved") || status.ValueEquals("rejected"));

    private static bool IsOperation(JsonElement operation, string op, string path) =>
        Has(operation, "op", "path", "value") && operation.GetProperty("op").ValueEquals(op) && operation.GetProperty("path").ValueEquals(path);

    // These properties, each once, and no other.
    private static bool Has(JsonElement value, params string[] names) =>
        value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));

    private static bool IsText(JsonElement value) => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString());

    private static bool IsNumber(JsonElement value, int wanted) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number == wanted;
}
