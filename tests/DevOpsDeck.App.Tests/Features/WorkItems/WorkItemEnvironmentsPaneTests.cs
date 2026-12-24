using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The work item pane's Environments section on the default fixtures (and the team's rule): story 4131's
/// links checked against what runs on Test, Prod and Demo, the disagreement with its fields, the link cursor, the leases
/// and what it reads; and one test per fixture case (a hotfix with its port, an open follow-up, a feature branch, a change
/// not tagged yet with a merge commit link, a change on its way in a deployment waiting for approval).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class WorkItemEnvironmentsPaneTests
{
    [Test]
    public async Task Story_4131_is_on_Test_and_Prod_not_on_Demo_and_its_Demo_field_disagrees()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4131);
        var section = board.Detail.Environments;

        await Assert.That(section.IsShown).IsTrue();
        await Assert.That(section.Columns.Select(c => $"{c.Environment} {c.Summary}")).IsEquivalentTo(
            ["Test on", "Prod on", "Demo off"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
        [
            "!4785 merged into release/2.7 · first in v2.7.1",
            "!4787 port to main · open: not merged yet",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Rows[0].Cells.Select(c => c.State)).IsEquivalentTo(
            [EnvironmentCellState.In, EnvironmentCellState.In, EnvironmentCellState.Coming], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // The table looks at the versioned repository's pull requests (the abandoned one and !77 in another project are
        // under Pull requests, with their state); the commits are not changes: one quiet line, never a cell.
        await Assert.That(section.LooksAt).IsEqualTo("Looks at 2 of 4 pull requests: the merged and open ones in orders-api. All 4 are under Pull requests.");
        await Assert.That(section.AlsoLinked).IsEqualTo("Also linked, not counted: commit c41310b2, commit b41010c3 (another repository).");
        // Test first ran v2.7.1 in run 9115 (20261209.0), before Prod's 9119; on Demo the hotfix v2.7.2 is queued and holds it.
        await Assert.That(section.Overall).IsEqualTo("On Test (since v2.7.1, run 20261209.0) and Prod (since v2.7.1, run 20261209.1). Not on Demo. On its way to Demo: v2.7.2, queued, contains !4785.");
        await Assert.That(section.Disagreements.Select(d => d.Note)).IsEquivalentTo(
            ["The work item says it is on Demo since v2.7.1, but the live check finds it is not there. (Custom.OnDemo)"]);
        await Assert.That(section.Notes).IsEquivalentTo(
            ["1 git link is not a pull request or commit link (a branch link, say), so it is not counted."], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Task_4132_a_hotfix_is_on_Test_and_Prod_while_its_port_waits_for_the_next_minor_version()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4132);
        var section = board.Detail.Environments;

        await Assert.That(section.Columns.Select(c => $"{c.Environment} {c.Summary}")).IsEquivalentTo(
            ["Test on", "Prod on", "Demo off"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
        [
            "!4771 merged into release/2.7 · first in v2.7.1",
            "!4772 port to main · goes out with v2.9.0",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Overall).IsEqualTo(
            "On Test (since v2.7.1, run 20261209.0) and Prod (since v2.7.1, run 20261209.1). Not on Demo. On its way to Demo: v2.7.2, queued, contains !4771. !4772 ports it to main and is not tagged yet: v2.9.0, expected at the code freeze Mon 28 Dec.");
        await Assert.That(section.Overall).DoesNotContain("Partly");
        await Assert.That(section.Disagreements).IsEmpty();
        await Assert.That(section.Rows[1].Cells[0].ToolTip).Contains("A port to main: it goes out with v2.9.0");
    }

    [Test]
    public async Task Bug_4139_with_an_open_follow_up_is_pending_and_its_field_does_not_disagree()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4139);
        var section = board.Detail.Environments;

        await Assert.That(section.Columns.Select(c => $"{c.Environment} {c.Summary}")).IsEquivalentTo(
            ["Test pending", "Prod pending", "Demo off"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
        [
            "!4773 merged into release/2.7 · first in v2.7.1",
            "!4774 open into release/2.7: not merged yet",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Overall).IsEqualTo(
            "What is merged into release/2.7 is on Test and Prod, but !4774 into it is still open, so it is not all there yet. Not on Demo. On its way to Demo: v2.7.2, queued, contains !4773.");
        await Assert.That(section.Disagreements).IsEmpty();
    }

    [Test]
    public async Task Task_4134_merged_into_a_feature_branch_counts_nowhere_and_asks_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4134);
        var section = board.Detail.Environments;

        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
            ["!4775 not in main yet · merged into feature/archive-search"]);
        await Assert.That(section.Rows[0].HasCells).IsFalse();
        await Assert.That(section.Columns.All(c => c.Summary.Length == 0)).IsTrue();
        await Assert.That(section.Overall).IsEqualTo("No pull request of it is merged into main or a release branch yet, so it is on no environment.");
        await Assert.That(section.Disagreements).IsEmpty();
        await Assert.That(section.Answer!.Requests).IsEqualTo(0);
    }

    [Test]
    public async Task Task_4130_is_not_tagged_yet_and_its_merge_commit_link_is_not_counted_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4130);
        var section = board.Detail.Environments;

        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
            ["!4776 merged into main · not tagged yet · v2.9.0, expected at the code freeze Mon 28 Dec"]);
        await Assert.That(section.AlsoLinked).IsEqualTo("Also linked, not counted: commit 47760e5f (!4776's merge commit).");
        await Assert.That(section.Columns.Select(c => $"{c.Environment} {c.Summary}")).IsEquivalentTo(
            ["Test off", "Prod off", "Demo off"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(section.Overall).IsEqualTo("Not on Test, Prod and Demo. !4776 is not tagged yet: v2.9.0, expected at the code freeze Mon 28 Dec.");
        await Assert.That(section.Answer!.Requests).IsEqualTo(1);
    }

    [Test]
    public async Task Task_4136_is_on_its_way_to_Test_in_the_deployment_waiting_for_approval()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4136);
        var section = board.Detail.Environments;

        await Assert.That(section.Rows.Select(r => $"{r.Label} {r.Metadata}")).IsEquivalentTo(
            ["!4777 merged into main · first in v2.8.0"]);
        var cells = section.Rows[0].Cells;
        await Assert.That(cells.Select(c => c.State)).IsEquivalentTo(
            [EnvironmentCellState.Coming, EnvironmentCellState.Coming, EnvironmentCellState.NotIn], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(cells[0].Text).IsEqualTo("v2.8.0");
        await Assert.That(cells[0].ComingStatus).IsEqualTo(DevOpsDeck.App.Shared.Design.StatusKind.Waiting);
        await Assert.That(cells[0].ToolTip).Contains("v2.8.0 (run 20261214.3), waiting for approval, does.");
        await Assert.That(cells[1].Text).IsEqualTo("v2.8.0");
        await Assert.That(cells[1].ComingStatus).IsEqualTo(DevOpsDeck.App.Shared.Design.StatusKind.Neutral);
        await Assert.That(section.Overall).IsEqualTo(
            "Not on Test, Prod and Demo. On its way to Test: v2.8.0, waiting for approval, contains !4777. On its way to Prod: v2.8.0, queued, contains !4777.");
    }

    [Test]
    public async Task The_changes_are_not_on_the_link_cursor_and_a_click_opens_the_pull_requests_own_row()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var board = await ShownBoardAsync(fixtures, test, opener);
        await SelectAsync(board, 4131);
        var links = board.Detail.Links.Items.Select(i => i.Value).ToList();

        // Reading order: the children (4132, 4133), then the Pull requests section's four rows; the Environments section's
        // rows are not on the cursor, so a pull request is one stop.
        await Assert.That(links.Take(2).All(l => l is WorkItemChild)).IsTrue();
        await Assert.That(links.Skip(2).OfType<WorkItemPullRequestRow>().Count()).IsEqualTo(4);
        await Assert.That(links.OfType<EnvironmentChangeRow>()).IsEmpty();

        // A click on the Environments row of !4785 puts the cursor on its Pull requests row and opens it beside.
        var change = board.Detail.Environments.Rows[0];
        await board.Detail.OpenChangeAsync(change, inBrowser: false);
        await Assert.That(opener.Opened).IsEquivalentTo([new ItemRef("pullrequest", "4785")]);
        await Assert.That(board.Detail.Links.Current?.Value is WorkItemPullRequestRow { Label: "!4785" }).IsTrue();
        await Assert.That(WorkItemEnvironmentsRule.WebUrl(fixtures.Connection, change.Change).AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/pullrequest/4785");
    }

    [Test]
    public async Task The_palette_lists_the_sections_pull_requests_to_open_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);
        await SelectAsync(board, 4131);

        var titles = WorkItemsFeature.SubjectCommands(new DevOpsDeck.App.Shell.FeatureContext(test.Services, new RecordingNavigator()), board.Detail).Select(c => c.Title).ToList();

        await Assert.That(titles).Contains("Work item: open !4785 beside");
        await Assert.That(titles).Contains("Work item: open !4787 beside");
        await Assert.That(titles.Any(t => t.Contains("!77", StringComparison.Ordinal) || t.Contains("c41310b2", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task The_lists_are_held_only_while_an_item_with_links_is_selected_and_the_page_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);
        var section = board.Detail.Environments;

        // 4101, the first row, links no pull request or commit: no section, no lease.
        await Assert.That(board.Detail.Selected!.Id).IsEqualTo(4101);
        await Assert.That(section.IsShown).IsFalse();
        await Assert.That(section.HoldsLeases).IsFalse();

        await SelectAsync(board, 4131);
        await Assert.That(section.HoldsLeases).IsTrue();

        await SelectAsync(board, 4133);
        await Assert.That(section.HoldsLeases).IsFalse();

        await SelectAsync(board, 4131);
        await Assert.That(section.HoldsLeases).IsTrue();
        board.IsPageVisible = false;
        await Assert.That(section.HoldsLeases).IsFalse();
    }

    [Test]
    public async Task A_tab_beside_gives_the_lists_back_once_its_answer_is_in()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4131, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        await tab.Detail.WhenIdleAsync();

        await Assert.That(tab.Detail.Environments.Answer).IsNotNull();
        await Assert.That(tab.Detail.Environments.Overall).IsEqualTo("On Test (since v2.7.1, run 20261209.0) and Prod (since v2.7.1, run 20261209.1). Not on Demo. On its way to Demo: v2.7.2, queued, contains !4785.");
        await Assert.That(tab.Detail.Environments.HoldsLeases).IsFalse();
    }

    [Test]
    [Arguments("runs")]
    [Arguments("releases")]
    public async Task With_the_runs_or_the_repositories_refused_the_section_is_absent_and_reads_nothing(string area)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);
        await SelectAsync(board, 4131);
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.Find(area)!], test.Time.GetUtcNow()) });

        await SelectAsync(board, 4133);
        await SelectAsync(board, 4131);

        await Assert.That(board.Detail.Environments.IsShown).IsFalse();
        await Assert.That(board.Detail.Environments.HoldsLeases).IsFalse();
    }

    [Test]
    public async Task Without_deploy_targets_the_section_is_absent_and_reads_nothing()
    {
        using var fixtures = new DefaultFixtures(withDeployments: false);
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);

        await SelectAsync(board, 4131);

        await Assert.That(board.Detail.Environments.IsShown).IsFalse();
        await Assert.That(board.Detail.Environments.HoldsLeases).IsFalse();
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/diffs/commits", StringComparison.Ordinal))).IsFalse();

        // The Pull requests section does not depend on it: its three pull requests in the project are read, !77 is not.
        await Assert.That(board.Detail.Links.Items.Select(i => i.Value).OfType<WorkItemPullRequestRow>().Select(r => $"{r.Label} {r.StateText}")).IsEquivalentTo(
            ["!4785 Completed", "!4786 Abandoned", "!4787 Active", "!77 "], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_rows_show_the_fields_badges_and_the_pane_reads_the_same_values()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var board = await ShownBoardAsync(fixtures, test);
        var rows = board.VisibleRows();

        await Assert.That(rows.Single(r => r.Id == 4131).Environments.Badges.Select(b => b.Text))
            .IsEquivalentTo(["Test v2.7.1", "Prod v2.7.1", "Demo v2.7.1"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(rows.Single(r => r.Id == 4139).Environments.Badges.Select(b => b.Text)).IsEquivalentTo(["Test v2.7.1"]);
        await Assert.That(rows.Single(r => r.Id == 4111).Environments.Badges.Select(b => b.Text)).IsEquivalentTo(["Test 20261212.1"]);
        await Assert.That(rows.Single(r => r.Id == 4114).Environments.Any).IsFalse();
        await Assert.That(rows.Single(r => r.Id == 4131).ToolTip).Contains("On Demo since v2.7.1, as the deploy step wrote it in Custom.OnDemo.");
    }

    internal static async Task<SprintBoard> ShownBoardAsync(DefaultFixtures fixtures, TestServices test, IItemOpener? opener = null)
    {
        var board = new SprintBoard(fixtures.Connection, test.Services, opener) { IsPageVisible = true };
        await board.WhenLoadedAsync();
        return board;
    }

    internal static async Task SelectAsync(SprintBoard board, int id)
    {
        board.Detail.Selection.SelectRow(board.VisibleRows().Single(r => r.Id == id));
        await board.Detail.WhenIdleAsync();
    }

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
