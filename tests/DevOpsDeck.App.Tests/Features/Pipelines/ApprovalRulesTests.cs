using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

public class ApprovalRulesTests
{
    private static readonly Guid _me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
    private static readonly IdentityRef _meRef = new(_me.ToString(), "Alex Example", null, null, null);
    private static readonly IdentityRef _other = new("5a3c1e00-0000-4000-8000-000000000002", "Robin Sample", null, null, null);
    private static readonly IdentityRef _group = new("5a3c1e00-0000-4000-8000-000000000301", "Release approvers", null, null, null) { IsContainer = true };
    private static readonly DateTimeOffset _queued = new(2026, 12, 14, 7, 0, 0, TimeSpan.Zero);

    private static ApprovalStep Step(IdentityRef assigned, ApprovalStatus status = ApprovalStatus.Pending, IdentityRef? actual = null, ApprovalPermissions permissions = ApprovalPermissions.View) =>
        new(assigned, actual, status, null, null, null, 1, permissions);

    private static Approval Approval(
        ApprovalPermissions permissions,
        ApprovalStatus status = ApprovalStatus.Pending,
        IReadOnlyList<IdentityRef>? blocked = null,
        params ApprovalStep[] steps) =>
        new(Guid.NewGuid(), status, _queued, _queued, ApprovalExecutionOrder.AnyOrder, 1, null, blocked ?? [], steps, permissions, null);

    [Test]
    public async Task An_approval_is_mine_when_a_pending_step_is_mine_or_my_groups_and_I_may_answer_it()
    {
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.View | ApprovalPermissions.Update, steps: Step(_meRef)), _me)).IsTrue();
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.View | ApprovalPermissions.Update, steps: Step(_group)), _me)).IsTrue();
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.View, steps: Step(_group, permissions: ApprovalPermissions.Update)), _me)).IsTrue();

        // A group I cannot answer for (not a member), someone else's step, or not pending any more.
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.View, steps: Step(_group)), _me)).IsFalse();
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.View | ApprovalPermissions.Update, steps: Step(_other)), _me)).IsFalse();
        await Assert.That(ApprovalRules.IsMine(Approval(ApprovalPermissions.Update, ApprovalStatus.Approved, steps: Step(_meRef)), _me)).IsFalse();
    }

    [Test]
    public async Task An_approval_I_may_not_approve_or_already_answered_is_not_mine()
    {
        var blocked = Approval(ApprovalPermissions.Update, blocked: [_meRef], steps: Step(_group));
        await Assert.That(ApprovalRules.IsMine(blocked, _me)).IsFalse();
        await Assert.That(ApprovalRules.IsBlocked(blocked, _me)).IsTrue();

        // I answered for the group (approvals that need two), and the group's own step still waits for someone else.
        var answered = Approval(ApprovalPermissions.Update, steps: [Step(_group, ApprovalStatus.Approved, _meRef), Step(_group)]);
        await Assert.That(ApprovalRules.IsMine(answered, _me)).IsFalse();
        await Assert.That(ApprovalRules.MyAnswer(answered, _me)).IsEqualTo(ApproverStatus.Approved);
    }

    private static PipelineRunSnapshot Run(int id, int pipeline, DateTimeOffset queued, params StageSnapshot[] stages) => new(
        id, pipeline, "web Deploy", $"release-{id}", RunState.Running, RunResult.None, "refs/heads/main", null, null, null,
        "Robin Sample", "Push", queued, queued, null, null, stages);

    private static StageSnapshot Stage(string name, StageState state, StageResult result = StageResult.None, bool waiting = false, StageCheckSnapshot? stoppedBy = null) =>
        new(name, name.ToLowerInvariant().Replace(' ', '_'), 3, state, result, [], stoppedBy, null, false, waiting);

    [Test]
    public async Task A_newer_run_waiting_at_or_past_the_same_stage_is_found_and_the_furthest_wins()
    {
        var waiting = Run(9130, 50, _queued, Stage("Deploy to Prod", StageState.Pending, waiting: true));
        var newerWaiting = Run(9132, 50, _queued.AddHours(1), Stage("Deploy to Prod", StageState.Pending, waiting: true));
        var newerDeployed = Run(9131, 50, _queued.AddMinutes(30), Stage("Deploy to Prod", StageState.Completed, StageResult.Succeeded));

        var newer = ApprovalRules.Newer(waiting, "deploy_to_prod", "Deploy to Prod", [waiting, newerWaiting]);
        await Assert.That(newer).IsEqualTo(new NewerRunSnapshot(9132, "web Deploy release-9132", NewerRunProgress.Waiting, null));

        // Deployed beats waiting, even when the waiting run is newer.
        var furthest = ApprovalRules.Newer(waiting, "deploy_to_prod", "Deploy to Prod", [waiting, newerWaiting, newerDeployed]);
        await Assert.That(furthest!.Id).IsEqualTo(9131);
        await Assert.That(furthest.Progress).IsEqualTo(NewerRunProgress.Deployed);
    }

    [Test]
    public async Task Older_runs_other_pipelines_and_stages_that_deployed_nothing_do_not_count()
    {
        var waiting = Run(9130, 50, _queued, Stage("Deploy to Prod", StageState.Pending, waiting: true));
        var older = Run(9125, 50, _queued.AddHours(-1), Stage("Deploy to Prod", StageState.Completed, StageResult.Succeeded));
        var otherPipeline = Run(9140, 51, _queued.AddHours(1), Stage("Deploy to Prod", StageState.Completed, StageResult.Succeeded));
        var rejected = Run(9141, 50, _queued.AddHours(1), Stage(
            "Deploy to Prod", StageState.Completed, StageResult.Failed,
            stoppedBy: new StageCheckSnapshot(StageCheckOutcome.ApprovalRejected, "Approval", "Robin Sample", null, null, [])));
        var skipped = Run(9142, 50, _queued.AddHours(2), Stage("Deploy to Prod", StageState.Completed, StageResult.Skipped));
        var notThereYet = Run(9143, 50, _queued.AddHours(3), Stage("Deploy to Prod", StageState.Pending));

        await Assert.That(ApprovalRules.Newer(waiting, "deploy_to_prod", "Deploy to Prod", [waiting, older, otherPipeline, rejected, skipped, notThereYet])).IsNull();
        await Assert.That(ApprovalRules.Newer(waiting, null, null, [waiting, Run(9150, 50, _queued.AddHours(1), Stage("Deploy to Prod", StageState.Running))])).IsNull();
    }

    private static ApprovalSnapshot Snapshot(int min, int approvers, bool requesterBlocked = false, int? timeout = null, NewerRunSnapshot? newer = null) => new(
        Guid.NewGuid(), ApproverStatus.Pending, _queued, Run(9130, 50, _queued), "web Deploy", "Deploy to Prod", "deploy_prod", null, "Prod", "environment",
        17, timeout, min, false, null, requesterBlocked ? ["Robin Sample"] : [], requesterBlocked,
        [.. Enumerable.Range(1, approvers).Select(i => new ApproverSnapshot($"Approver {i}", null, false, ApproverStatus.Pending, null, null))],
        true, false, null, newer);

    [Test]
    public async Task The_requirement_and_timeout_are_put_in_words()
    {
        await Assert.That(ApprovalRules.Requirement(Snapshot(1, 1, requesterBlocked: true)))
            .IsEqualTo("The approver must approve. Robin Sample requested the run and may not approve it.");
        await Assert.That(ApprovalRules.Requirement(Snapshot(0, 3))).IsEqualTo("All 3 approvers must approve. Robin Sample requested the run; the requester may approve too.");
        await Assert.That(ApprovalRules.Requirement(Snapshot(2, 4))).StartsWith("At least 2 approvers must approve.");
        await Assert.That(ApprovalRules.TimeoutText(Snapshot(1, 1, timeout: 4320))).StartsWith("Times out after 3 days (");
        await Assert.That(ApprovalRules.TimeoutText(Snapshot(1, 1, timeout: 90))).StartsWith("Times out after 90 minutes (");
        await Assert.That(ApprovalRules.TimeoutText(Snapshot(1, 1))).IsNull();
    }

    [Test]
    public async Task The_warning_names_the_newer_run_and_what_approving_would_do()
    {
        await Assert.That(ApprovalRules.NewerWarning(Snapshot(1, 1))).IsNull();
        await Assert.That(ApprovalRules.NewerWarning(Snapshot(1, 1, newer: new NewerRunSnapshot(9132, "web Deploy release-9132", NewerRunProgress.Waiting, null))))
            .IsEqualTo("A run queued later, web Deploy release-9132, is also waiting at Deploy to Prod. Approving this one may deploy older code: approve the one you mean.");
        await Assert.That(ApprovalRules.NewerWarning(Snapshot(1, 1, newer: new NewerRunSnapshot(9131, "web Deploy release-9131", NewerRunProgress.Deployed, null))))
            .IsEqualTo("A run queued later, web Deploy release-9131, has already deployed to Prod. Approving this one may deploy older code over it.");
        await Assert.That(ApprovalRules.NewerWarning(Snapshot(1, 1, newer: new NewerRunSnapshot(9133, "web Deploy 9133", NewerRunProgress.Queued, null))))
            .IsEqualTo("A run queued later, web Deploy 9133, is on its way to Deploy to Prod: it has not reached it yet. Approving this one may deploy older code until it does.");

        // The deploy targets' verdict brings its own words (versions and the target), which win.
        await Assert.That(ApprovalRules.NewerWarning(Snapshot(1, 1, newer: new NewerRunSnapshot(9119, "v2.7.1", NewerRunProgress.Deployed, null, "From the targets."))))
            .IsEqualTo("From the targets.");
    }

    [Test]
    public async Task An_answer_is_unavailable_with_its_reason()
    {
        var open = Snapshot(1, 1) with { Details = ApprovalReadState.Read };
        await Assert.That(ApproveDeployment.Check(open).CanRun).IsTrue();
        await Assert.That(ApproveDeployment.Check(open with { MyAnswer = ApproverStatus.Approved }).Reason).IsEqualTo("You already answered it: approved.");
        await Assert.That(RejectDeployment.Check(open with { Status = ApproverStatus.Rejected }).Reason).IsEqualTo("It is no longer pending: rejected.");
        await Assert.That(ApproveDeployment.Check(open with { IAmBlocked = true }).Reason).StartsWith("You may not answer it");
        await Assert.That(ApproveDeployment.Check(open with { CanAnswer = false }).Reason).StartsWith("Azure DevOps does not let you answer it");
    }

    [Test]
    public async Task Without_deploy_targets_the_newer_run_found_from_the_pipelines_runs_stands()
    {
        var newer = new NewerRunSnapshot(9132, "web Deploy release-9132", NewerRunProgress.Waiting, null);
        var approval = Snapshot(1, 1, newer: newer);

        await Assert.That(ApprovalRules.WithTargets(approval, null)).IsSameReferenceAs(approval);
        await Assert.That(ApprovalRules.WithTargets(approval, new Targets(null, knows: false)).Newer).IsEqualTo(newer);
    }

    [Test]
    public async Task With_deploy_targets_that_know_the_approval_their_rule_decides_both_ways()
    {
        var pipelines = new NewerRunSnapshot(9131, "web Deploy release-9131", NewerRunProgress.Deployed, null);
        var targets = new NewerRunSnapshot(9132, "web Deploy 9132", NewerRunProgress.Waiting, null);

        // The targets' rule replaces the pipeline's: a newer run there, or none (another app's run is not newer).
        await Assert.That(ApprovalRules.WithTargets(Snapshot(1, 1, newer: pipelines), new Targets(targets, knows: true)).Newer).IsEqualTo(targets);
        await Assert.That(ApprovalRules.WithTargets(Snapshot(1, 1, newer: pipelines), new Targets(null, knows: true)).Newer).IsNull();
        await Assert.That(ApprovalRules.WithTargets(Snapshot(1, 1), new Targets(targets, knows: true)).Newer).IsEqualTo(targets);
    }

    private sealed class Targets(NewerRunSnapshot? newer, bool knows) : IApprovalTargets
    {
        public event EventHandler? Changed { add { } remove { } }

        public bool TryNewer(Guid approvalId, out NewerRunSnapshot? result)
        {
            result = knows ? newer : null;
            return knows;
        }
    }
}
