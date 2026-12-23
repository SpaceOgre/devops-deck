using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Features.Releases;

public class LoadVersionContentsTests
{
    [Test]
    public async Task The_contents_of_v2_8_0_fold_tasks_under_stories_and_leave_out_what_v2_7_1_released()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var loader = new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        var contents = await loader.RunAsync(data, VersionRanges.Of(new VersionNumber(2, 8, 0), data.Tags)!, CancellationToken.None);

        await Assert.That(contents.CommitCount).IsEqualTo(10);
        await Assert.That(contents.MayHaveMoreCommits).IsFalse();
        await Assert.That(contents.UnlinkedCommits).IsEqualTo(2);
        await Assert.That(contents.Groups.Select(g => g.Head.Id)).IsEquivalentTo([4101, 4110, 4124, 4139], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(contents.Groups[0].IsLinked).IsFalse();
        await Assert.That(contents.Groups[0].Children.Select(c => c.Id)).IsEquivalentTo([4102, 4130], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(contents.Groups[1].IsLinked).IsTrue();
        await Assert.That(contents.Groups[1].Children.Select(c => c.Id)).IsEquivalentTo([4111, 4112], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(contents.WorkItemCount).IsEqualTo(7);
        // Five older-line patches in its window (v2.6.5, v2.6.6, v2.7.1, v2.6.7, v2.6.8), all read: more than the four of
        // before. Only v2.7.1 released a fix first (4103), so v2.8.0 carries the port of one fix.
        await Assert.That(contents.EarlierPatchesChecked).IsEqualTo(5);
        await Assert.That(contents.EarlierPatchesNotChecked).IsEqualTo(0);
        await Assert.That(contents.PortCount).IsEqualTo(1);
        await Assert.That(ReleaseDetailViewModel.EarlierText(contents)).IsEqualTo(
            "Also carries the port of 1 fix that an older line released first. Checked against 5 patches of older lines tagged in its window.");
        var earlier = contents.ReleasedEarlier.Single();
        await Assert.That(earlier.Tag.Name).IsEqualTo("v2.7.1");
        await Assert.That(ReleaseDetailViewModel.EarlierText(contents with { ReleasedEarlier = [earlier with { WorkItemIds = [4103, 4104, 4105] }] }))
            .StartsWith("Also carries the ports of 3 fixes that older lines released first. ");
        await Assert.That(earlier.WorkItemIds).IsEquivalentTo([4103]);
    }

    [Test]
    public async Task A_range_between_tags_is_read_once_and_a_branchs_every_time()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var loader = new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        var tagged = VersionRanges.Of(new VersionNumber(2, 8, 0), data.Tags)!;
        var main = VersionRanges.NextOnMain(data.Tags, fixtures.Connection.Profile.Versioning!)!;

        var first = await loader.RunAsync(data, tagged, CancellationToken.None);
        var before = fixtures.Requests.Count;
        var again = await loader.RunAsync(data, tagged, CancellationToken.None);
        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(loader.IsKept(tagged)).IsTrue();
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);

        await loader.RunAsync(data, main, CancellationToken.None);
        var afterMain = fixtures.Requests.Count;
        await loader.RunAsync(data, main, CancellationToken.None);
        await Assert.That(loader.IsKept(main)).IsFalse();
        await Assert.That(fixtures.Requests.Count - afterMain).IsEqualTo(afterMain - before);
    }

    [Test]
    public async Task The_range_is_sent_older_end_as_item_version_and_newer_as_compare_version()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var loader = new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        var main = VersionRanges.NextOnMain(data.Tags, fixtures.Connection.Profile.Versioning!)!;

        await loader.RunAsync(data, main, CancellationToken.None);

        var range = fixtures.Capture.Bodies.First(b => b.Uri.Contains("/commitsbatch?", StringComparison.Ordinal) && b.Uri.Contains("$top=1001", StringComparison.Ordinal));
        await Assert.That(range.Body).Contains($"\"itemVersion\":{{\"version\":\"{data.Tags[0].CommitId}\",\"versionType\":\"commit\"}}");
        await Assert.That(range.Body).Contains("\"compareVersion\":{\"version\":\"main\",\"versionType\":\"branch\"}");
    }

    [Test]
    public async Task The_artifact_uris_name_the_project_and_repository_by_id()
    {
        using var fixtures = new DefaultFixtures();
        var data = await LoadVersionTags.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var loader = new LoadVersionContents(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        await loader.RunAsync(data, VersionRanges.Of(new VersionNumber(2, 8, 0), data.Tags)!, CancellationToken.None);

        var query = fixtures.Capture.Bodies.Single(b => b.Uri.Contains("/_apis/wit/artifacturiquery", StringComparison.Ordinal));
        await Assert.That(query.Body).Contains("vstfs:///Git/Commit/5a3c1e00-0000-4000-8000-000000000101%2F5a3c1e00-0000-4000-8000-000000000501%2F");
        // The ten commits of the range, the two of v2.7.1's and the one the line 2.6 patches answer (each commit once).
        await Assert.That(query.Body.Split("vstfs:///Git/Commit/").Length - 1).IsEqualTo(13);
    }

    [Test]
    public async Task A_cut_range_says_so_and_without_the_repositorys_id_only_counts_commits()
    {
        var commits = string.Join(',', Enumerable.Range(0, LoadVersionContents.MaxCommits + 1).Select(i => $$"""{ "commitId": "{{Sample.Id($"c{i}")}}" }"""));
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/git/repositories/orders-api/commitsbatch", $$"""{ "count": 1001, "value": [ {{commits}} ] }""");
        using var http = new HttpClient(routes);
        var connection = new ActiveConnection(
            new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            DefaultFixtures.Me,
            new ConnectionProfile(Versioning: new VersioningSettings("orders-api", Sample.Pattern)));
        using var store = DevOpsDeck.App.Shared.Sync.SqliteSnapshotStore.InMemory();
        var tags = new[] { Sample.Tag("v1.0.0", "2026-12-01"), Sample.Tag("v1.0.1", "2026-12-02") };
        var data = new ReleaseData([], tags, null, false, ReleaseData.CurrentVersion);

        var contents = await new LoadVersionContents(connection, store, TimeProvider.System)
            .RunAsync(data, VersionRanges.Of(new VersionNumber(1, 0, 1), tags)!, CancellationToken.None);

        await Assert.That(contents.CommitCount).IsEqualTo(LoadVersionContents.MaxCommits);
        await Assert.That(contents.MayHaveMoreCommits).IsTrue();
        await Assert.That(contents.Groups).IsEmpty();
        await Assert.That(contents.Note).Contains("orders-api was not found");
        await Assert.That(routes.Requests.Count).IsEqualTo(1);
        await Assert.That(routes.Requests[0].RequestUri!.Query).Contains("$top=1001");
    }

    [Test]
    public async Task Older_patches_past_the_cap_are_counted_as_not_checked_never_left_out_silently()
    {
        // v1.1.0's window (after v1.0.0, up to it) holds the cap's number of v1.0.x patches and two more.
        var patches = Enumerable.Range(1, LoadVersionContents.MaxEarlierPatches + 2)
            .Select(i => Sample.Tag($"v1.0.{i}", $"2026-12-{i + 1:00}"))
            .ToList();
        VersionTag[] tags = [Sample.Tag("v1.0.0", "2026-12-01"), .. patches, Sample.Tag("v1.1.0", "2026-12-28")];
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/git/repositories/orders-api/commitsbatch", $$"""{ "count": 1, "value": [ { "commitId": "{{Sample.Id("c")}}" } ] }""");
        using var http = new HttpClient(routes);
        var connection = new ActiveConnection(
            new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            DefaultFixtures.Me,
            new ConnectionProfile(Versioning: new VersioningSettings("orders-api", Sample.Pattern)));
        using var store = DevOpsDeck.App.Shared.Sync.SqliteSnapshotStore.InMemory();
        var data = new ReleaseData([], tags, null, false, ReleaseData.CurrentVersion);

        var contents = await new LoadVersionContents(connection, store, TimeProvider.System)
            .RunAsync(data, VersionRanges.Of(new VersionNumber(1, 1, 0), tags)!, CancellationToken.None);

        // The range and the cap's number of patches: one request each.
        await Assert.That(routes.Requests.Count).IsEqualTo(1 + LoadVersionContents.MaxEarlierPatches);
        await Assert.That(contents.EarlierPatchesChecked).IsEqualTo(LoadVersionContents.MaxEarlierPatches);
        await Assert.That(contents.EarlierPatchesNotChecked).IsEqualTo(2);
        await Assert.That(ReleaseDetailViewModel.EarlierText(contents)).EndsWith(
            $"Not checked: 2 past the {LoadVersionContents.MaxEarlierPatches} read. A fix one of them released may be listed here as new.");
    }

    [Test]
    public async Task A_patch_with_no_range_and_an_undated_one_are_counted_and_an_undated_window_says_it_is_not_known()
    {
        // v2.1.0's window (after v2.0.0, up to it) holds v1.9.3, whose line has no other tag (no range), and v2.0.1;
        // v2.0.2 has no date read but its line has dated tags, so it could be in the window.
        VersionTag[] tags =
        [
            Sample.Tag("v2.0.0", "2026-12-01"), Sample.Tag("v1.9.3", "2026-12-03"), Sample.Tag("v2.0.1", "2026-12-04"),
            Sample.Tag("v2.0.2"), Sample.Tag("v2.1.0", "2026-12-14"),
        ];
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/git/repositories/orders-api/commitsbatch", $$"""{ "count": 1, "value": [ { "commitId": "{{Sample.Id("c")}}" } ] }""");
        using var http = new HttpClient(routes);
        var connection = new ActiveConnection(
            new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            DefaultFixtures.Me,
            new ConnectionProfile(Versioning: new VersioningSettings("orders-api", Sample.Pattern)));
        using var store = DevOpsDeck.App.Shared.Sync.SqliteSnapshotStore.InMemory();
        var data = new ReleaseData([], tags, null, false, ReleaseData.CurrentVersion);
        var loader = new LoadVersionContents(connection, store, TimeProvider.System);

        var contents = await loader.RunAsync(data, VersionRanges.Of(new VersionNumber(2, 1, 0), tags)!, CancellationToken.None);

        // Before: v1.9.3 skipped and v2.0.2 ignored, "Checked against 1 patch" and nothing more.
        await Assert.That(contents.Earlier).IsEqualTo(new EarlierCheck(1, 0, 1, 1, null));
        await Assert.That(ReleaseDetailViewModel.EarlierText(contents)).IsEqualTo(
            "Checked against 1 patch of older lines tagged in its window. Not checked: 1 with no tag before it to compare with, 1 with no date read, "
            + "which may be in it. A fix one of them released may be listed here as new.");

        // v2.0.0 with no date read: the window is not known. Before: no line at all, as if no patch fell in it.
        VersionTag[] undated = [Sample.Tag("v2.0.0"), Sample.Tag("v2.0.1", "2026-12-04"), Sample.Tag("v2.1.0", "2026-12-14")];
        using var other = DevOpsDeck.App.Shared.Sync.SqliteSnapshotStore.InMemory();
        var unknown = await new LoadVersionContents(connection, other, TimeProvider.System).RunAsync(data with { Tags = undated }, VersionRanges.Of(new VersionNumber(2, 1, 0), undated)!, CancellationToken.None);
        await Assert.That(ReleaseDetailViewModel.EarlierText(unknown)).IsEqualTo(
            "Older lines' patches were not checked: v2.0.0 has no date read, so the window they were tagged in is not known. A fix one of them released may be listed here as new.");
    }
}
