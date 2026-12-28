using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Releases;

/// <summary>
/// The Releases page over the default fixtures: a group per relevant sprint with its version and dates, the versions
/// as rows with a cell per environment, the selection through refreshes, the focus, the pane's links beside, the
/// contents read on demand (and their failure line), the palette's commands, the leases and the page's absence without
/// <c>versioning</c>.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ReleasesPageTests
{
    [Test]
    public async Task The_page_shows_each_sprints_line_with_its_dates_and_versions_in_order()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var groups = page.Board.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 22 · releasing · 2 days left · v2.7", "Sprint 23 · test · 5 days left · v2.8", "Sprint 24 · development · 14 days left · v2.9 expected"],
            CollectionOrdering.Matching);
        await Assert.That(groups[1].DatesLine).IsEqualTo("freeze Mon 14 Dec · w51 · Prod expected Mon 21 Dec · w52");
        await Assert.That(groups.Select(g => string.Join(" ", g.Rows.Select(r => r.Name)))).IsEquivalentTo(
            ["v2.7.1 v2.7.0 v2.7.2", "v2.8.0 v2.8.1", "v2.9.0"], CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.Heading)).IsEquivalentTo(["Sprint 22 · v2.7", "Sprint 23 · v2.8", "Sprint 24 · v2.9 expected"], CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.PhaseText!)).IsEquivalentTo(["releasing", "test", "development"], CollectionOrdering.Matching);
        // The calendar draws these three sprints, so their dates are not repeated on the groups.
        await Assert.That(groups.Any(g => g.ShowsDates)).IsFalse();

        // The hotfixes on line 2.6 (Sprint 21's, not shown): under the shown sprint they were tagged in, newest first;
        // those no deploy run went out from are folded into one line.
        await Assert.That(groups.Select(g => g.QuietText ?? "")).IsEquivalentTo(
            ["Show v2.6.3, no deploy run", "Show 4 hotfixes on older lines, no deploy run", ""], CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => string.Join(" ", g.HotfixRows.Select(r => r.Name)))).IsEquivalentTo(
            ["v2.6.4 v2.6.2 v2.6.1", "", ""], CollectionOrdering.Matching);
        ShowQuiet(page);
        await Assert.That(groups.Select(g => string.Join(" ", g.HotfixRows.Select(r => r.Name)))).IsEquivalentTo(
            ["v2.6.4 v2.6.3 v2.6.2 v2.6.1", "v2.6.8 v2.6.7 v2.6.6 v2.6.5", ""], CollectionOrdering.Matching);
        await Assert.That(groups.Select(g => g.HasMore)).IsEquivalentTo([false, false, false], CollectionOrdering.Matching);

        // The not-yet-tagged rows: the next patch on the release branch, the coming x.y.0 on main.
        var next = groups[2].Rows.Single();
        await Assert.That(next.IsNext).IsTrue();
        await Assert.That(next.Next!.Branch).IsEqualTo("main");
        await Assert.That(groups[0].Rows[2].Next!.Branch).IsEqualTo("release/2.7");
        await Assert.That(next.Cells).IsEmpty();

        // The next version on main: expected at Sprint 24's freeze.
        await Assert.That(next.Metadata).IsEqualTo("next · main since v2.8.0 · freeze Mon 28 Dec · w53");

        // The first row is selected; the page's subject is it.
        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(groups[0].Rows[0]);
        await Assert.That(page.SubjectName).IsEqualTo("v2.7.1");
        await Assert.That(page.Subject!.Ref).IsEqualTo(new ItemRef("version", "v2.7.1"));
    }

    [Test]
    public async Task Each_version_has_a_cell_per_environment_from_the_deployments()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        ShowQuiet(page);
        await Assert.That(page.Board.Environments).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);
        await Assert.That(page.Board.Headers.Select(h => h.Tone)).IsEquivalentTo(
            [DevOpsDeck.App.Shared.Design.BadgeTone.Orange, DevOpsDeck.App.Shared.Design.BadgeTone.Green, DevOpsDeck.App.Shared.Design.BadgeTone.Teal], CollectionOrdering.Matching);
        var rows = page.Board.VisibleRows();
        await Assert.That(Cells(rows, "v2.7.1")).IsEqualTo("deployed deployed failed");
        await Assert.That(Cells(rows, "v2.7.0")).IsEqualTo("deployed deployed deployed");
        await Assert.That(Cells(rows, "v2.8.0")).IsEqualTo("waiting for approval queued not deployed");
        // Prod went from v2.6.2 straight to v2.6.4 (run 9134): v2.6.3 was skipped there, and no run went out from it at all.
        await Assert.That(Cells(rows, "v2.6.4")).IsEqualTo("not deployed deployed not deployed");
        await Assert.That(rows.Single(r => r.Name == "v2.6.3").Cells.Select(c => c.State)).IsEquivalentTo(
            [ReleaseCellState.NotRun, ReleaseCellState.Skipped, ReleaseCellState.NotRun], CollectionOrdering.Matching);
        await Assert.That(rows.Single(r => r.Name == "v2.6.3").Cells[1].IsSkipped).IsTrue();
        await Assert.That(rows.Single(r => r.Name == "v2.6.3").Metadata).IsEqualTo("tagged Sat 28 Nov · no deploy run");
        await Assert.That(rows.Single(r => r.Name == "v2.6.7").Metadata).IsEqualTo("tagged Thu 10 Dec · no deploy run");
        await Assert.That(rows.Single(r => r.Name == "v2.6.4").RunNews).IsEqualTo(RunNews.Ran);
        // v2.8.0 waits and is queued: a run went out from it, though it deployed nowhere yet.
        await Assert.That(rows.Single(r => r.Name == "v2.8.0").RunNews).IsEqualTo(RunNews.Ran);

        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        var detail = page.Board.Detail;
        await Assert.That(detail.EnvironmentLines.Select(l => l.Environment)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);
        await Assert.That(detail.EnvironmentLines[0].Text).StartsWith("waiting for approval");
        await Assert.That(detail.EnvironmentLines[1].Text).StartsWith("queued");
        await Assert.That(detail.EnvironmentLines[2].Ran).IsFalse();
        // One link per environment it counts at: 9131 waits at Test and is queued for Prod.
        await Assert.That(detail.RunLinks.Items.Select(i => ((ItemLink)i.Value).Ref)).IsEquivalentTo(
            [new ItemRef(PipelinesFeature.RunItemKind, "9131"), new ItemRef(PipelinesFeature.RunItemKind, "9131")], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Without_deploy_targets_the_versions_show_without_cells_and_read_no_deployments()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false, withDeployments: false);
        using var test = fixtures.Services();
        using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Environments).IsEmpty();
        await Assert.That(page.Board.TargetLists).IsNull();
        await Assert.That(page.Board.VisibleRows().All(r => r.Cells.Count == 0)).IsTrue();
        await Assert.That(page.Board.Detail.HasEnvironments).IsFalse();
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/_apis/build/", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_refresh_keeps_the_selected_version_and_its_contents()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var picked = page.Board.Detail.Selected;
        var contents = page.Board.Detail.Contents;
        await Assert.That(contents).IsNotNull();

        await RefreshAsync(page.Board.Lists!.Source);
        await page.WhenLoadedAsync();

        await Assert.That(page.Board.Detail.Selected).IsSameReferenceAs(picked);
        await Assert.That(page.Board.Detail.Contents).IsSameReferenceAs(contents);
    }

    [Test]
    public async Task The_contents_are_read_for_the_selected_version_and_its_work_items_open_beside()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        var navigator = new RecordingNavigator();
        var panes = new PaneFocus { Opener = navigator };
        using var page = await OpenAsync(test, panes);

        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var detail = page.Board.Detail;
        await Assert.That(detail.ContentsSummary).IsEqualTo("7 work items · 10 commits");
        await Assert.That(detail.ReleasedEarlierText).IsEqualTo("Released earlier in v2.7.1: 4103");
        await Assert.That(detail.ContentsLoad.Error).IsNull();

        // The pane's links are the work items, in reading order; Enter opens the one under the cursor beside.
        await Assert.That(page.Links).IsSameReferenceAs(detail.Links);
        var refs = detail.Links.Items.Select(i => ((ItemLink)i.Value).Ref).ToList();
        await Assert.That(refs.All(r => r.Kind == "workitem")).IsTrue();
        await Assert.That(refs.Select(r => r.Id)).Contains("4110");
        await Assert.That(detail.Links.Move(1)).IsTrue();
        await Assert.That(detail.Links.OpenCurrent()).IsTrue();
        await Assert.That(navigator.OpenedBeside).IsEquivalentTo([refs[0]], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_contents_read_that_fails_shows_its_line_and_leaves_the_rest()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        fixtures.Capture.MapUri = uri => uri.Contains("/commitsbatch", StringComparison.Ordinal) && uri.Contains("top=1001", StringComparison.Ordinal)
            ? uri.Replace("/commitsbatch", "/commitsbatch-missing", StringComparison.Ordinal)
            : uri;
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();

        var detail = page.Board.Detail;
        await Assert.That(detail.ContentsLoad.Error).StartsWith("Could not load the version's contents");
        await Assert.That(detail.Contents).IsNull();
        await Assert.That(detail.Links.HasItems).IsFalse();
        await Assert.That(detail.EnvironmentLines.Count).IsEqualTo(3);
    }

    [Test]
    public async Task The_first_version_says_there_is_nothing_to_compare_it_with()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // v2.7.0 has v2.6.0 before it; the coming v2.9.0 is main since v2.8.0.
        await Assert.That(page.StartAction("select-version:v2.9.0")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Detail.Top.Attention!.Detail).IsEqualTo("Expected Mon 28 Dec · w53, at its sprint's freeze.\nBelow is what main has since v2.8.0.");
        await Assert.That(page.Board.Detail.Contents).IsNotNull();
        await Assert.That(page.Board.Detail.EnvironmentLines).IsEmpty();
    }

    [Test]
    public async Task Copy_and_open_act_on_the_selected_version_and_a_next_one_has_no_tag_to_copy()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await Assert.That(page.StartAction("copy-id")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Clipboard.Copied[^1]).IsEqualTo("v2.8.0");

        await Assert.That(page.StartAction("copy-link")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Clipboard.Copied[^1]).EndsWith("/_git/orders-api?version=GTv2.8.0");

        await Assert.That(page.StartAction("open")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/_git/orders-api?version=GTv2.8.0");

        await Assert.That(page.StartAction("select-version:v2.8.1")).IsTrue();
        await Assert.That(page.Board.Detail.CopyIdAction.UnavailableReason).IsEqualTo("v2.8.1 is not tagged yet, so it has no tag to copy.");
        await Assert.That(page.StartAction("copy-id")).IsFalse();
        await Assert.That(page.StartAction("open")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Launcher.Opened[^1].AbsoluteUri).EndsWith("/_git/orders-api?version=GBrelease%2F2.8");
    }

    [Test]
    public async Task The_selection_moves_across_the_groups_and_the_focus_goes_back_when_nothing_is_selected()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // Sprint 22's three rows and its three hotfixes with a deploy run, then Sprint 23's first.
        await Assert.That(page.MoveSelection(6)).IsSameReferenceAs(page.Board.Groups[1].Rows[0]);
        await Assert.That(page.SubjectName).IsEqualTo("v2.8.0");

        page.Panes.Focus(Pane.Detail);
        page.Board.Detail.Selection.Clear();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(page.Links).IsNull();
        await Assert.That(page.StartAction("select-version:v9.9.9")).IsFalse();
        await Assert.That(page.StartAction("select-versionx")).IsFalse();
    }

    [Test]
    public async Task The_sources_are_leased_only_while_the_page_is_shown()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Board.Lists).IsNotNull();
        await Assert.That(page.Board.TargetLists).IsNotNull();
        page.OnHidden();
        await Assert.That(page.Board.Lists).IsNull();
        await Assert.That(page.Board.TargetLists).IsNull();
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Groups.Count).IsEqualTo(3);
    }

    [Test]
    public async Task The_palette_lists_the_version_commands_and_its_work_items_beside_only_for_the_version_pane()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-version:v2.8.0")).IsTrue();
        await page.WhenLoadedAsync();
        var navigator = new RecordingNavigator();
        var context = new FeatureContext(test.Services, navigator);

        var commands = ReleasesFeature.SubjectCommands(context, page.SubjectContent!).ToList();
        await Assert.That(commands.Take(3).Select(c => c.Title)).IsEquivalentTo(
            ["Version: open in browser", "Version: copy id", "Version: copy link"], CollectionOrdering.Matching);
        var beside = commands.Skip(3).ToList();
        await Assert.That(beside.Count).IsEqualTo(page.Board.Detail.Links.Count);
        await Assert.That(beside[0].Title).StartsWith("Version: open ");
        await Assert.That(beside[0].Title).EndsWith(" beside");
        beside[0].Run();
        await Assert.That(navigator.OpenedBeside.Single().Kind).IsEqualTo("workitem");

        await Assert.That(ReleasesFeature.SubjectCommands(context, new object()).Any()).IsFalse();
    }

    [Test]
    public async Task Earlier_and_later_sprints_open_on_demand_and_a_long_line_shows_its_newest_five_first()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("select-version:v2.6.5")).IsTrue();
        await Assert.That(page.Board.Detail.Context).IsEqualTo("Sprint 23 · hotfix on v2.6");
        await Assert.That(page.Board.CanShowEarlier).IsTrue();
        await Assert.That(page.Board.CanShowLater).IsTrue();

        // As the buttons do (--action show-earlier-sprint, show-later-sprint); with nothing more to open, the action says so.
        await Assert.That(page.StartAction("show-earlier-sprint")).IsTrue();
        page.Board.ShowLaterCommand.Execute(null);
        await Assert.That(page.StartAction("show-later-sprint")).IsFalse();

        var groups = page.Board.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 21 · ended · v2.6", "Sprint 22 · releasing · 2 days left · v2.7", "Sprint 23 · test · 5 days left · v2.8",
             "Sprint 24 · development · 14 days left · v2.9 expected", "Sprint 25 · planned · v2.10 expected"], CollectionOrdering.Matching);
        await Assert.That(page.Board.CanShowEarlier).IsFalse();
        await Assert.That(page.Board.CanShowLater).IsFalse();
        await Assert.That(groups[0].DatesLine).IsEqualTo("ended Fri 27 Nov · w48 · freeze Mon 23 Nov · w48 · Prod expected Mon 30 Nov · w49");

        // Line 2.6 is on its own sprint again: its hotfixes leave the other groups, and the selection stays on v2.6.5.
        await Assert.That(groups.SelectMany(g => g.HotfixRows)).IsEmpty();
        await Assert.That(page.SubjectName).IsEqualTo("v2.6.5");
        await Assert.That(page.Board.Detail.Context).IsEqualTo("Sprint 21 · v2.6");

        // Nine tags: the newest five, the next patch, and "Show 4 older versions".
        await Assert.That(string.Join(" ", groups[0].Rows.Select(r => r.Name))).IsEqualTo("v2.6.8 v2.6.7 v2.6.6 v2.6.5 v2.6.4 v2.6.9");
        await Assert.That(groups[0].MoreText).IsEqualTo("Show 4 older versions");
        groups[0].ShowMoreOrFewerCommand.Execute(null);
        await Assert.That(groups[0].Rows.Count).IsEqualTo(10);
        await Assert.That(groups[0].HasMore).IsFalse();
        await Assert.That(page.Board.VisibleRows().Any(r => r.Name == "v2.6.0")).IsTrue();

        // A later expected line, not right after the newest x.y.0: its x.y.0 expected at its freeze, nothing to read yet.
        var later = groups[4].Rows.Single();
        await Assert.That(later.Metadata).IsEqualTo("next · expected Mon 11 Jan · w2, after v2.9.0");
        await Assert.That(page.StartAction("select-version:v2.10.0")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Detail.ContentsNote).IsEqualTo("Nothing to read yet: v2.10.0 has no commits to count until v2.9.0 is tagged.");
        await Assert.That(page.Board.Detail.Top.Attention!.Detail).IsEqualTo("Expected Mon 11 Jan · w2, at its sprint's freeze.\nIts commits are counted from v2.9.0 once that is tagged.");
    }

    [Test]
    public async Task What_was_opened_is_put_away_again_and_the_selection_follows()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var board = page.Board;
        var usual = board.Groups.Select(g => g.Title).ToList();
        await Assert.That((board.HideEarlierText, board.HideLaterText)).IsEqualTo((null, null));

        board.ShowEarlierCommand.Execute(null);
        board.ShowLaterCommand.Execute(null);
        await Assert.That((board.HideEarlierText, board.HideLaterText)).IsEqualTo(("Hide the earlier sprint", "Hide the later sprint"));

        // Fewer versions again; the selected one stays as it does when a newer one is tagged.
        var sprint21 = board.Groups[0];
        sprint21.ShowMoreOrFewerCommand.Execute(null);
        await Assert.That(sprint21.MoreText).IsEqualTo("Show fewer versions");
        await Assert.That(page.StartAction("select-version:v2.6.1")).IsTrue();
        sprint21.ShowMoreOrFewerCommand.Execute(null);
        await Assert.That(string.Join(" ", sprint21.Rows.Select(r => r.Name))).IsEqualTo("v2.6.8 v2.6.7 v2.6.6 v2.6.5 v2.6.4 v2.6.1 v2.6.9");
        await Assert.That(sprint21.MoreText).IsEqualTo("Show 3 older versions");

        // Hiding the earlier end leaves the later one. v2.6.1 is a hotfix of Sprint 22 again, still selected.
        board.HideEarlierCommand.Execute(null);
        await Assert.That(board.Groups.Select(g => g.Title)).IsEquivalentTo([.. usual, "Sprint 25 · planned · v2.10 expected"], CollectionOrdering.Matching);
        await Assert.That((board.CanShowEarlier, board.HideEarlierText, board.HideLaterText)).IsEqualTo((true, null, "Hide the later sprint"));
        await Assert.That(page.SubjectName).IsEqualTo("v2.6.1");

        // A selected version that goes with its sprint: the first row, as when a refresh takes one away.
        await Assert.That(page.StartAction("select-version:v2.10.0")).IsTrue();
        board.HideLaterCommand.Execute(null);
        await Assert.That(board.Groups.Select(g => g.Title)).IsEquivalentTo(usual, CollectionOrdering.Matching);
        await Assert.That(page.SubjectName).IsEqualTo("v2.7.1");

        board.ShowEarlierCommand.Execute(null);
        await Assert.That(board.Groups[0].Title).IsEqualTo("Sprint 21 · ended · v2.6");
    }

    [Test]
    public async Task A_release_whose_production_deploy_slipped_stays_marked_until_it_reaches_production()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        // 24 Dec: Sprint 23 ended on the 18th, past its 4 releasing days, and v2.8.0 is still only queued for Prod.
        using var test = fixtures.Services();
        test.Time.SetUtcNow(new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero));
        using var page = await OpenAsync(test);

        var groups = page.Board.Groups;
        await Assert.That(groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 23 · not on production yet · v2.8", "Sprint 24 · development · 4 days left · v2.9 expected"], CollectionOrdering.Matching);
        await Assert.That(groups[0].Note).StartsWith("v2.8 has not reached Prod: no deployment of v2.8.0 or a later version succeeded there");
        // The older lines' patches of its days (Sprint 22 is no longer shown): v2.7.1 and line 2.6's hotfixes.
        await Assert.That(string.Join(" ", groups[0].HotfixRows.Select(r => r.Name))).IsEqualTo("v2.7.1");
        await Assert.That(groups[0].QuietText).IsEqualTo("Show 4 hotfixes on older lines, no deploy run");
        await Assert.That(page.SubjectName).IsEqualTo("v2.8.0");
    }

    [Test]
    public async Task No_group_shows_until_the_deploy_targets_are_read_so_a_slipped_release_never_pops_in_above()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/_apis/build/builds", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        using var test = fixtures.Services();
        test.Time.SetUtcNow(new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero));
        test.Services.Connection.LoadSaved();
        using var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services, null);
        page.OnShown();
        await page.Board.Lists!.WhenLoadedAsync();

        // The sprints and tags are read, the deployments not: no group yet (before: Sprint 24 alone, selected, then Sprint
        // 23 popped in above it once the deployments came), and no "No sprint" line either.
        await Assert.That(page.Board.IsWaitingForDeployments).IsTrue();
        await Assert.That(page.Board.Groups).IsEmpty();
        await Assert.That(page.Board.ShowNoSprints).IsFalse();

        release.SetResult();
        await page.WhenLoadedAsync();
        await Assert.That(page.Board.Groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 23 · not on production yet · v2.8", "Sprint 24 · development · 4 days left · v2.9 expected"], CollectionOrdering.Matching);
        await Assert.That(page.SubjectName).IsEqualTo("v2.8.0");
        await Assert.That(page.Board.ProductionText).IsNull();
    }

    [Test]
    public async Task The_relevant_sprints_follow_the_same_clock_as_the_phases_when_nothing_was_read_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // Ten days on with no new data read; opening an earlier sprint works the board out again. Before, the relevant
        // sprints stayed the ones of the 14th while the phases were of the 24th: "Sprint 22 · ended" kept among them.
        test.Time.SetUtcNow(new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero));
        page.Board.ShowEarlierCommand.Execute(null);

        await Assert.That(page.Board.Groups.Select(g => g.Title)).IsEquivalentTo(
            ["Sprint 22 · ended · v2.7", "Sprint 23 · not on production yet · v2.8", "Sprint 24 · development · 4 days left · v2.9 expected"],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_version_behind_Show_more_can_be_selected_and_the_choice_to_show_all_outlives_the_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("show-earlier-sprint")).IsTrue();
        var sprint21 = page.Board.Groups[0];
        await Assert.That(sprint21.HasMore).IsTrue();

        // v2.6.1 is behind "Show 4 older versions": selecting it shows them. Before: false, nothing selected.
        await Assert.That(page.StartAction("select-version:v2.6.1")).IsTrue();
        await Assert.That(page.SubjectName).IsEqualTo("v2.6.1");
        await Assert.That(sprint21.HasMore).IsFalse();

        // The board keeps it by sprint: a group made again for Sprint 21 shows all too. Before, it was the group's own.
        var again = new ReleaseGroup(sprint21.SprintId, page.Board.Detail, page.Board.Headers, page.Board);
        await Assert.That(again.ShowsAll).IsTrue();
    }

    [Test]
    public async Task A_new_patch_does_not_push_the_selected_version_behind_Show_more()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        await Assert.That(page.StartAction("show-earlier-sprint")).IsTrue();
        var group = page.Board.Groups[0];
        // v2.6.4 is the fifth newest of line 2.6: the last one shown.
        await Assert.That(page.StartAction("select-version:v2.6.4")).IsTrue();
        await Assert.That(group.HasMore).IsTrue();

        // v2.6.10 is tagged: v2.6.4 is now the sixth. It stays shown (and selected) beside the newest five.
        var lists = page.Board.Lists!;
        var versioning = test.Services.Connection.Primary!.Profile.Versioning!;
        var tags = lists.Value!.Tags.Append(Sample.Tag("v2.6.10", "2026-12-14")).ToList();
        var sprint = new ReleaseSprint(lists.SprintDates.Single(d => d.Sprint.Name == "Sprint 21"), ReleasePhase.Ended, null, IsOpened: true);
        var section = ReleaseGroups.Build([sprint], lists.SprintVersions, tags, page.Board.Environments, VersionDeployments.None, versioning).Single();
        group.Update(section, versioning, new DateOnly(2026, 12, 14));

        await Assert.That(string.Join(" ", group.Rows.Select(r => r.Name))).IsEqualTo("v2.6.10 v2.6.8 v2.6.7 v2.6.6 v2.6.5 v2.6.4 v2.6.11");
        await Assert.That(page.SubjectName).IsEqualTo("v2.6.4");
    }

    [Test]
    public async Task The_page_exists_only_with_a_versioning_section()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var profile = fixtures.Connection.Profile;

        await Assert.That(ReleasesFeature.IsAvailable(fixtures.Connection)).IsTrue();
        await Assert.That(ReleasesFeature.IsAvailable(null)).IsFalse();
        var shell = new ShellBuilder();
        ReleasesFeature.Register(shell);
        var definition = shell.Registry.FindPage(ReleasesFeature.PageKey)!;
        await Assert.That(definition.Needs).IsEqualTo("a profile with a versioning section");
        await Assert.That(definition.AvailableFor(fixtures.Connection)).IsTrue();
        await Assert.That(profile.HasVersioning).IsTrue();
        await Assert.That(definition.AvailableFor(WithProfile(fixtures.Connection, profile with { Versioning = null }))).IsFalse();
    }

    private static string Cells(IReadOnlyList<ReleaseRowViewModel> rows, string name) =>
        string.Join(" ", rows.Single(r => r.Name == name).Cells.Select(c => c.Text));

    // Opens every group's hotfixes without a deploy run.
    private static void ShowQuiet(ReleasesViewModel page)
    {
        foreach (var group in page.Board.Groups.Where(g => g.QuietText is not null).ToList())
        {
            group.ToggleQuietCommand.Execute(null);
        }
    }

    // The same connection with another profile (only the profile is read).
    private static ActiveConnection WithProfile(ActiveConnection connection, DevOpsDeck.App.Shared.Profiles.ConnectionProfile profile) =>
        new(connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId, profile: profile);

    private static async Task<ReleasesViewModel> OpenAsync(TestServices test, PaneFocus? panes = null)
    {
        test.Services.Connection.LoadSaved();
        var page = new ReleasesViewModel(test.Services.Connection.Primary!, test.Services, panes);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    // Refreshes the source and waits until its value is applied (the loop parks again).
    private static async Task RefreshAsync<T>(SyncSource<T> source)
        where T : class
    {
        var parked = await source.ParkedAsync();
        var refreshed = source.ParkedAsync(parked.Number);
        source.RefreshNow();
        await refreshed;
    }
}
