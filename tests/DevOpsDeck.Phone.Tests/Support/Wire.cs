using System.Net;
using System.Text;

namespace DevOpsDeck.Phone.Tests.Support;

/// <summary>What goes over the invented network: each write is noted, waits and is answered as told.</summary>
internal sealed class Wire
{
    private readonly List<string> _written = [];
    private readonly List<string> _read = [];
    private readonly TaskCompletionSource _arrived = new();

    internal Func<HttpRequestMessage, HttpResponseMessage>? Answer { get; set; }

    /// <summary>The answer to a read whose address has this in it, instead of the invented one.</summary>
    internal (string Part, Func<Task<HttpResponseMessage>> Answer)? OnRead { get; set; }

    /// <summary>Changes what a read is answered with: its address and the invented answer.</summary>
    internal Func<string, string, string>? Rewrite { get; set; }

    /// <summary>Changes a work item as every read of it with its texts gives it.</summary>
    internal Action<System.Text.Json.Nodes.JsonObject>? Item { get; set; }

    /// <summary>The answer to the check of a run, which starts nothing, instead of the invented one.</summary>
    internal Func<Task<HttpResponseMessage>>? OnCheck { get; set; }

    /// <summary>The checks of a run, as they were asked.</summary>
    internal List<string> Checked { get; } = [];

    internal Task Until { get; set; } = Task.CompletedTask;

    /// <summary>Holds a read's answer back after it was made, so that it lands late with what was true when it was asked.</summary>
    internal Func<string, Task>? Hold { get; set; }

    /// <summary>The pull request is completed from now on.</summary>
    internal bool IsCompleted { get; set; }

    /// <summary>The project that every work item is in from now on.</summary>
    internal string? Project { get; set; }

    internal List<string> Written => _written;

    /// <summary>The images that were sent, as they left.</summary>
    internal List<byte[]> Uploaded { get; } = [];

    internal List<string> Read => _read;

    /// <summary>The first write has come.</summary>
    internal Task Arrived => _arrived.Task;

    internal void Clear() => _read.Clear();

    /// <summary>An answer of this status: a sign-in page, a way to another host, or an error with words of its own.</summary>
    internal static HttpResponseMessage Answered(int status)
    {
        var answer = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = status == 203
                ? new StringContent("<html>sign in</html>", Encoding.UTF8, "text/html")
                : new StringContent("""{"message":"a server's own words"}""", Encoding.UTF8, "application/json"),
        };
        if (status == 302)
        {
            answer.Headers.Location = new Uri("https://elsewhere.example.com/");
        }

        return answer;
    }

    private static bool IsRun(string path) => path.Contains("/_apis/pipelines/", StringComparison.Ordinal) && path.Contains("/runs?", StringComparison.Ordinal);

    private static bool IsUpload(string path) => path.Contains("/attachments?", StringComparison.Ordinal) || path.Contains("/attachments/", StringComparison.Ordinal);

    internal HttpMessageHandler Around(HttpMessageHandler inner) => new Handler(this, inner);

    private sealed class Handler(Wire wire, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            var run = request.Method == HttpMethod.Post && IsRun(path) ? await request.Content!.ReadAsStringAsync(cancellationToken) : null;
            if (run?.Contains("\"previewRun\":true", StringComparison.Ordinal) == true)
            {
                wire.Checked.Add($"{request.Method} {path} {run}");
                if (wire.OnCheck is { } check)
                {
                    return await check();
                }
            }
            else if (run is not null || request.Method == HttpMethod.Patch || request.Method == HttpMethod.Put || path.Contains("/likes?", StringComparison.Ordinal) || path.Contains("/reactions/", StringComparison.Ordinal)
                || request.Method == HttpMethod.Post && (path.Contains("/comments?", StringComparison.Ordinal) || path.Contains("/threads?", StringComparison.Ordinal) || path.Contains("/refs?", StringComparison.Ordinal) || IsUpload(path)))
            {
                var bytes = request.Content is { } content ? await content.ReadAsByteArrayAsync(cancellationToken) : [];
                var body = IsUpload(path) ? $"{bytes.Length} bytes" : Encoding.UTF8.GetString(bytes);
                if (IsUpload(path))
                {
                    wire.Uploaded.Add(bytes);
                }

                wire._written.Add($"{request.Method} {path} {body}");
                _ = wire._arrived.TrySetResult();
                await wire.Until.WaitAsync(cancellationToken);
                if (wire.Answer is { } answer)
                {
                    return answer(request);
                }
            }
            else
            {
                lock (wire._read)
                {
                    wire._read.Add(path);
                }

                if (wire.OnRead is { } other && path.Contains(other.Part, StringComparison.OrdinalIgnoreCase))
                {
                    return await other.Answer();
                }
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (wire.IsCompleted && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                response.Content = new StringContent(System.Text.RegularExpressions.Regex.Replace(text, "\"status\":\\s*\"active\"", "\"status\":\"completed\""), Encoding.UTF8, "application/json");
            }

            if (wire.Rewrite is { } rewrite && request.Method == HttpMethod.Get && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                response.Content = new StringContent(rewrite(path, await response.Content.ReadAsStringAsync(cancellationToken)), Encoding.UTF8, "application/json");
            }

            if (wire.Item is { } change && path.EndsWith("/workitemsbatch?api-version=7.2-preview.1", StringComparison.Ordinal))
            {
                var items = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
                foreach (var item in items["value"]!.AsArray())
                {
                    change(item!.AsObject());
                }

                response.Content = new StringContent(items.ToJsonString(), Encoding.UTF8, "application/json");
            }

            if (wire.Project is { } project && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                response.Content = new StringContent(System.Text.RegularExpressions.Regex.Replace(text, "\"System.TeamProject\":\\s*\"[^\"]*\"", $"\"System.TeamProject\":\"{project}\""), Encoding.UTF8, "application/json");
            }

            if (request.Method == HttpMethod.Get && wire.Hold is { } hold)
            {
                await hold(path);
            }

            return response;
        }
    }
}
