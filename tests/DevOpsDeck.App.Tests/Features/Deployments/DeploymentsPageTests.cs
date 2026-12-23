using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The Deployments page with the default fixture: the approvals waiting for me first, then one group per app with a
/// row per environment, the selection kept through a refresh and the filter, the detail pane's links opened beside, the
/// list leased only while the page is shown, and the page absent for a connection without deploy targets.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeploymentsPageTests
{
    [Test]
    public async Task Approvals_come_first_then_one_group_per_app_with_a_row_per_environment()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Approvals!.HasRows).IsTrue();
        await Assert.That(page.Targets.Groups.Select(g => g.App)).IsEquivalentTo(["orders-api", "orders-api docs", "web", "search-indexer"], CollectionOrdering.Matching);
        await Assert.That(page.Targets.Groups[0].Rows.Select(r => r.Environment)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);

        // The page's first row is the first approval; j/k go from the approvals into the targets.
        await Assert.That(page.ShowsApproval).IsTrue();
        await Assert.That(page.SubjectName).IsNotNull();
        var approvals = page.Approvals!.Detail.Selection.Rows().Count;
        for (var i = 0; i < approvals; i++)
        {
            page.MoveSelection(1);
        }

        await Assert.That(page.ShowsTarget).IsTrue();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api/Test");
        await Assert.That(page.SubjectName).IsEqualTo("orders-api · Test");
    }

    [Test]
    public async Task A_row_says_what_runs_where_and_what_did_not_deploy()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var test1 = Row(page, "orders-api/Test");
        await Assert.That(test1.Current).IsEqualTo("v2.7.1");
        await Assert.That(test1.Incoming).IsEqualTo("↑ v2.8.0 waiting");
        await Assert.That(test1.Failed).IsEqualTo("approval timed out main @ 6d7e8f9");

        // Prod: the hotfix waits (read by id from its approval; it deploys the API only), v2.8.0 is queued behind its Test
        // approval, and a run of main found by the Test tag was rejected at Prod.
        var prod = Row(page, "orders-api/Prod");
        await Assert.That(prod.Incoming).IsEqualTo("↑ v2.7.2 waiting · API only +1");
        await Assert.That(prod.IncomingCompact).IsEqualTo("↑ v2.7.2 +1");
        await Assert.That(prod.Failed).IsEqualTo("rejected main @ 3c4d5e6");
        await Assert.That(prod.Superseded).IsEqualTo("2 superseded");
        await Assert.That(prod.IsProduction).IsTrue();
        await Assert.That(prod.HasCurrentParts).IsFalse();

        // The docs target's current run deployed the docs site only.
        var docs = Row(page, "orders-api docs/Test");
        await Assert.That(docs.CurrentParts).IsEqualTo("Docs site only");
        await Assert.That(docs.ToolTip).StartsWith("orders-api docs · Test: v2.7.1 (Docs site only)");

        // A deploy stopped by a rejected approval is a decision: "rejected", in the neutral tone, never "failed".
        var webProd = Row(page, "web/Prod");
        await Assert.That(webProd.Failed).StartsWith("rejected");
        await Assert.That(webProd.FailedTone).IsEqualTo(DevOpsDeck.App.Shared.Design.BadgeTone.Neutral);
        await Assert.That(Row(page, "web/Demo").Failed).StartsWith("failed");
    }

    [Test]
    public async Task The_selection_stays_through_a_refresh_and_the_filter()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.StartAction("select-target:web/Prod")).IsTrue();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("web/Prod");
        await Assert.That(page.ShowsApproval).IsFalse();

        page.Refresh();
        await page.WhenLoadedAsync();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("web/Prod");

        var requests = fixtures.Requests.Count;
        await Assert.That(page.StartAction("filter:prod")).IsTrue();
        await Assert.That(page.Targets.VisibleRows().Select(r => r.Key)).IsEquivalentTo(["orders-api/Prod", "web/Prod", "search-indexer/Prod"], CollectionOrdering.Matching);
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("web/Prod");

        // A filter that hides the selected row selects the first row shown; one that hides every row says so.
        await Assert.That(page.StartAction("filter:v2.7.0")).IsTrue();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api/Demo");
        await Assert.That(page.StartAction("filter:nothing-is-called-this")).IsTrue();
        await Assert.That(page.Targets.NoMatchText).IsEqualTo("No deploy target matches the filter.");
        await Assert.That(page.Targets.Detail.Selected).IsNull();
        await Assert.That(page.ShowsApproval).IsTrue(); // the approvals are not filtered: the first one is selected
        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.Targets.VisibleRows().Count).IsEqualTo(9);

        // Filtering asks Azure DevOps nothing.
        await Assert.That(fixtures.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task A_filter_that_hides_every_row_gives_the_keys_back_to_the_list()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Approvals!.HasRows).IsFalse();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api/Test");
        page.Panes.Focus(Pane.Detail);

        await Assert.That(page.StartAction("filter:nothing-is-called-this")).IsTrue();

        await Assert.That(page.ShowsNothing).IsTrue();
        await Assert.That(page.Panes.Focused).IsEqualTo(Pane.List);
        await Assert.That(page.StartAction("clear-filters")).IsTrue();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api/Test");
    }

    [Test]
    public async Task The_detail_pane_lists_its_runs_in_reading_order_and_opens_them_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var navigator = new RecordingNavigator();
        using var page = await OpenAsync(test, new PaneFocus { Opener = navigator });

        await Assert.That(page.StartAction("select-target:web/Prod")).IsTrue();
        var refs = page.Targets.Detail.Links.Items.Select(i => ((DeploymentLink)i.Value).Link.Ref.ToString()).ToList();

        // Current, then incoming (each run, then the approval it waits for), then the attempt that did not deploy,
        // then the history; the superseded 9132 and 9130 are among the incoming (a newer one is on its way).
        await Assert.That(refs[0]).IsEqualTo("pipelinerun:9118");
        await Assert.That(refs[1]).IsEqualTo("pipelinerun:9133");
        await Assert.That(refs[2]).IsEqualTo("pipelinerun:9132");
        await Assert.That(refs[3]).StartsWith("approval:");
        await Assert.That(refs[4]).IsEqualTo("pipelinerun:9130");
        await Assert.That(refs[5]).IsEqualTo("approval:5a3c1e00-0000-4000-8000-00000000a130");
        await Assert.That(refs[6]).IsEqualTo("pipelinerun:9125");
        var notes = page.Targets.Detail.Links.Items.Select(i => ((DeploymentLink)i.Value).Link.Note).ToList();
        await Assert.That(notes[2]).EndsWith(" · superseded by main @ 1c2d3e4, queued");
        await Assert.That(notes[4]).EndsWith(" · superseded by main @ 0b1c2d3, waiting for approval");

        // The waiting box says why approving them is pointless, in the targets' words.
        await Assert.That(page.Targets.Detail.HasSupersededLines).IsTrue();
        await Assert.That(page.Targets.Detail.SupersededLines).IsEquivalentTo(
        [
            "main @ 1c2d3e4 is on its way to web · Prod (run 9133, at an earlier stage). Approving deploys main @ 0b1c2d3 until main @ 1c2d3e4 replaces it.",
            "main @ 0b1c2d3 also waits for approval at web · Prod (run 9132) and was queued later, which does not say that its code is newer. Approve the one you mean.",
        ], CollectionOrdering.Matching);

        // On orders-api/Prod the box also names a waiting run a deployment already superseded (9115 by the current 9119),
        // beside the hotfix a newer version on its way will replace (9129 by 9131, queued).
        await Assert.That(page.StartAction("select-target:orders-api/Prod")).IsTrue();
        var prod = page.Targets.Detail.SupersededLines;
        await Assert.That(prod.Count).IsEqualTo(2);
        // The waiting one is the version that runs: said so, not "deploys v2.7.1 over it".
        await Assert.That(prod).Contains("Another run of v2.7.1 (run 9119) was deployed to orders-api · Prod: approving this one deploys the same version.");
        await Assert.That(prod).Contains("v2.8.0 is on its way to orders-api · Prod (run 9131, at an earlier stage). Approving deploys v2.7.2 until v2.8.0 replaces it.");
        await Assert.That(page.StartAction("select-target:web/Prod")).IsTrue();

        page.Panes.Focus(Pane.Detail);
        await Assert.That(page.Links!.Move(1)).IsTrue();
        await Assert.That(page.Links.Move(1)).IsTrue();
        await Assert.That(page.Links.OpenCurrent()).IsTrue();
        await Assert.That(navigator.OpenedBeside.Select(r => r.ToString())).IsEquivalentTo(["pipelinerun:9133"]);

        // O opens the current run in the browser; Copy id copies what is deployed.
        await Assert.That(page.StartAction("open")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun!).IsEqualTo(DevOpsDeck.App.Shared.Actions.ActionOutcome.Sent);
    }

    [Test]
    public async Task The_target_list_is_leased_only_while_the_page_is_shown()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        await Assert.That(page.Targets.Lists).IsNotNull();
        page.OnHidden();
        await Assert.That(page.Targets.Lists).IsNull();
        await Assert.That(DeploymentLists.Peek(test.Services.Connection.Current!)).IsNull();

        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Targets.Groups.Count).IsEqualTo(4);
    }

    [Test]
    public async Task The_page_exists_only_for_a_connection_with_deploy_targets()
    {
        using var fixtures = new DefaultFixtures();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var page = builder.Registry.FindPage(DeploymentsFeature.PageKey)!;

        await Assert.That(page.AvailableFor(fixtures.Connection)).IsTrue();
        await Assert.That(page.AvailableFor(WithProfile(fixtures.Connection, ConnectionProfile.None))).IsFalse();
        await Assert.That(page.AvailableFor(null)).IsFalse();
        await Assert.That(page.Needs).IsEqualTo("a profile with a deployments section");
        await Assert.That(builder.Registry.Pages.Select(p => p.Key).ToList().IndexOf(DeploymentsFeature.PageKey))
            .IsEqualTo(builder.Registry.Pages.Select(p => p.Key).ToList().IndexOf(PipelinesFeature.PageKey) + 1);
    }

    private static DeploymentTargetRowViewModel Row(DeploymentsViewModel page, string key) =>
        page.Targets.VisibleRows().Single(r => r.Key == key);

    private static ActiveConnection WithProfile(ActiveConnection connection, ConnectionProfile profile) =>
        new(connection.Http, connection.Project, connection.ProjectId, connection.Team, connection.TeamId, profile: profile);

    private static async Task<DeploymentsViewModel> OpenAsync(TestServices test, PaneFocus? panes = null)
    {
        test.Services.Connection.LoadSaved();
        var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services, panes);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
