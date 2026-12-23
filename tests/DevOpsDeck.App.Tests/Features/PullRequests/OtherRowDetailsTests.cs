using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// "Other" rows (drafts and pull requests I voted on) get no detail calls with the list; selecting one loads its
/// own (the pull request, threads, statuses, policy evaluations) once until the list's next refresh.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class OtherRowDetailsTests
{
    [Test]
    public async Task Other_rows_load_nothing_until_selected()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();

        await Assert.That(RequestsFor(fixtures, 4824)).IsEqualTo(0);
        await Assert.That(RequestsFor(fixtures, 4819)).IsEqualTo(0);
        var row = panel.Other.Single(r => r.Id == 4824);
        await Assert.That(row.Snapshot!.DetailsLoaded).IsFalse();
        await Assert.That(row.ChecksCount).IsEmpty();
        await Assert.That(PullRequestPresenter.SummaryBadges(row.Snapshot!).Select(b => b.Text)).Contains("Checks not loaded");
    }

    [Test]
    public async Task Selecting_an_other_row_loads_one_set_of_details_and_updates_the_row()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        var row = panel.Other.Single(r => r.Id == 4824);

        panel.Detail.Selected = row;
        await Assert.That(panel.Detail.IsLoadingDetails).IsTrue();
        await panel.Detail.DetailsLoaded;

        await Assert.That(panel.Detail.IsLoadingDetails).IsFalse();
        await Assert.That(panel.Detail.DetailsError).IsNull();
        await Assert.That(RequestsFor(fixtures, 4824)).IsEqualTo(5); // the pull request, threads, statuses, evaluations, work item links (commits wait for their tab)
        await Assert.That(RequestsFor(fixtures, 4819)).IsEqualTo(0);
        await Assert.That(row.Snapshot!.DetailsLoaded).IsTrue();
        await Assert.That(row.Snapshot.Group).IsEqualTo(PullRequestGroup.Other);
        await Assert.That(row.Status).IsEqualTo(StatusKind.Neutral); // a draft stays neutral
        await Assert.That(row.Snapshot.ChecksSummary).IsEqualTo(CheckState.Running);
        await Assert.That(row.Checks.Select(c => c.Name)).IsEquivalentTo(["billing-web CI"]);
        await Assert.That(row.ChecksCount).IsEqualTo("1");
        await Assert.That(PullRequestPresenter.SummaryBadges(row.Snapshot!).Select(b => b.Text)).Contains("Checks running");
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        // Auto-complete on it now gets the branch's merge strategy policy instead of the connection's default.
        var choice = MergeStrategyRules.Choose(row.Snapshot.Completion?.MergeStrategy, row.Snapshot.MergePolicy, PullRequestMergeStrategy.Rebase);
        await Assert.That(choice.Strategy).IsEqualTo(PullRequestMergeStrategy.Squash);
        await Assert.That(choice.Source).IsEqualTo(MergeStrategySource.BranchPolicy);
    }

    [Test]
    public async Task A_voted_row_shows_its_checks_and_comments_once_loaded()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        var row = panel.Other.Single(r => r.Id == 4819);
        var before = row.Badges;

        panel.Detail.Selected = row;
        await panel.Detail.DetailsLoaded;

        await Assert.That(row.Status).IsEqualTo(StatusKind.Succeeded);
        await Assert.That(row.Snapshot!.UnresolvedComments).IsNotNull();
        await Assert.That(row.Badges).IsNotEquivalentTo(before);
        await Assert.That(PullRequestPresenter.SummaryBadges(row.Snapshot!).Select(b => b.Text)).Contains("Checks passed");
    }

    [Test]
    public async Task Selecting_it_again_loads_nothing_more()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        var draft = panel.Other.Single(r => r.Id == 4824);
        var voted = panel.Other.Single(r => r.Id == 4819);

        panel.Detail.Selected = draft;
        await panel.Detail.AllLoaded;
        panel.Detail.Selected = voted;
        await panel.Detail.AllLoaded;
        panel.Detail.Selected = panel.NeedsMyReview[0];
        panel.Detail.Selected = draft;
        await panel.Detail.AllLoaded;

        await Assert.That(panel.Detail.IsLoadingDetails).IsFalse();
        await Assert.That(RequestsFor(fixtures, 4824)).IsEqualTo(5); // the pull request, threads, statuses, evaluations, work item links (commits wait for their tab)
        await Assert.That(RequestsFor(fixtures, 4819)).IsEqualTo(5);
        await Assert.That(draft.Snapshot!.DetailsLoaded).IsTrue();
    }

    [Test]
    public async Task A_failed_load_shows_in_the_detail_pane_and_leaves_the_row_as_it_was()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();
        var row = panel.Other.Single(r => r.Id == 4819);
        var before = row.Snapshot;
        fixtures.Capture.MapUri = uri => uri.Contains("pullRequests/4819/statuses", StringComparison.Ordinal)
            ? uri.Replace("4819/statuses", "4819/missing", StringComparison.Ordinal)
            : uri;

        panel.Detail.Selected = row;
        await panel.Detail.DetailsLoaded;

        await Assert.That(panel.Detail.DetailsError).IsNotNull();
        await Assert.That(panel.Detail.DetailsError!).Contains("Could not load the checks");
        await Assert.That(panel.Detail.IsLoadingDetails).IsFalse();
        await Assert.That(row.Snapshot).IsSameReferenceAs(before);
        await Assert.That(row.Snapshot!.DetailsLoaded).IsFalse();

        // Another row clears the error.
        panel.Detail.Selected = panel.NeedsMyReview[0];
        await Assert.That(panel.Detail.DetailsError).IsNull();
    }

    [Test]
    public async Task The_select_other_action_opens_other_and_waits_for_the_rows_details()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new PullRequestsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        await Assert.That(page.StartAction(PullRequestPanel.SelectOtherAction)).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(page.Panel.IsOtherExpanded).IsTrue();
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4824);
        await Assert.That(page.Panel.Detail.Selected.Snapshot!.DetailsLoaded).IsTrue();
        await Assert.That(page.Panel.Detail.IsLoadingDetails).IsFalse();
    }

    [Test]
    public async Task A_refresh_keeps_the_selected_rows_details_until_they_load_again_and_drops_the_others()
    {
        var now = new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero);
        var listed = Snapshot.Sample() with { Id = 4819, Group = PullRequestGroup.Other, DetailsLoaded = false, Checks = [], ChecksSummary = CheckState.None };
        var detailed = listed with
        {
            DetailsLoaded = true,
            Checks = [new CheckSnapshot("orders-api CI", CheckState.Succeeded, "Required")],
            ChecksSummary = CheckState.Succeeded,
            UnresolvedComments = 2,
        };

        var selected = new PullRequestRowViewModel(4819) { KeepDetailsOnRefresh = true };
        selected.Update(listed, now);
        await Assert.That(selected.NeedsDetails).IsTrue();
        selected.ApplyDetails(detailed, now);
        await Assert.That(selected.NeedsDetails).IsFalse();

        selected.Update(listed, now);
        await Assert.That(selected.Snapshot!.DetailsLoaded).IsTrue();
        await Assert.That(selected.Snapshot.ChecksSummary).IsEqualTo(CheckState.Succeeded);
        await Assert.That(selected.DetailsOutdated).IsTrue();
        await Assert.That(selected.NeedsDetails).IsTrue();

        var other = new PullRequestRowViewModel(4819);
        other.Update(listed, now);
        other.ApplyDetails(detailed, now);
        other.Update(listed, now);
        await Assert.That(other.Snapshot!.DetailsLoaded).IsFalse();
        await Assert.That(other.DetailsOutdated).IsFalse();
        await Assert.That(other.NeedsDetails).IsTrue();
    }

    // Requests about one pull request: the pull request itself, its threads and statuses, and its policy evaluations.
    private static int RequestsFor(DefaultFixtures fixtures, int id) =>
        fixtures.Requests.Count(r => !r.StartsWith("PUT", StringComparison.Ordinal)
            && (r.Contains($"/{id}", StringComparison.Ordinal) || r.Contains($"%2F{id}", StringComparison.OrdinalIgnoreCase)));
}
