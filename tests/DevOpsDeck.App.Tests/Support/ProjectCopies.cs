using System.Net;
using System.Text;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>A request as the app sent it.</summary>
/// <param name="At">When.</param>
/// <param name="Project">The project its address or body names: 1 for the first; 0 for one that names none.</param>
/// <param name="Method">The method.</param>
/// <param name="Uri">The address.</param>
/// <param name="Body">What it sent, or empty.</param>
internal sealed record CopiedRequest(DateTimeOffset At, int Project, string Method, string Uri, string Body);

/// <summary>
/// Projects that are the default fixtures' one under another name and id, in the requests and in the answers: so each has a
/// pull request, a work item, a run and a group with the same number as the others, and only its project tells them apart.
/// </summary>
internal sealed class ProjectCopies(HttpMessageHandler inner, ActiveConnection real) : HttpMessageHandler
{
    private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);
    private readonly Lock _gate = new();
    private readonly List<CopiedRequest> _sent = [];
    private int _now;

    public static string Name(int n) => $"Copy {n}";

    public static Guid Id(int n) => Guid.Parse($"5a3c1e00-0000-4000-8000-00000000090{n}");

    public DateTimeOffset Now { get; set; }

    /// <summary>What a request of a project waits for before it is answered; null: nothing.</summary>
    public Func<int, string, Task?>? Hold { get; set; }

    /// <summary>What a request of a project is answered with, without a body; null: as usual.</summary>
    public Func<int, string, HttpStatusCode?>? Status { get; set; }

    /// <summary>
    /// The project that answers a request that names none: Azure DevOps reads and changes a work item by its number alone,
    /// which is unique in an organisation. Here the projects share the numbers, so a test says whose is meant.
    /// </summary>
    public int Unnamed { get; set; } = 1;

    public int MostAtOnce { get; private set; }

    /// <summary>Every request so far.</summary>
    public IReadOnlyList<CopiedRequest> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!.AbsoluteUri;
        var body = request.Content is { } content ? await content.ReadAsStringAsync(cancellationToken) : null;
        // The first last: its team, which has its name, is every copy's.
        var named = Enumerable.Range(1, 5).Reverse().FirstOrDefault(n => Names(n, uri) || (body is not null && Names(n, body)));
        var project = named is 0 ? Unnamed : named;
        lock (_gate)
        {
            _sent.Add(new CopiedRequest(Now, named, request.Method.Method, uri, body ?? string.Empty));
            MostAtOnce = Math.Max(MostAtOnce, ++_now);
        }

        try
        {
            // Everything asked for at one moment is on its way before the first answer.
            await Task.Yield();
            if (Hold?.Invoke(project, uri) is { } released)
            {
                await released.WaitAsync(cancellationToken);
            }

            if (Status?.Invoke(project, uri) is { } status)
            {
                return new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(string.Empty) };
            }

            if (project == 1)
            {
                return await _inner.SendAsync(request, cancellationToken);
            }

            request.RequestUri = new Uri(ToReal(project, uri));
            if (body is not null)
            {
                request.Content = new StringContent(ToReal(project, body), Encoding.UTF8, request.Content!.Headers.ContentType!.MediaType!);
            }

            var response = await _inner.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Content = new StringContent(
                text.Replace(real.Project, Name(project), StringComparison.Ordinal)
                    .Replace(Uri.EscapeDataString(real.Project), Uri.EscapeDataString(Name(project)), StringComparison.Ordinal)
                    .Replace(real.ProjectId.ToString("D"), Id(project).ToString("D"), StringComparison.OrdinalIgnoreCase),
                Encoding.UTF8,
                "application/json");
            return response;
        }
        finally
        {
            lock (_gate)
            {
                _now--;
            }
        }
    }

    private bool Names(int n, string text)
    {
        var (name, id) = n == 1 ? (real.Project, real.ProjectId) : (Name(n), Id(n));
        return text.Contains(Uri.EscapeDataString(name), StringComparison.Ordinal) || text.Contains(name, StringComparison.Ordinal)
            || text.Contains(id.ToString("D"), StringComparison.OrdinalIgnoreCase);
    }

    private string ToReal(int n, string text) => text
        .Replace(Uri.EscapeDataString(Name(n)), Uri.EscapeDataString(real.Project), StringComparison.Ordinal)
        .Replace(Name(n), real.Project, StringComparison.Ordinal)
        .Replace(Id(n).ToString("D"), real.ProjectId.ToString("D"), StringComparison.OrdinalIgnoreCase);
}
