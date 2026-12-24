using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// Two projects of one organisation on one <see cref="OrganisationSession"/>: what is the organisation's is there once, and
/// what is a project's is never the other's.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class TwoProjectsTests
{
    private const string OnlyInTheFirst = "5a3c1e00-0000-4000-8000-000000000013";
    private const string InBoth = "5a3c1e00-0000-4000-8000-000000000011";

    [Test]
    public async Task Each_project_has_its_own_leases_rows_and_cache()
    {
        using var two = new TwoProjects();
        var first = PullRequestLists.Acquire(two.First, two.Fixtures.Sync);
        using var second = PullRequestLists.Acquire(two.Second, two.Fixtures.Sync);
        await first.Value.WhenLoadedAsync();
        await second.Value.WhenLoadedAsync();

        await Assert.That(first.Value.Error).IsNull();
        await Assert.That(second.Value.Error).IsNull();
        await Assert.That(first.Value.CreatedByMe.Select(r => r.Id)).Contains(4821);
        await Assert.That(first.Value.CreatedByMe.Select(r => r.Id)).DoesNotContain(6101);
        await Assert.That(second.Value.CreatedByMe.Select(r => r.Id)).IsEquivalentTo([6101]);

        // One store and one organisation in it: the rows are apart by their keys.
        await Assert.That(two.First.CacheKey).IsEqualTo(two.Second.CacheKey);
        await Assert.That(await StoredAsync(two, two.First)).Contains(4821);
        await Assert.That(await StoredAsync(two, two.First)).DoesNotContain(6101);
        await Assert.That(await StoredAsync(two, two.Second)).IsEquivalentTo([6101]);

        // The first project's last page goes: its lists stop, the other's go on.
        first.Dispose();
        await Assert.That(PullRequestLists.Peek(two.First)).IsNull();
        await Assert.That(await first.Value.CreatedSource.RefreshNowAsync()).IsFalse();
        await Assert.That(PullRequestLists.Peek(two.Second)).IsSameReferenceAs(second.Value);
        await Assert.That(await second.Value.CreatedSource.RefreshNowAsync()).IsTrue();
        await two.Fixtures.Sync.StopConnectionAsync(two.Second.CacheKey);
    }

    [Test]
    public async Task What_is_remembered_of_one_project_is_not_the_others()
    {
        using var two = new TwoProjects();

        await LoadPullRequests.CreatedByMeAsync(two.First, CancellationToken.None);

        await Assert.That(PostedStatuses.For(two.First).All).IsNotEmpty();
        await Assert.That(PostedStatuses.For(two.Second).All).IsEmpty();
    }

    /// <summary>With people kept per project only the project made last learned any, and the other's pictures went missing.</summary>
    [Test]
    public async Task People_are_learned_from_both_projects_and_known_in_both()
    {
        using var two = new TwoProjects();
        var row = (await LoadPullRequests.CreatedByMeAsync(two.First, CancellationToken.None)).Items.First(i => i.Id == 4809);
        await two.First.Git.ListThreadsAsync(two.First.Project, row.RepositoryId, row.Id, CancellationToken.None);

        await Assert.That(two.First.Descriptors.Find(OnlyInTheFirst)).IsNotNull();
        await Assert.That(two.Second.Descriptors.Find(OnlyInTheFirst)).IsNotNull();
        await Assert.That(two.Second.SignInNames).IsSameReferenceAs(two.First.SignInNames);
        await Assert.That(two.Second.IdentityNames).IsSameReferenceAs(two.First.IdentityNames);

        two.First.Descriptors.Clear();
        await LoadPullRequests.CreatedByMeAsync(two.Second, CancellationToken.None);
        await LoadPullRequests.ReviewingAsync(two.Second, CancellationToken.None);

        await Assert.That(two.First.Descriptors.Find(InBoth)).IsNotNull();
    }

    [Test]
    public async Task Who_is_signed_in_is_asked_once_for_the_organisation()
    {
        using var two = new TwoProjects(knowsUserId: false);

        var first = await two.First.GetUserIdAsync();
        var second = await two.Second.GetUserIdAsync();

        await Assert.That(first).IsEqualTo(DefaultFixtures.Me);
        await Assert.That(second).IsEqualTo(first);
        await Assert.That(two.Second.UserName).IsEqualTo(two.First.UserName);
        await Assert.That(two.Fixtures.Requests.Count(r => r.Contains("_apis/connectionData", StringComparison.Ordinal))).IsEqualTo(1);
    }

    private static async Task<IReadOnlyList<int>> StoredAsync(TwoProjects two, ActiveConnection connection)
    {
        var stored = await two.Fixtures.Snapshots.GetAsync(connection.CacheKey, LoadPullRequests.CreatedByMeKey(connection), LoadPullRequests.ListType);
        return [.. stored!.Value.Items.Select(i => i.Id)];
    }

    // The default fixtures' project and the other team's, which are of one organisation, on one transport.
    private sealed class TwoProjects : IDisposable
    {
        private readonly DefaultFixtures _other = new(otherTeam: true);
        private readonly HttpClient _http;

        public TwoProjects(bool knowsUserId = true)
        {
            _http = new HttpClient(new ByProject(Fixtures.Capture, _other.Capture, _other.Connection.Project)) { Timeout = Timeout.InfiniteTimeSpan };
            var session = new OrganisationSession(
                new AdoHttp(_http, Fixtures.Connection.Organization, new PatCredential("invented"), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
                knowsUserId ? DefaultFixtures.Me : null);
            First = On(session, Fixtures.Connection);
            Second = On(session, _other.Connection);
        }

        public DefaultFixtures Fixtures { get; } = new();

        public ActiveConnection First { get; }

        public ActiveConnection Second { get; }

        public void Dispose()
        {
            _http.Dispose();
            _other.Dispose();
            Fixtures.Dispose();
        }

        private static ActiveConnection On(OrganisationSession session, ActiveConnection of) =>
            new(session, of.Project, of.ProjectId, of.Team, of.TeamId, of.Profile);
    }

    // An address under the second project goes to its fixtures, every other to the first's.
    private sealed class ByProject(HttpMessageHandler first, HttpMessageHandler second, string secondProject) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _first = new(first, disposeHandler: false);
        private readonly HttpMessageInvoker _second = new(second, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            (request.RequestUri!.AbsolutePath.Contains($"/{Uri.EscapeDataString(secondProject)}/", StringComparison.Ordinal) ? _second : _first)
                .SendAsync(request, cancellationToken);
    }
}
