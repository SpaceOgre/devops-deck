using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.AzureDevOps.Tests.Support;

/// <summary>Builds an <see cref="AdoHttp"/> over a <see cref="FakeHandler"/>, with delays recorded instead of slept.</summary>
internal sealed class TestAdo
{
    public const string Pat = "fake-pat-0123456789abcdefghijklmnopqrstuvwxyz";

    public TestAdo(
        string organizationUrl = "https://dev.azure.com/contoso-test",
        IAdoCredential? credential = null,
        int maxRetries = 3,
        TimeSpan? maxRetryDelay = null)
    {
        Options = new AdoHttpOptions
        {
            MaxRateLimitRetries = maxRetries,
            MaxRetryDelay = maxRetryDelay ?? TimeSpan.FromSeconds(30),
            Delay = (delay, _) =>
            {
                Delays.Add(delay);
                return Task.CompletedTask;
            },
        };
        Http = new AdoHttp(
            new HttpClient(Handler),
            AdoOrganization.Parse(organizationUrl),
            credential ?? new PatCredential(Pat),
            Options);
    }

    public FakeHandler Handler { get; } = new();

    public List<TimeSpan> Delays { get; } = [];

    public AdoHttpOptions Options { get; }

    public AdoHttp Http { get; }

    public RecordedRequest SingleRequest => Handler.Requests.Single();
}
