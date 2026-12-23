using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// The row names its target branch only when it is not the repository's default: read from the pull request list when it
/// carries <c>defaultBranch</c>, else from the project's repositories (one request, kept a day), else "not main".
/// </summary>
public class RepositoryDefaultBranchesTests
{
    private const string RepositoriesCall = "_apis/git/repositories?";

    [Test]
    public async Task The_target_branch_shows_only_when_it_is_not_the_repositorys_default()
    {
        var develop = Snapshot.Sample() with { TargetBranch = "develop", RepositoryDefaultBranch = "develop" };
        var intoMain = Snapshot.Sample() with { TargetBranch = "main", RepositoryDefaultBranch = "develop" };
        var release = Snapshot.Sample() with { TargetBranch = "release/2026.12", RepositoryDefaultBranch = "main" };
        var cased = Snapshot.Sample() with { TargetBranch = "Develop", RepositoryDefaultBranch = "develop" };

        await Assert.That(PullRequestPresenter.TargetNote(develop)).IsEmpty();
        await Assert.That(PullRequestPresenter.TargetNote(intoMain)).IsEqualTo("→ main");
        await Assert.That(PullRequestPresenter.TargetNote(release)).IsEqualTo("→ release/2026.12");
        await Assert.That(PullRequestPresenter.TargetNote(cased)).IsEmpty();
    }

    [Test]
    public async Task Until_the_default_is_known_main_stands_for_it()
    {
        var main = Snapshot.Sample() with { TargetBranch = "main", RepositoryDefaultBranch = null };
        var develop = Snapshot.Sample() with { TargetBranch = "develop", RepositoryDefaultBranch = null };

        await Assert.That(PullRequestPresenter.TargetNote(main)).IsEmpty();
        await Assert.That(PullRequestPresenter.TargetNote(develop)).IsEqualTo("→ develop");
    }

    [Test]
    public async Task The_lists_read_the_repositories_once_and_mark_each_row_with_its_default()
    {
        using var fixtures = new DefaultFixtures();
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);

        var all = await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);
        await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, defaults, CancellationToken.None);
        await LoadPullRequests.ReviewingAsync(fixtures.Connection, defaults, CancellationToken.None);

        // search-indexer's default is develop: its pull requests into develop say nothing, into main say so.
        await Assert.That(RepositoryCalls(fixtures)).IsEqualTo(1);
        await Assert.That(all.Items.Single(p => p.Id == 4845).RepositoryDefaultBranch).IsEqualTo("develop");
        await Assert.That(PullRequestPresenter.TargetNote(all.Items.Single(p => p.Id == 4845))).IsEmpty();
        await Assert.That(PullRequestPresenter.TargetNote(all.Items.Single(p => p.Id == 4830))).IsEqualTo("→ main");
        await Assert.That(PullRequestPresenter.TargetNote(all.Items.Single(p => p.Id == 4846))).IsEqualTo("→ develop");
        await Assert.That(PullRequestPresenter.TargetNote(all.Items.Single(p => p.Id == 4821))).IsEmpty();
    }

    [Test]
    public async Task A_default_branch_in_the_list_needs_no_repositories_call()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("_apis/git/pullrequests?", StringComparison.Ordinal)
            ? body.Replace("\"webUrl\": \"https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/", "\"defaultBranch\": \"refs/heads/trunk\", \"webUrl\": \"https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/", StringComparison.Ordinal)
            : body;
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, defaults, CancellationToken.None);

        await Assert.That(RepositoryCalls(fixtures)).IsEqualTo(0);
        await Assert.That(list.Items.Select(p => p.RepositoryDefaultBranch ?? string.Empty).Distinct()).IsEquivalentTo(_trunk);
        await Assert.That(list.Items.Select(PullRequestPresenter.TargetNote).Distinct()).IsEquivalentTo(_intoMain);
    }

    [Test]
    public async Task The_stored_defaults_serve_a_restart_for_a_day()
    {
        using var fixtures = new DefaultFixtures();

        await LoadPullRequests.AllActiveAsync(fixtures.Connection, new RepositoryDefaultBranches(fixtures.Connection, fixtures.Snapshots, fixtures.Time), CancellationToken.None);
        fixtures.Time.Advance(TimeSpan.FromHours(23));
        var again = await LoadPullRequests.AllActiveAsync(fixtures.Connection, new RepositoryDefaultBranches(fixtures.Connection, fixtures.Snapshots, fixtures.Time), CancellationToken.None);
        var callsInADay = RepositoryCalls(fixtures);
        fixtures.Time.Advance(TimeSpan.FromHours(2));
        await LoadPullRequests.AllActiveAsync(fixtures.Connection, new RepositoryDefaultBranches(fixtures.Connection, fixtures.Snapshots, fixtures.Time), CancellationToken.None);

        await Assert.That(callsInADay).IsEqualTo(1);
        await Assert.That(again.Items.Single(p => p.Id == 4845).RepositoryDefaultBranch).IsEqualTo("develop");
        await Assert.That(RepositoryCalls(fixtures)).IsEqualTo(2);
    }

    [Test]
    public async Task A_repository_the_read_did_not_have_falls_back_to_main_and_is_read_again_after_an_hour()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains(RepositoriesCall, StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : body;
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);

        var first = await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);
        await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);
        var callsWithinTheHour = RepositoryCalls(fixtures);
        fixtures.Capture.MapBody = null;
        fixtures.Time.Advance(DailyList.MissingRetry);
        var later = await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);

        await Assert.That(callsWithinTheHour).IsEqualTo(1);
        await Assert.That(first.Items.Single(p => p.Id == 4845).RepositoryDefaultBranch).IsNull();
        await Assert.That(PullRequestPresenter.TargetNote(first.Items.Single(p => p.Id == 4845))).IsEqualTo("→ develop");
        await Assert.That(RepositoryCalls(fixtures)).IsEqualTo(2);
        await Assert.That(later.Items.Single(p => p.Id == 4845).RepositoryDefaultBranch).IsEqualTo("develop");
    }

    [Test]
    public async Task A_failed_read_leaves_the_list_as_it_was_and_falls_back_to_main()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.MapUri = uri => uri.Replace("/_apis/git/repositories?", "/_apis/git/repositories-unmapped?", StringComparison.Ordinal);
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);

        var list = await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);

        await Assert.That(list.Items.Count).IsEqualTo(21);
        await Assert.That(list.Items.All(p => p.RepositoryDefaultBranch is null)).IsTrue();
        await Assert.That(PullRequestPresenter.TargetNote(list.Items.Single(p => p.Id == 4845))).IsEqualTo("→ develop");
    }

    [Test]
    public async Task Details_of_a_selected_row_keep_its_default_branch()
    {
        using var fixtures = new DefaultFixtures();
        var defaults = RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync);
        var all = await LoadPullRequests.AllActiveAsync(fixtures.Connection, defaults, CancellationToken.None);

        var details = await LoadPullRequests.DetailsAsync(fixtures.Connection, all.Items.Single(p => p.Id == 4845), CancellationToken.None);

        await Assert.That(details.Snapshot.RepositoryDefaultBranch).IsEqualTo("develop");
    }

    private static readonly string[] _trunk = ["trunk"];

    private static readonly string[] _intoMain = ["→ main"];

    private static int RepositoryCalls(DefaultFixtures fixtures) =>
        fixtures.Requests.Count(r => r.Contains(RepositoriesCall, StringComparison.Ordinal) || r.EndsWith("_apis/git/repositories", StringComparison.Ordinal));
}
