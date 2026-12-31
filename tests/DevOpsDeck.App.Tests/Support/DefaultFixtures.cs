using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// The committed default fixtures (fixtures/default) as an active connection, for every slice's tests: the invented
/// pull requests in every state, the sprints and work items, answered by the fixture handler. <see cref="Bodies"/>
/// records what each write sent; <see cref="Services"/> gives app services connected to it.
/// </summary>
internal sealed class DefaultFixtures : IDisposable
{
    /// <summary>Alex Example, the signed-in user of the fixtures.</summary>
    public static readonly Guid Me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");

    // The manifest is read, and its files looked for, once per process: a thousand tests make one of these, and nothing of
    // it changes (records). Only its handler and temporary folder belong to one start; both are given up at once, and
    // each instance makes its own handler, with its own requests.
    private static readonly Lazy<FixtureMode> _default = Shared("default");
    private static readonly Lazy<FixtureMode> _otherTeam = Shared("other-team");
    private static readonly Lazy<FixtureMode> _fiveEnvironments = Shared("five-environments");

    private static readonly Lazy<FixtureMode> _runsOnTheirWay = Shared("runs-on-their-way");
    private static readonly Lazy<FixtureMode> _runAgain = Shared("run-again");
    private static readonly Lazy<FixtureMode> _azureCli = Shared("azure-cli");

    private static Lazy<FixtureMode> Shared(string name) => new(() =>
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", name);
        if (!FixtureMode.TryLoad(folder, out var loaded, out var error))
        {
            throw new InvalidOperationException(error);
        }

        loaded.Dispose();
        return loaded;
    });

    private readonly FixtureMode _fixtures;
    private readonly bool _hasCli;
    private readonly HttpClient _http;

    /// <param name="knowsUserId">Whether the connection knows the signed-in user's id.</param>
    /// <param name="withMergeQueue">Whether the connection has the fixtures' merge queue.</param>
    /// <param name="withApprovals">
    /// Whether the deploy approvals waiting for me are listed; false answers an empty list, for tests of the home page's
    /// other blocks (the approvals come first and would take its first row).
    /// </param>
    /// <param name="withDeployments">Whether <see cref="Connection"/>'s profile has the fixtures' deploy targets (false: versioning without them).</param>
    /// <param name="otherTeam">
    /// The second invented team instead (fixtures/other-team: another process, one sprint at a time, no profile), which every
    /// page must show as well as the first.
    /// </param>
    /// <param name="fiveEnvironments">That team with a profile of five environments with long names (fixtures/five-environments).</param>
    /// <param name="runsOnTheirWay">The first team with unfinished runs that the app did not start (fixtures/runs-on-their-way).</param>
    /// <param name="runAgain">The first team where a deploy stage was run again (fixtures/run-again).</param>
    /// <param name="azureCli">The first team, signed in with an invented Azure CLI (fixtures/azure-cli); <see cref="Services"/> has it.</param>
    /// <param name="inventedCli">Whether <see cref="Services"/> has the invented Azure CLI though the connection has a token.</param>
    /// <param name="profile">Changes the connection's profile last (a test's own environment names, say), when given.</param>
    public DefaultFixtures(
        bool knowsUserId = true,
        bool withMergeQueue = true,
        bool withApprovals = true,
        bool withDeployments = true,
        bool otherTeam = false,
        bool fiveEnvironments = false,
        bool runsOnTheirWay = false,
        bool runAgain = false,
        bool azureCli = false,
        bool inventedCli = false,
        Func<ConnectionProfile, ConnectionProfile>? profile = null)
    {
        var fixtures = (azureCli ? _azureCli : runAgain ? _runAgain : runsOnTheirWay ? _runsOnTheirWay : fiveEnvironments ? _fiveEnvironments : otherTeam ? _otherTeam : _default).Value;
        _fixtures = fixtures;
        _hasCli = azureCli || inventedCli;
        // The manifest's delays are for screenshots of a loading state (!4874: 30 s): no test waits for them.
        Handler = new FixtureHandler(fixtures.Folder, fixtures.Organization.BaseUri, fixtures.Manifest.Responses!, fixtures.Organization.Name) { HonoursDelays = false, WikiChanges = fixtures.Manifest.WikiChanges ?? [] };
        Capture = new CapturingHandler(Handler);
        if (!withApprovals)
        {
            Capture.EmptyList = uri => uri.Contains("/_apis/pipelines/approvals?", StringComparison.Ordinal);
        }

        // The client's own limit (100 s) is the clock's: a busy machine went over it reading the long log's file.
        _http = new HttpClient(Capture) { Timeout = Timeout.InfiniteTimeSpan };
        var manifest = fixtures.Manifest.Connection!;
        Connection = new ActiveConnection(
            new AdoHttp(_http, fixtures.Organization, new PatCredential(FixtureMode.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            manifest.Project,
            manifest.ProjectId,
            manifest.Team,
            manifest.TeamId,
            knowsUserId ? Me : null,
            (profile ?? (p => p))((withMergeQueue ? manifest.Profile : manifest.Profile with { MergeQueue = null }) is var shown && withDeployments
                ? shown
                : shown with { Deployments = null }));
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        Sync = new SyncEngine(Snapshots, Time, new AppVisibility());
    }

    public ActiveConnection Connection { get; }

    public FixtureHandler Handler { get; }

    public CapturingHandler Capture { get; }

    /// <summary>Every request as "METHOD path?query", in order.</summary>
    public IReadOnlyList<string> Requests => Handler.Requests;

    /// <summary>
    /// Whether a request reads test results or coverage (the Test area: a run pane's Tests and Coverage sections, a pull
    /// request's build checks), for tests about other requests that leave those out.
    /// </summary>
    public static bool IsTestsRead(string request) =>
        request?.Contains("/_apis/test/", StringComparison.Ordinal) ?? throw new ArgumentNullException(nameof(request));

    /// <summary>
    /// Whether a request reads a run's YAML (which stage waits for which: log 1, once per selected run with two stages or
    /// more), for tests about other requests that leave it out.
    /// </summary>
    public static bool IsYamlRead(string request) =>
        request?.Contains("/logs/1?", StringComparison.Ordinal) ?? throw new ArgumentNullException(nameof(request));

    /// <summary><see cref="Requests"/> without the test result and coverage reads (<see cref="IsTestsRead"/>).</summary>
    public IReadOnlyList<string> RequestsWithoutTests => [.. Requests.Where(r => !IsTestsRead(r))];

    /// <summary>
    /// The bodies of the writes sent, in order: every request with a body except the two POSTs that only read (WIQL and
    /// <c>workitemsbatch</c>), which a selected pull request's linked work items send at any time. <see cref="Capture"/>
    /// has them all.
    /// </summary>
    public IReadOnlyList<(string Method, string Uri, string Body)> Bodies =>
        [.. Capture.Bodies.Where(b => !b.Uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) && !b.Uri.Contains("/_apis/wit/workitemsbatch", StringComparison.Ordinal))];

    public FakeTimeProvider Time { get; }

    public SqliteSnapshotStore Snapshots { get; } = SqliteSnapshotStore.InMemory();

    public SyncEngine Sync { get; }

    public RecordingUrlLauncher Launcher { get; } = new();

    /// <summary>App services connected to the fixtures' organisation (saved connection and token), not yet loaded.</summary>
    public TestServices Services()
    {
        var cli = _hasCli ? new FixtureAzureCli(Time, TextWriter.Null) : null;
        Handler.RefusesBearer = cli is null ? null : () => !cli.Works;
        var test = TestServices.Over(Capture, cli);
        _fixtures.Seed(test.Services.Settings, test.Secrets, DevOpsDeck.App.Shared.Design.ThemePreference.Dark);
        _fixtures.Checkouts.AddTo(test.Files, _fixtures.Folder);
        test.Services.Settings.Update(s => s with { LocalCheckouts = _fixtures.CheckoutSettings() });
        return test;
    }

    public void Dispose()
    {
        _http.Dispose();
        Snapshots.Dispose();
    }
}
