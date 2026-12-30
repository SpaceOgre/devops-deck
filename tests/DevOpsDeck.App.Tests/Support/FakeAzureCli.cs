using System.Net;
using System.Text;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An invented Azure CLI: it answers what a test says, and starts nothing.</summary>
internal sealed class FakeAzureCli(Func<AzureCliAnswer> answer) : IAzureCli
{
    /// <summary>What it answers from now on.</summary>
    public Func<AzureCliAnswer> Answer { get; set; } = answer;

    /// <summary>What an answer waits for.</summary>
    public Task Until { get; set; } = Task.CompletedTask;

    /// <summary>The tenant of every question so far.</summary>
    public List<Guid?> Asked { get; } = [];

    /// <summary>How many questions were ended before their answer.</summary>
    public int Ended { get; private set; }

    /// <summary>What became of each window; null: it stays open until the wait is cancelled.</summary>
    public Func<AzureCliWindow?> Window { get; set; } = () => AzureCliWindow.Closed;

    /// <summary>When set, the window is open until this says what became of it.</summary>
    public Task<AzureCliWindow>? WindowEnd { get; set; }

    /// <summary>The sign-ins a window was opened for so far.</summary>
    public List<AzureCliLogin> Opened { get; } = [];

    public async Task<AzureCliWindow> SignInAsync(AzureCliLogin login, CancellationToken cancellationToken)
    {
        Opened.Add(login);
        if (WindowEnd is { } end)
        {
            return await end.WaitAsync(cancellationToken);
        }

        if (Window() is { } window)
        {
            return window;
        }

        await Task.Delay(Timeout.Infinite, cancellationToken);
        return AzureCliWindow.Closed;
    }

    public async Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken)
    {
        Asked.Add(tenant);
        try
        {
            await Until.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Ended++;
            throw;
        }

        return Answer();
    }
}

/// <summary>
/// The invented organisation of <see cref="SampleJson"/>, which lets in only the tokens it is told to, says its tenant to
/// whoever asks, and keeps what it was sent.
/// </summary>
internal sealed class TokenOrganisation(params string[] accepted) : HttpMessageHandler
{
    private readonly Lock _gate = new();
    private readonly List<(string Method, Uri Uri, string? Token)> _requests = [];

    public HashSet<string> Accepted { get; } = [.. accepted];

    /// <summary>The tenant header of its answer to HEAD; null: none.</summary>
    public string? Tenant { get; set; }

    public IReadOnlyList<(string Method, Uri Uri, string? Token)> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.Authorization is { Scheme: "Basic", Parameter: { } basic }
            ? Encoding.UTF8.GetString(Convert.FromBase64String(basic))[1..]
            : request.Headers.Authorization?.Parameter;
        lock (_gate)
        {
            _requests.Add((request.Method.Method, request.RequestUri!, token));
        }

        var isIn = token is not null && Accepted.Contains(token);
        var response = new HttpResponseMessage(isIn ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
        {
            Content = new StringContent(isIn ? SampleJson.ConnectionData : "{}", Encoding.UTF8, "application/json"),
        };
        if (request.Method == HttpMethod.Head && Tenant is not null)
        {
            response.Headers.Add(OrganizationTenant.TenantHeader, Tenant);
        }

        return Task.FromResult(response);
    }
}
