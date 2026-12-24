using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Tests.Support;

/// <summary>A phone connected to the invented organisation of <c>fixtures/default</c>, with its storage in a folder of its own.</summary>
internal sealed class InventedPhone : IDisposable
{
    private readonly InventedAzureDevOps _invented;

    public InventedPhone(
        bool keepsLists = true, Func<HttpMessageHandler, HttpMessageHandler>? network = null, TimeProvider? time = null, string fixtures = "default", string? folder = null)
    {
        Folder = folder ?? Path.Combine(Path.GetTempPath(), $"devopsdeck-phone-{Guid.NewGuid():N}");
        _invented = InventedAzureDevOps.Open(Fixtures(fixtures));
        Store = new ListStore(Folder, keepsLists);
        Session = PhoneSession.Open(_invented.Connection, InventedAzureDevOps.Token, network?.Invoke(_invented.Network) ?? _invented.Network, Store, time ?? _invented.Time);
    }

    /// <summary>A set of the repository's invented data.</summary>
    public static string Fixtures(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    public string Folder { get; }

    public ListStore Store { get; }

    public PhoneSession Session { get; }

    public TimeProvider Time => _invented.Time;

    public Pretend Pretends
    {
        set => _invented.Pretends = value;
    }

    /// <summary>The app started anew on what this one stored.</summary>
    public InventedPhone Restarted() => new(folder: Folder);

    public IReadOnlyList<string> Requests => _invented.Requests;

    public IReadOnlyCollection<string> Unanswered => _invented.Unanswered;

    public void Dispose()
    {
        Session.Dispose();
        _invented.Dispose();
        Store.InUse.Wait();
        Store.DeleteAll();
    }
}

/// <summary>Answers or fails as told, and counts.</summary>
internal sealed class StubNetwork(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    private int _sent;

    public int Sent => _sent;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _sent);
        return Task.FromResult(answer(request));
    }
}

/// <summary>The invented organisation until it is told to fail.</summary>
internal sealed class FailingNetwork(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public Func<HttpRequestMessage, HttpResponseMessage?>? Answer { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Answer?.Invoke(request) is { } answer ? Task.FromResult(answer) : base.SendAsync(request, cancellationToken);
}

/// <summary>The invented organisation, which writes one word where the fixtures have another, in its texts and its addresses.</summary>
internal sealed class RenamingNetwork(HttpMessageHandler inner, string from, string to) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.RequestUri = new Uri(request.RequestUri!.AbsoluteUri.Replace(Uri.EscapeDataString(to), Uri.EscapeDataString(from), StringComparison.Ordinal));
        var response = await base.SendAsync(request, cancellationToken);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Content = new StringContent(text.Replace(from, to, StringComparison.Ordinal), System.Text.Encoding.UTF8, "application/json");
        }

        return response;
    }
}

/// <summary>The invented organisation, which answers when it is told to, also a request nobody waits for any more.</summary>
internal sealed class WaitingNetwork(HttpMessageHandler inner, Func<HttpRequestMessage, Task> until) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await until(request);
        return await base.SendAsync(request, CancellationToken.None);
    }
}
