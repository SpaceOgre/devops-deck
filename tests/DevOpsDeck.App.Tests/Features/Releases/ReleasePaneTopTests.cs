using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>What a version's pane shows above its contents, and how the contents hang under each other.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ReleasePaneTopTests
{
    [Test]
    public async Task One_that_failed_somewhere_says_so_first_and_its_run_opens_beside()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var navigator = new RecordingNavigator();
        using var page = await OpenAsync(test, new PaneFocus { Opener = navigator });
        var pane = await SelectAsync(page, "v2.7.1");

        await Assert.That(pane.Context).IsEqualTo("Sprint 22 · v2.7");
        await Assert.That(pane.Top.Tagged).IsEqualTo("Tagged Wed 9 Dec 15:20 UTC");
        await Assert.That(pane.Top.TagKind).IsEqualTo("A lightweight tag");
        await Assert.That(pane.Top.Commit).IsEqualTo("1dcb83f2");
        await Assert.That(pane.Top.Attention).IsEqualTo(new PaneAttention(StatusKind.Failed, "In Prod, but failed on Demo", "Fri 11 Dec 16:20 UTC"));
        await Assert.That(pane.EnvironmentLines.Select(l => $"{l.Environment}: {l.Text}, {l.Note}")).IsEquivalentTo(
            ["Test: deployed, Wed 9 Dec 08:30 UTC", "Prod: deployed, Fri 11 Dec 16:02 UTC", "Demo: failed, Fri 11 Dec 16:20 UTC"], CollectionOrdering.Matching);

        // The box's run and each fact's: opened with nothing read here.
        var before = fixtures.Requests.Count;
        await Assert.That(pane.Top.FailedRun).IsSameReferenceAs(pane.EnvironmentLines[2].Run);
        await pane.RunLinks.OpenAsync(pane.Top.FailedRun!);
        await pane.RunLinks.OpenAsync(pane.EnvironmentLines[0].Run!);
        await Assert.That(navigator.OpenedBeside.Select(r => r.ToString()).Distinct()).IsEquivalentTo([((ItemLink)pane.Top.FailedRun!.Value).Ref.ToString()]);
        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task One_that_waits_is_not_tagged_or_went_nowhere_says_that_and_offers_no_run()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        (string Name, PaneAttention? Box)[] cases =
        [
            ("v2.8.0", new(StatusKind.Waiting, "Waits for approval on Test", "Since Mon 14 Dec 06:20 UTC")),
            ("v2.7.0", null),
            ("v2.6.7", new(StatusKind.Neutral, "No deploy run went out from it", "The runs read reach back to its tag.")),
            ("v2.8.1", new(StatusKind.Neutral, "Not tagged yet", "Below is what release/2.8 has since v2.8.0.")),
            ("v2.9.0", new(StatusKind.Neutral, "Not tagged yet", "Expected Mon 28 Dec · w53, at its sprint's freeze.\nBelow is what main has since v2.8.0.")),
        ];
        foreach (var (name, box) in cases)
        {
            var pane = await SelectAsync(page, name);
            await Assert.That(pane.Top.Attention).IsEqualTo(box).Because(name);
            await Assert.That(pane.Top.FailedRun).IsNull().Because(name);
        }

        // A next version has no tag, so none of its facts.
        var next = page.Board.Detail;
        await Assert.That((next.Top.Tagged, next.Top.TagKind, next.Top.Commit)).IsEqualTo((null, null, null));
        await Assert.That(next.EnvironmentLines).IsEmpty();
    }

    [Test]
    public async Task The_box_puts_what_failed_before_what_waits_and_names_each_of_several()
    {
        var row = Row();
        EnvironmentLine[] lines =
        [
            Line("A", ReleaseCellState.Failed, "Mon"), Line("B", ReleaseCellState.Failed, "Tue"), Line("C", ReleaseCellState.Waiting, "Wed"),
        ];
        await Assert.That(ReleaseAttention.Of(row, lines, null)).IsEqualTo(
            new PaneAttention(StatusKind.Failed, "Failed on A and B", "A: Mon\nB: Tue\nWaits for approval on C"));
        await Assert.That(ReleaseAttention.Of(row, [lines[2], Line("D", ReleaseCellState.Waiting, "Thu")], null)).IsEqualTo(
            new PaneAttention(StatusKind.Waiting, "Waits for approval on C and D"));

        // The runs read that do not reach back: nothing is claimed.
        await Assert.That(ReleaseAttention.Of(Row(RunNews.OutsideRunsRead), [], new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero))).IsEqualTo(
            new PaneAttention(StatusKind.Neutral, "No deploy run among the runs read", "They reach back to Mon 30 Nov · w49 only."));
        await Assert.That(ReleaseAttention.Of(Row(RunNews.OutsideRunsRead), [], null)!.Detail).IsEqualTo("On some environment none was read.");
        await Assert.That(ReleaseAttention.Of(Row(RunNews.NotYet), [], null)).IsEqualTo(new PaneAttention(StatusKind.Neutral, "No deploy run yet"));
        await Assert.That(ReleaseAttention.Of(Row(), [], null)).IsNull();

        static EnvironmentLine Line(string name, ReleaseCellState state, string when) => new(name, state, StatusKind.Neutral, when);

        static ReleaseRowViewModel Row(RunNews news = RunNews.Ran)
        {
            var made = new ReleaseRowViewModel("v1.0.0");
            made.Update(new ReleaseEntry(Sample.Tag("v1.0.0", "2026-12-01"), [], null, news), "Sprint 1", new VersioningSettings("orders-api", Sample.Pattern));
            return made;
        }
    }

    [Test]
    public async Task Every_action_is_in_More_with_the_browser_last()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.8.1");

        await Assert.That(pane.Top.More.Select(m => m.Name!)).IsEquivalentTo(
            [ReleaseActions.CopyId.Name, ReleaseActions.CopyLink.Name, ReleaseActions.Open.Name], CollectionOrdering.Matching);
        await Assert.That(pane.Top.More.Select(m => m.Name!).Order()).IsEquivalentTo(ReleaseActions.All.Select(a => a.Name).Order(), CollectionOrdering.Matching);
        await Assert.That(pane.Top.More[^1].Text).IsEqualTo("Open in browser");
        await Assert.That(pane.Top.More[0].Reason).IsEqualTo("v2.8.1 is not tagged yet, so it has no tag to copy.");
    }

    [Test]
    public async Task Its_time_stands_out_after_a_read_that_failed()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.0");
        await Assert.That(pane.Top.IsReadOld).IsFalse();
        var said = 0;
        pane.Top.PropertyChanged += (_, e) => said += e.PropertyName == nameof(ReleasePaneTop.IsReadOld) ? 1 : 0;

        // The contents.
        fixtures.Capture.MapUri = uri => uri.Replace("/commitsbatch", "/commitsbatch-missing", StringComparison.Ordinal);
        await Assert.That((await SelectAsync(page, "v2.8.0")).Top.IsReadOld).IsTrue();
        await Assert.That(said).IsGreaterThan(0);

        // The versions.
        await SelectAsync(page, "v2.7.0");
        fixtures.Capture.MapUri = uri => uri.Replace("/refs?", "/refs-missing?", StringComparison.Ordinal);
        page.Board.Refresh();
        await test.Services.Sync.WhenSettledAsync();
        await Assert.That(page.Board.Lists!.Error).IsNotNull();
        await Assert.That(pane.Top.IsReadOld).IsTrue();
    }

    [Test]
    public async Task What_hangs_under_what_is_shown_by_its_place_and_said_in_the_tooltip()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.1");

        var links = pane.Links.Items.Select(i => (ItemLink)i.Value).ToList();
        await Assert.That(links.Select(l => (l.IsUnder ? ">" : string.Empty) + l.Ref.Id)).IsEquivalentTo(
            ["4101", ">4102", ">4103", ">4130", "4110", ">4111", ">4112", "4124", "4139"], CollectionOrdering.Matching);
        await Assert.That(links[1].Note).IsEqualTo("Closed");
        await Assert.That(links[1].ToolTip).IsEqualTo("Task 4102: Write the CSV writer, under User Story 4101 (Closed). Opens beside; Ctrl+click opens it in the browser.");
        await Assert.That(links[0].Note).IsEqualTo("Ready to verify · heads those under it");
        await Assert.That(pane.ContentsSummary).IsEqualTo("8 work items · 10 commits");
        await Assert.That(pane.UnlinkedText).IsEqualTo("2 commits are linked to no work item.");
    }

    [Test]
    public async Task The_teams_own_levels_say_what_hangs_under_what_once_they_are_known_with_only_the_new_heads_read()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pane = await SelectAsync(page, "v2.7.1");
        var connection = page.Board.Connection;
        var items = pane.Contents!.WorkItemCount;
        var before = fixtures.Requests.Count;

        // A team whose requirement level is another type: nothing here hangs under a story any more.
        TeamBacklog.Remember(connection, new TeamBacklog(["Order line"], ["Task"], null, "Sample Project", null, []));
        await SelectAsync(page, "v2.7.0");
        var other = fixtures.Requests.Count;
        await SelectAsync(page, "v2.7.1");

        await Assert.That(pane.Contents!.Groups.All(g => g.Children.Count == 0 && g.IsLinked)).IsTrue();
        await Assert.That(pane.Contents.WorkItemCount).IsEqualTo(items);
        await Assert.That(pane.Links.Items.Any(i => ((ItemLink)i.Value).IsUnder)).IsFalse();
        await Assert.That(fixtures.Requests.Skip(other).Any(r => r.Contains("commitsbatch", StringComparison.Ordinal))).IsFalse();
        await Assert.That(other).IsGreaterThan(before);

        // Known now: selecting it again reads nothing.
        await SelectAsync(page, "v2.7.0");
        var known = fixtures.Requests.Count;
        await SelectAsync(page, "v2.7.1");
        await Assert.That(fixtures.Requests.Count).IsEqualTo(known);
    }

    [Test]
    public async Task Work_items_that_are_not_shown_to_me_are_counted_under_the_list()
    {
        LinkedWorkItem[] none = [];
        await Assert.That(VersionContentsRules.NotShown([1], none)).IsEqualTo("1 work item of these commits could not be read: deleted, or not shown to you.");
        await Assert.That(VersionContentsRules.NotShown([], none)).IsNull();
    }

    [Test]
    public async Task Without_deploy_targets_there_is_no_fact_and_no_box_about_runs()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false, withDeployments: false);
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        foreach (var name in new[] { "v2.8.0", "v2.7.1", "v2.6.7" })
        {
            var pane = await SelectAsync(page, name);
            await Assert.That(pane.EnvironmentLines).IsEmpty();
            await Assert.That(pane.Top.Attention).IsNull();
            await Assert.That(pane.Top.IsReadOld).IsFalse();
        }
    }

    private static async Task<ReleaseDetailViewModel> SelectAsync(ReleasesViewModel page, string name)
    {
        await Assert.That(page.StartAction("select-version:" + name)).IsTrue();
        await page.WhenLoadedAsync();
        return page.Board.Detail;
    }

    private static async Task<ReleasesViewModel> OpenAsync(TestServices test, PaneFocus? panes = null)
    {
        test.Services.Connection.LoadSaved();
        var page = new ReleasesViewModel(test.Services.Connection.Current!, test.Services, panes);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
