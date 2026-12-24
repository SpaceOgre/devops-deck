using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// The default fixtures' project (<see cref="First"/>) and the other team's (<see cref="Second"/>), which are of one invented
/// organisation, on one transport: what is asked of the second project goes to its fixtures, everything else to the first's.
/// </summary>
internal sealed class TwoProjects : IDisposable
{
    private readonly DefaultFixtures _other = new(otherTeam: true);
    private readonly HttpMessageHandler _transport;
    private readonly HttpClient _http;

    public TwoProjects(bool knowsUserId = true)
    {
        _transport = new ByProject(Fixtures.Capture, _other.Capture, _other.Connection);
        _http = new HttpClient(_transport) { Timeout = Timeout.InfiniteTimeSpan };
        var session = new OrganisationSession(
            new AdoHttp(_http, Fixtures.Connection.Organization, new PatCredential("invented"), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            knowsUserId ? DefaultFixtures.Me : null);
        First = On(session, Fixtures.Connection);
        Second = On(session, _other.Connection);
    }

    public DefaultFixtures Fixtures { get; } = new();

    /// <summary>What the second project's fixtures were asked.</summary>
    public CapturingHandler SecondCapture => _other.Capture;

    public ActiveConnection First { get; }

    public ActiveConnection Second { get; }

    /// <summary>A project as the settings keep one beside the first.</summary>
    public static SavedProject Saved(ActiveConnection of, ProjectFollow follow = ProjectFollow.Everything) =>
        SavedProject.Create(of.Project, of.ProjectId, of.Team, of.TeamId, follow, of.Profile);

    /// <summary>
    /// App services with both projects, loaded. With <paramref name="defaultIsSecond"/> the other team's project is the
    /// primary one and the default fixtures', which has runs and deploy targets, stands beside it.
    /// </summary>
    public TestServices Services(bool defaultIsSecond = false, ProjectFollow follow = ProjectFollow.Everything)
    {
        var (first, second) = defaultIsSecond ? (Second, First) : (First, Second);
        var test = TestServices.Over(_transport);
        test.Services.Settings.Save(new AppSettings(Connection: SavedConnection.Create(
            first.Organization.BaseUri.AbsoluteUri, first.Project, first.ProjectId, first.Team, first.TeamId, "Alex Example", DefaultFixtures.Me, first.Profile) with
        {
            MoreProjects = [Saved(second, follow)],
        }));
        test.Secrets.Write(ConnectionService.SecretKey(first.Organization), FixtureMode.Token);
        return test.Services.Connection.LoadSaved() ? test : throw new InvalidOperationException(test.Services.Connection.Error);
    }

    public void Dispose()
    {
        _http.Dispose();
        _other.Dispose();
        Fixtures.Dispose();
    }

    private static ActiveConnection On(OrganisationSession session, ActiveConnection of) =>
        new(session, of.Project, of.ProjectId, of.Team, of.TeamId, of.Profile);

    // What is the second project's goes to its fixtures (an address under it or naming its id, a read of its work items), every
    // other to the first's.
    private sealed class ByProject(HttpMessageHandler first, HttpMessageHandler second, ActiveConnection secondProject) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _first = new(first, disposeHandler: false);
        private readonly HttpMessageInvoker _second = new(second, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var isSecond = path.Contains($"/{Uri.EscapeDataString(secondProject.Project)}/", StringComparison.Ordinal)
                || path.Contains(secondProject.ProjectId.ToString("D"), StringComparison.OrdinalIgnoreCase)
                || (path.EndsWith("/" + WorkItemsClient.BatchPath, StringComparison.Ordinal) && request.Content is { } content
                    && await content.ReadAsStringAsync(cancellationToken) is var body
                    && (body.Contains("\"ids\":[60", StringComparison.Ordinal) || body.Contains("\"ids\":[4190]", StringComparison.Ordinal)));
            return await (isSecond ? _second : _first).SendAsync(request, cancellationToken);
        }
    }
}
