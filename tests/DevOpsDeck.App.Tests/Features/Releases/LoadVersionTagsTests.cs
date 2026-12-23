using System.Net;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class LoadVersionTagsTests
{
    private static readonly Guid _ordersApi = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");

    [Test]
    public async Task The_fixtures_tags_are_read_with_their_dates_and_the_malformed_one_is_ignored()
    {
        using var fixtures = new DefaultFixtures();

        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);

        await Assert.That(data.Tags.Select(t => t.Name)).IsEquivalentTo(
            ["v2.8.0", "v2.7.1", "v2.7.0", "v2.6.8", "v2.6.7", "v2.6.6", "v2.6.5", "v2.6.4", "v2.6.3", "v2.6.2", "v2.6.1", "v2.6.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(data.RepositoryId).IsEqualTo(_ordersApi);
        await Assert.That(data.Sprints.Count).IsEqualTo(6);
        await Assert.That(data.MayHaveMoreTags).IsFalse();

        var v280 = data.Tags[0];
        await Assert.That(v280.IsAnnotated).IsTrue();
        await Assert.That(v280.ObjectId).IsNotEqualTo(v280.CommitId);
        await Assert.That(v280.Date).IsEqualTo(new DateTimeOffset(2026, 12, 14, 8, 5, 0, TimeSpan.Zero));
        var v271 = data.Tags[1];
        await Assert.That(v271.IsAnnotated).IsFalse();
        await Assert.That(v271.ObjectId).IsEqualTo(v271.CommitId);
        await Assert.That(v271.Date).IsEqualTo(new DateTimeOffset(2026, 12, 9, 15, 20, 0, TimeSpan.Zero));
        await Assert.That(data.Tags.All(t => t.Date is not null)).IsTrue();
    }

    [Test]
    public async Task A_later_refresh_keeps_the_dates_and_the_repository_and_reads_the_iterations_and_tags_only()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var before = fixtures.Requests.Count;

        var second = await LoadVersionTags.RunAsync(fixtures.Connection, first, CancellationToken.None);

        await Assert.That(fixtures.Requests.Skip(before).Select(Path)).IsEquivalentTo(
            ["GET Sample Project/Sample Project Team/_apis/work/teamsettings/iterations", "GET Sample Project/_apis/git/repositories/orders-api/refs"],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(second.Tags.SequenceEqual(first.Tags)).IsTrue();
        await Assert.That(second.RepositoryId).IsEqualTo(_ordersApi);
    }

    [Test]
    public async Task A_cached_value_of_another_version_reads_the_dates_and_repository_again()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var before = fixtures.Requests.Count;

        await LoadVersionTags.RunAsync(fixtures.Connection, first with { Version = 0 }, CancellationToken.None);

        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(before);
    }

    [Test]
    public async Task Nothing_is_read_for_a_connection_without_versioning()
    {
        using var fixtures = new DefaultFixtures();
        var connection = WithProfile(fixtures.Connection, fixtures.Connection.Profile with { Versioning = null });

        var data = await LoadVersionTags.RunAsync(connection, null, CancellationToken.None);

        await Assert.That(data).IsSameReferenceAs(ReleaseData.None);
        await Assert.That(fixtures.Requests).IsEmpty();
        await Assert.That(() => ReleaseLists.Acquire(connection, fixtures.Sync)).Throws<InvalidOperationException>();
        await Assert.That(() => new CommitAncestry(connection).ContainsAsync(Sample.Id("a"), Sample.Id("b"))).Throws<InvalidOperationException>();
        await Assert.That(fixtures.Requests).IsEmpty();
    }

    [Test]
    public async Task A_gone_tag_object_leaves_its_tag_undated_and_an_unknown_repository_leaves_no_id()
    {
        var routes = new RouteHandler()
            .Json(Iterations, """{ "count": 0, "value": [] }""")
            .Json(Repositories, """{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000999", "name": "other-repo" } ] }""")
            .Json(Refs, $$"""
                { "count": 2, "value": [
                  { "name": "refs/tags/v1.0.0", "objectId": "{{Sample.Id("tag v1.0.0")}}", "peeledObjectId": "{{Sample.Id("commit v1.0.0")}}" },
                  { "name": "refs/tags/v1.1.0", "objectId": "{{Sample.Id("commit v1.1.0")}}" } ] }
                """)
            .Status($"{RepositoryPath}/annotatedtags/{Sample.Id("tag v1.0.0")}", HttpStatusCode.NotFound)
            .Json($"{RepositoryPath}/commitsbatch", $$"""
                { "count": 1, "value": [ { "commitId": "{{Sample.Id("commit v1.1.0")}}", "committer": { "date": "2026-12-01T10:00:00Z" } } ] }
                """);
        using var http = new HttpClient(routes);

        var data = await LoadVersionTags.RunAsync(Connect(http), null, CancellationToken.None);

        await Assert.That(data.RepositoryId).IsNull();
        await Assert.That(data.Tags.Single(t => t.Name == "v1.0.0").Date).IsNull();
        await Assert.That(data.Tags.Single(t => t.Name == "v1.1.0").Date).IsEqualTo(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task Only_the_newest_tags_are_dated()
    {
        var refs = Enumerable.Range(0, 35)
            .Select(i => $$"""{ "name": "refs/tags/v1.{{i}}.0", "objectId": "{{Sample.Id($"commit {i}")}}" }""");
        var routes = new RouteHandler()
            .Json(Iterations, """{ "count": 0, "value": [] }""")
            .Json(Repositories, """{ "count": 1, "value": [ { "id": "0a1b2c3d-0000-4000-8000-000000000501", "name": "orders-api" } ] }""")
            .Json(Refs, $$"""{ "count": 35, "value": [ {{string.Join(',', refs)}} ] }""")
            .Json($"{RepositoryPath}/commitsbatch", """{ "count": 0, "value": [] }""");
        using var http = new HttpClient(routes);

        await LoadVersionTags.RunAsync(Connect(http), null, CancellationToken.None);

        var batch = routes.Requests.Single(r => r.RequestUri!.AbsolutePath.EndsWith("/commitsbatch", StringComparison.Ordinal));
        await Assert.That(batch.RequestUri!.Query).Contains("$top=30");
    }

    [Test]
    public async Task The_shared_source_maps_the_sprints_to_their_versions()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        using var lease = ReleaseLists.Acquire(connection, test.Services.Sync);
        await lease.Value.Source.ParkedAsync(0);

        var lists = lease.Value;
        var byName = lists.SprintVersions.ToDictionary(v => v.Dates.Sprint.Name, v => v);
        await Assert.That(byName["Sprint 22"].Tag!.Name).IsEqualTo("v2.7.0");
        await Assert.That(byName["Sprint 23"].Tag!.Name).IsEqualTo("v2.8.0");
        await Assert.That(byName["Sprint 23"].Dates.ExpectedProd).IsEqualTo(new DateOnly(2026, 12, 21));
        await Assert.That(byName["Sprint 24"].Line).IsEqualTo(new VersionLine(2, 9));
        await Assert.That(byName["Sprint 24"].IsExpected).IsTrue();
        await Assert.That(ReleaseLists.Peek(connection)).IsSameReferenceAs(lists);
    }

    private const string RepositoryPath = "Sample%20Project/_apis/git/repositories/orders-api";
    private const string Iterations = "Sample%20Project/Sample%20Project%20Team/_apis/work/teamsettings/iterations";
    private const string Repositories = "Sample%20Project/_apis/git/repositories";
    private const string Refs = RepositoryPath + "/refs";

    private static string Path(string request) => request.Split('?')[0];

    private static ActiveConnection Connect(HttpClient http) => new(
        new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
        "Sample Project",
        SampleConnection.ProjectId,
        "Sample Project Team",
        SampleConnection.TeamId,
        DefaultFixtures.Me,
        new ConnectionProfile(Versioning: new VersioningSettings("orders-api", Sample.Pattern, PerSprint: true)));

    private static ActiveConnection WithProfile(ActiveConnection connection, ConnectionProfile profile) => new(
        connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId, DefaultFixtures.Me, profile);
}
