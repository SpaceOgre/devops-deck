using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>The deploy approvals waiting for me, read from the default fixtures, and the two answers.</summary>
public class ApprovalTests
{
    private static readonly Guid _superseded = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130");
    private static readonly Guid _plain = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131");

    private static Task<ApprovalList> LoadAsync(DefaultFixtures fixtures, ApprovalList? previous = null) =>
        LoadApprovals.RunAsync(fixtures.Connection, previous, CancellationToken.None);

    [Test]
    public async Task One_refresh_lists_the_approvals_waiting_for_me_longest_waiting_first()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadAsync(fixtures);

        // a132 waits for someone else (Lee Sample) and is not shown.
        await Assert.That(list.Approvals.Select(a => a.Id)).IsEquivalentTo([_plain, _superseded], CollectionOrdering.Matching);
        await Assert.That(fixtures.Requests).IsEquivalentTo(
        [
            "GET Sample Project/_apis/pipelines/approvals?state=pending&$expand=steps%2Cpermissions&top=100&api-version=7.1",
            "GET Sample Project/_apis/build/builds?buildIds=9130%2C9131&api-version=7.1",
            "GET Sample Project/_apis/build/builds?definitions=50&minTime=2026-12-14T07%3A00%3A00Z&queryOrder=queueTimeDescending&$top=10&api-version=7.1",
            "GET Sample Project/_apis/build/builds?definitions=51&minTime=2026-12-14T06%3A20%3A00Z&queryOrder=queueTimeDescending&$top=10&api-version=7.1",
            "GET Sample Project/_apis/build/builds/9130/timeline?api-version=7.1",
            "GET Sample Project/_apis/build/builds/9131/timeline?api-version=7.1",
            "GET Sample Project/_apis/build/builds/9132/timeline?api-version=7.1",
            "GET Sample Project/_apis/pipelines/checks/runs/5a3c1e00-0000-4000-8000-00000000c130?$expand=resources&api-version=7.1-preview.1",
            "GET Sample Project/_apis/pipelines/checks/runs/5a3c1e00-0000-4000-8000-00000000c131?$expand=resources&api-version=7.1-preview.1",
            "GET Sample Project/_apis/pipelines/checks/configurations/17?api-version=7.1-preview.1",
            "GET Sample Project/_apis/pipelines/checks/configurations/18?api-version=7.1-preview.1",
        ], CollectionOrdering.Any);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task The_next_refresh_keeps_the_resource_and_timeout_and_reads_no_checks()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadAsync(fixtures);
        var before = fixtures.Requests.Count;

        var second = await LoadAsync(fixtures, first);

        await Assert.That(fixtures.Requests.Count - before).IsEqualTo(7);
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/checks/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(second.Approvals.Single(a => a.Id == _superseded).TimeoutMinutes).IsEqualTo(4320);
    }

    [Test]
    public async Task An_approval_maps_its_stage_resource_requirement_approvers_and_the_newer_run()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadAsync(fixtures);

        var superseded = list.Approvals.Single(a => a.Id == _superseded);
        await Assert.That(superseded.Name).IsEqualTo("web Deploy release-20261214.2");
        await Assert.That(superseded.Waiting).IsEqualTo("Deploy to Prod · Prod");
        await Assert.That(superseded.ResourceType).IsEqualTo("environment");
        await Assert.That(superseded.TimeoutMinutes).IsEqualTo(4320);
        await Assert.That(superseded.RequesterBlocked).IsTrue();
        await Assert.That(superseded.CanAnswer).IsTrue();
        await Assert.That(superseded.Approvers.Single().IsGroup).IsTrue();
        await Assert.That(superseded.Newer).IsEqualTo(new NewerRunSnapshot(9132, "web Deploy release-20261214.3", NewerRunProgress.Waiting, null));
        await Assert.That(superseded.Run!.Stages!.Select(s => s.Name)).IsEquivalentTo(["Build", "Deploy to Test", "Deploy to Prod"], CollectionOrdering.Matching);
        await Assert.That(superseded.Run.Stages![2].AwaitingApproval).IsTrue();

        var plain = list.Approvals.Single(a => a.Id == _plain);
        await Assert.That(plain.Waiting).IsEqualTo("Deploy to Test · Test");
        await Assert.That(plain.Newer).IsNull();
        await Assert.That(plain.Instructions).StartsWith("Check that the database migration");
        await Assert.That(plain.Approvers.Select(a => (a.Name, a.Status))).IsEquivalentTo(
            [("Alex Example", ApproverStatus.Pending), ("Robin Sample", ApproverStatus.Pending)], CollectionOrdering.Matching);
        await Assert.That(ApprovalRules.Requirement(plain)).IsEqualTo("All 2 approvers must approve. Robin Sample requested the run; the requester may approve too.");
        await Assert.That(PipelineRunRules.BranchText(plain.Run!.SourceBranch, plain.Run.PullRequestId)).IsEqualTo("v2.8.0");
    }

    [Test]
    public async Task Approve_warns_of_the_newer_run_and_sends_the_typed_comment()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadAsync(fixtures)).Approvals.Single(a => a.Id == _superseded);
        var refreshed = 0;

        var action = ApproveDeployment.Create(fixtures.Connection, approval, () => refreshed++);

        await Assert.That(action.Title).IsEqualTo("Approve Deploy to Prod of web Deploy release-20261214.2?");
        await Assert.That(action.Warning).StartsWith("A run queued later, web Deploy release-20261214.3, is also waiting at Deploy to Prod.");
        await Assert.That(action.Consequence).IsEqualTo(
            "Your approval completes it: Deploy to Prod starts on Prod and its jobs run, unless another check on the stage still waits.");
        await Assert.That(action.IsDestructive).IsFalse();
        await Assert.That(action.Comment!.Placeholder).IsEqualTo("Why, for the other approvers and the run's history");
        await Assert.That(action.DetailsFor("")).IsEqualTo(
            "PATCH https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/approvals?api-version=7.1\n"
            + """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved"}]""");
        await Assert.That(action.Subject).IsEqualTo("web Deploy · release-20261214.2 · main · Deploy to Prod · Prod");

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Comment = "Release notes checked";
        await Assert.That(pipeline.PendingDetails).Contains("""
            "comment":"Release notes checked"
            """);
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        var sent = fixtures.Bodies.Single(b => b.Method == "PATCH");
        await Assert.That(sent.Uri).EndsWith("/Sample%20Project/_apis/pipelines/approvals?api-version=7.1");
        await Assert.That(sent.Body).IsEqualTo("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a130","status":"approved","comment":"Release notes checked"}]""");
        await Assert.That(refreshed).IsEqualTo(1);
    }

    [Test]
    public async Task Reject_is_a_danger_action_that_says_the_stage_fails_and_how_to_continue()
    {
        using var fixtures = new DefaultFixtures();
        var approval = (await LoadAsync(fixtures)).Approvals.Single(a => a.Id == _plain);

        var action = RejectDeployment.Create(fixtures.Connection, approval, null);

        await Assert.That(action.Title).IsEqualTo("Reject Deploy to Test of orders-api Deploy 20261214.3?");
        await Assert.That(action.IsDestructive).IsTrue();
        await Assert.That(action.Warning).IsNull();
        await Assert.That(action.Consequence).StartsWith("Deploy to Test fails without running its jobs, the stages after it are skipped");
        await Assert.That(action.Consequence).Contains("only continue if someone reruns the stage, which asks for approval again");

        var pipeline = new ActionPipeline();
        var running = pipeline.RunAsync(action);
        pipeline.Comment = "   ";
        pipeline.Confirm();

        await Assert.That(await running).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Body)
            .IsEqualTo("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a131","status":"rejected"}]""");
    }

    [Test]
    public async Task A_rejected_runs_rerun_is_worded_as_retrying_the_stage_and_its_approval()
    {
        using var fixtures = new DefaultFixtures();
        var run = (await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None)).Runs.Single(r => r.Id == 9125);

        await Assert.That(run.IsRejected).IsTrue();
        await Assert.That(RerunFailedJobs.Check(run).CanRun).IsTrue();
        await Assert.That(RerunFailedJobs.Describe(run)).IsSameReferenceAs(PipelineActions.RetryStage);
        var action = RerunFailedJobs.Create(fixtures.Connection, run, null);
        await Assert.That(action.Title).IsEqualTo("Retry Deploy to Prod of web Deploy release-20261214.1?");
        await Assert.That(action.Consequence).Contains("approval");
        await Assert.That(action.Details).StartsWith(
            "PATCH https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/build/builds/9125/stages/deploy_prod?api-version=7.1");

        var stage = run.Stages!.Single(s => s.Name == "Deploy to Prod");
        await Assert.That(stage.StoppedBy!.Outcome).IsEqualTo(StageCheckOutcome.ApprovalRejected);
        await Assert.That(stage.StoppedBy.DecidedBy).IsEqualTo("Alex Example");
        await Assert.That(stage.StoppedBy.Comment).IsEqualTo("Holding prod until the payment fix is out. Rerun after 14:00.");
        await Assert.That(stage.StoppedBy.Approvers.Count(a => a.Status == ApproverStatus.Pending)).IsEqualTo(3);
        await Assert.That(stage.NotRunJobs).IsEquivalentTo(["Deploy web", "Warm up", "Smoke tests", "Purge CDN", "Tag release"], CollectionOrdering.Matching);
        await Assert.That(PipelineRunRules.StateText(run.Stages!.Single(s => s.Name == "Deploy to Demo"))).IsEqualTo("skipped");
        await Assert.That(PipelineRunRules.StageBadge(run)).IsEqualTo(("Deploy to Prod rejected", BadgeTone.Neutral));

        var timedOut = (await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None)).Runs.Single(r => r.Id == 9124);
        await Assert.That(timedOut.IsRejected).IsFalse();
        await Assert.That(PipelineRunRules.StageBadge(timedOut).Text).IsEqualTo("Deploy to Test: approval timed out");
    }
}
