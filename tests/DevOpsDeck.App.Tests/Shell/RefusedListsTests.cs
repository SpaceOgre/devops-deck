using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// One area alone refused, and the pages that read it besides their own: they do not ask for it, say what they do not
/// know, and read it again once it is shown again. An approval whose judge is refused is never answered on it.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RefusedListsTests
{
    private const string Runs = "/_apis/build/builds";
    private const string Pending = "/_apis/pipelines/approvals?";

    [Test]
    public async Task The_deployments_page_does_not_read_refused_approvals_and_takes_them_back()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Approvals);
        var connection = Connect(test);
        using var page = new DeploymentsViewModel(connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.Refresh();
        await test.Sync.WhenSettledAsync();

        await Assert.That(page.Approvals).IsNull();
        await Assert.That(ApprovalLists.Peek(connection)).IsNull();
        await Assert.That(page.Targets.Groups).IsNotEmpty();
        await Assert.That(page.ShowsTarget).IsTrue();
        await Assert.That(page.FoldSelection(1)).IsFalse();
        page.MoveSelection(1);
        var picked = page.Selected;

        // Neither by the deploy targets' own read.
        await Assert.That(fixtures.Requests.Where(r => r.Contains(Pending, StringComparison.Ordinal))).IsEmpty();

        await test.Services.Access.CheckAsync();
        await test.Sync.WhenSettledAsync();
        await Assert.That(page.Approvals!.HasRows).IsTrue();
        await Assert.That(page.Approvals.IsPageVisible).IsTrue();
        await Assert.That(page.Selected).IsSameReferenceAs(picked);

        Know(test, AccessArea.Approvals);
        await Assert.That(page.Approvals).IsNull();
        await Assert.That(ApprovalLists.Peek(connection)).IsNull();
    }

    [Test]
    public async Task Homes_approvals_do_not_read_refused_deploy_targets_and_cannot_be_answered_until_they_are_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs);
        var connection = Connect(test);
        _ = test.Services.Connection.VerifyAsync();
        using var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        await test.Sync.WhenSettledAsync();

        // The approval's own run was read by its id; what the targets would say of it was not.
        await Assert.That(DeploymentLists.Peek(connection)).IsNull();
        await Assert.That(home.ApprovalTargets!.IsNeeded).IsTrue();
        await Assert.That(home.ApprovalTargets.State).IsEqualTo(ApprovalReadState.Failed);
        await Assert.That(home.Approvals!.Rows.Count).IsGreaterThan(0);
        foreach (var approval in home.Approvals.Rows.Select(r => r.Snapshot!).Where(a => home.ApprovalTargets.Covers(a.Run!.PipelineId)))
        {
            await Assert.That(approval.TargetsNotRead).IsTrue();
            await Assert.That(ApproveDeployment.Check(approval).CanRun).IsFalse();
            await Assert.That(RejectDeployment.Check(approval).CanRun).IsFalse();
            await Assert.That(ApprovalRules.NotReadReason(approval)).StartsWith("Azure DevOps refused to show the runs, so what runs now where it deploys is not known.");
        }

        await Assert.That(home.Approvals.Rows.Any(r => home.ApprovalTargets.Covers(r.Snapshot!.Run!.PipelineId))).IsTrue();

        // Back: judged and answered as ever.
        await test.Services.Access.CheckAsync();
        await test.Sync.WhenSettledAsync();
        await Assert.That(DeploymentLists.Peek(connection)).IsNotNull();
        await Assert.That(home.ApprovalTargets.State).IsEqualTo(ApprovalReadState.Read);
        await Assert.That(home.Approvals.Rows.All(r => ApproveDeployment.Check(r.Snapshot!).CanRun)).IsTrue();

        // Refused again while it is judged: at once no longer answerable.
        Know(test, AccessArea.Runs);
        await Assert.That(DeploymentLists.Peek(connection)).IsNull();
        await Assert.That(home.Approvals.Rows.Any(r => ApproveDeployment.Check(r.Snapshot!).CanRun && home.ApprovalTargets.Covers(r.Snapshot!.Run!.PipelineId))).IsFalse();
    }

    [Test]
    public async Task The_releases_page_does_not_read_refused_deployments_and_says_that_it_does_not_know_them()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs);
        var connection = Connect(test);
        using var page = new ReleasesViewModel(connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.Refresh();
        await test.Sync.WhenSettledAsync();

        await Assert.That(fixtures.Requests.Where(r => r.Contains(Runs, StringComparison.Ordinal))).IsEmpty();
        await Assert.That(DeploymentLists.Peek(connection)).IsNull();
        await Assert.That(page.Board.Groups).IsNotEmpty();
        await Assert.That(page.Board.Error).IsNull();
        await Assert.That(page.Board.ProductionText).IsEqualTo("Where each version is deployed is not known: Azure DevOps refused to show the runs.");

        await test.Services.Access.CheckAsync();
        await test.Sync.WhenSettledAsync();
        await Assert.That(page.Board.TargetLists!.Value).IsNotNull();
        await Assert.That(page.Board.Deployments.All).IsNotEmpty();
        await Assert.That(page.Board.ProductionText ?? string.Empty).DoesNotContain("refused");
    }

    [Test]
    public async Task Shown_anyway_they_are_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs, AccessArea.Approvals);
        fixtures.Capture.Status = (_, uri) => uri.Contains(Runs, StringComparison.Ordinal) || uri.Contains(Pending, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        var connection = Connect(test);
        using var page = new DeploymentsViewModel(connection, test.Services);
        page.OnShown();
        await Assert.That(page.Approvals).IsNull();

        test.Services.Access.ShowAnyway(test.Services.Connection.Primary!.Key, AccessSettings.PageKey(DeploymentsFeature.PageKey), shown: true);
        test.Services.Access.ShowAnyway(test.Services.Connection.Primary!.Key, AccessSettings.BlockKey(HomeBlocks.Approvals), shown: true);
        await Assert.That(page.Approvals).IsNotNull();
        await Assert.That(DeploymentsFeature.IsLeftOut(test.Services.Settings.Current, test.Services.Connection.Primary!.Key)).IsFalse();
        await test.Sync.WhenSettledAsync();
        await Assert.That(page.Approvals!.Error).IsNotNull();
    }

    private static DevOpsDeck.App.Shared.Connection.ActiveConnection Connect(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        _ = test.Services.Access;
        return test.Services.Connection.Primary!;
    }

    private static void Know(TestServices test, params AccessArea[] areas) =>
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused(areas, test.Time.GetUtcNow()) });
}
