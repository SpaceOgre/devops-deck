using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using static DevOpsDeck.App.Tests.Support.TestTimeline;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// A stage a check stopped (<see cref="PipelineRunRules.StoppedBy"/>): a rejected approval shows as rejected, not
/// failed; a timed-out approval or another failed check as written; and when the app cannot tell, as failed.
/// </summary>
public class StoppedStageRulesTests
{
    private static readonly Guid _stage = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0001");
    private static readonly Guid _checkpoint = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0002");
    private static readonly Guid _approvalCheck = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0003");
    private static readonly Guid _phase = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0004");
    private static readonly Guid _job = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0005");
    private static readonly Guid _nextStage = Guid.Parse("5a3c1e00-0000-4000-8000-0000000f0006");
    private static readonly DateTimeOffset _rejectedAt = FinishedAt;

    private static List<TimelineRecord> RejectedTimeline(string checkType = TimelineIndex.ApprovalCheckType, TaskResult checkResult = TaskResult.Failed) =>
    [
        Record(_stage, null, "Stage", "Deploy to Prod", order: 2),
        Record(_checkpoint, _stage, "Checkpoint", "Checkpoint"),
        Record(_approvalCheck, _checkpoint, checkType, checkType == TimelineIndex.ApprovalCheckType ? "Approval" : "Business hours", result: checkResult),
        Record(_phase, _stage, "Phase", "Prod", TaskResult.Unknown, TimelineRecordState.Pending),
        Record(_job, _phase, "Job", "Prod - Web", TaskResult.Unknown, TimelineRecordState.Pending),
        Record(Guid.NewGuid(), _phase, "Job", "Tag run with Prod", TaskResult.Skipped, order: 0),
        Record(_nextStage, null, "Stage", "Deploy to Demo", result: TaskResult.Skipped, order: 3),
    ];

    private static IdentityRef Person(string name, string id) => new(id, name, null, null, null);

    private static Approval Approval(ApprovalStatus status, params ApprovalStep[] steps) =>
        new(_approvalCheck, status, _rejectedAt.AddHours(-1), _rejectedAt, ApprovalExecutionOrder.AnyOrder, 1, null, null, steps, ApprovalPermissions.View, null);

    private static ApprovalStep Step(string name, ApprovalStatus status, string? comment = null, int order = 1, IdentityRef? actual = null, bool group = false) =>
        new(Person(name, name) with { IsContainer = group ? true : null }, actual ?? (status == ApprovalStatus.Pending ? null : Person(name, name)), status, comment, null, status == ApprovalStatus.Pending ? null : _rejectedAt, order, ApprovalPermissions.View);

    private static readonly Approval _rejected = Approval(
        ApprovalStatus.Rejected,
        Step("Alex Example", ApprovalStatus.Rejected, "Not before the freeze ends."),
        Step("Robin Sample", ApprovalStatus.Pending),
        Step("Release approvers", ApprovalStatus.Pending, group: true));

    [Test]
    public async Task The_approvals_to_read_are_the_approval_checks_of_failed_stages()
    {
        await Assert.That(PipelineRunRules.ApprovalChecksToRead(RejectedTimeline())).IsEquivalentTo([_approvalCheck]);

        // A check that passed, or a check of another kind, needs no approval.
        await Assert.That(PipelineRunRules.ApprovalChecksToRead(RejectedTimeline(checkResult: TaskResult.Succeeded))).IsEmpty();
        await Assert.That(PipelineRunRules.ApprovalChecksToRead(RejectedTimeline("Checkpoint.TaskCheck"))).IsEmpty();
    }

    [Test]
    public async Task A_rejected_approval_shows_the_stage_as_rejected_with_who_when_and_why()
    {
        var stages = PipelineRunRules.Stages(RejectedTimeline(), new Dictionary<Guid, Approval> { [_approvalCheck] = _rejected });

        var prod = stages[0];
        await Assert.That(prod.Result).IsEqualTo(StageResult.Failed);
        await Assert.That(prod.IsRejected).IsTrue();
        await Assert.That(PipelineRunRules.StateText(prod)).IsEqualTo("rejected");
        await Assert.That(PipelineRunRules.Status(prod)).IsEqualTo(StatusKind.Neutral);
        await Assert.That(prod.StoppedBy!.DecidedBy).IsEqualTo("Alex Example");
        await Assert.That(prod.StoppedBy.Comment).IsEqualTo("Not before the freeze ends.");
        await Assert.That(PipelineRunRules.StoppedLine(prod.StoppedBy))
            .IsEqualTo($"Rejected by Alex Example · {PipelineRunRules.At(_rejectedAt)}: Not before the freeze ends.");
        await Assert.That(prod.StoppedBy.Approvers.Select(PipelineRunRules.ApproverLine)).IsEquivalentTo(
        [
            $"Alex Example · rejected · {PipelineRunRules.At(_rejectedAt)}: Not before the freeze ends.",
            "Robin Sample · pending",
            "Release approvers · pending",
        ], CollectionOrdering.Matching);

        // Its jobs never ran: listed as such, not as failed jobs, in order.
        await Assert.That(prod.FailedJobs).IsEmpty();
        await Assert.That(prod.NotRunJobs!).IsEquivalentTo(["Tag run with Prod", "Prod - Web"], CollectionOrdering.Matching);

        // The stage after it keeps "skipped".
        await Assert.That(PipelineRunRules.StateText(stages[1])).IsEqualTo("skipped");
    }

    [Test]
    public async Task The_detail_row_lists_every_approver_the_rejecter_first_and_the_jobs_that_did_not_run()
    {
        var stage = PipelineRunRules.Stages(RejectedTimeline(), new Dictionary<Guid, Approval> { [_approvalCheck] = _rejected })[0];

        var row = StageRow.From(stage);

        await Assert.That(row.State).IsEqualTo("rejected");
        await Assert.That(row.IsStopped).IsTrue();
        // The rejection is the approver list's first line, so no separate "Rejected by" line repeats it.
        await Assert.That(row.StoppedLine).IsNull();
        await Assert.That(row.Approvers.Select(a => a.Text)).IsEquivalentTo(
            ["Alex Example · rejected · " + PipelineRunRules.At(_rejectedAt) + ": Not before the freeze ends.", "Robin Sample · pending", "Release approvers · pending"],
            CollectionOrdering.Matching);
        await Assert.That(row.Approvers.Select(a => a.Status)).IsEquivalentTo(
            [StatusKind.Neutral, StatusKind.Waiting, StatusKind.Waiting], CollectionOrdering.Matching);
        await Assert.That(row.NotRunJobs.Count).IsEqualTo(2);
        await Assert.That(row.HasFailedJobs).IsFalse();
    }

    [Test]
    public async Task The_approver_list_puts_whoever_rejected_first_and_keeps_the_others_in_order()
    {
        static ApproverSnapshot Approver(string name, ApproverStatus status) => new(name, null, false, status, null, null, null, null);

        var rows = PipelineRunRules.ApproverRows(
        [
            Approver("Robin Sample", ApproverStatus.Approved),
            Approver("Noor Sample", ApproverStatus.Pending),
            Approver("Alex Example", ApproverStatus.Rejected),
            Approver("Ivo Sample", ApproverStatus.TimedOut),
            Approver("Mika Sample", ApproverStatus.Skipped),
        ]);

        await Assert.That(rows.Select(r => r.Text)).IsEquivalentTo(
        [
            "Alex Example · rejected", "Robin Sample · approved", "Noor Sample · pending", "Ivo Sample · timed out", "Mika Sample · skipped",
        ], CollectionOrdering.Matching);
        await Assert.That(rows.Select(r => r.Status)).IsEquivalentTo(
            [StatusKind.Neutral, StatusKind.Succeeded, StatusKind.Waiting, StatusKind.Neutral, StatusKind.Neutral], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_group_answered_by_a_member_names_both()
    {
        var approval = Approval(ApprovalStatus.Rejected, Step("Release approvers", ApprovalStatus.Rejected, "No.", group: true, actual: Person("Robin Sample", "robin")));

        var check = PipelineRunRules.StoppedBy(RejectedTimeline()[2], approval)!;

        await Assert.That(check.DecidedBy).IsEqualTo("Robin Sample");
        await Assert.That(PipelineRunRules.ApproverLine(check.Approvers.Single())).StartsWith("Release approvers (Robin Sample) · rejected");
    }

    [Test]
    public async Task A_timed_out_approval_and_another_failed_check_show_as_written()
    {
        var timedOut = PipelineRunRules.Stages(
            RejectedTimeline(),
            new Dictionary<Guid, Approval> { [_approvalCheck] = Approval(ApprovalStatus.TimedOut, Step("Robin Sample", ApprovalStatus.TimedOut)) })[0];
        await Assert.That(PipelineRunRules.StateText(timedOut)).IsEqualTo("approval timed out");
        await Assert.That(PipelineRunRules.Status(timedOut)).IsEqualTo(StatusKind.Waiting);
        await Assert.That(timedOut.IsRejected).IsFalse();

        var business = PipelineRunRules.Stages(RejectedTimeline("Checkpoint.TaskCheck"))[0];
        await Assert.That(PipelineRunRules.StateText(business)).IsEqualTo("check failed: Business hours");
        await Assert.That(PipelineRunRules.Status(business)).IsEqualTo(StatusKind.Waiting);
        await Assert.That(business.NotRunJobs!.Count).IsEqualTo(2);
        await Assert.That(business.CheckUnread).IsFalse();
    }

    [Test]
    public async Task Without_its_approval_the_stage_shows_as_failed_and_is_read_again()
    {
        var unread = PipelineRunRules.Stages(RejectedTimeline())[0];
        await Assert.That(unread.StoppedBy).IsNull();
        await Assert.That(unread.CheckUnread).IsTrue();
        await Assert.That(PipelineRunRules.StateText(unread)).IsEqualTo("failed");
        await Assert.That(PipelineRunRules.Status(unread)).IsEqualTo(StatusKind.Failed);
        await Assert.That(unread.NotRunJobs).IsNull();

        // An approval in a status that does not explain the failure: failed too, as before.
        var other = PipelineRunRules.Stages(
            RejectedTimeline(),
            new Dictionary<Guid, Approval> { [_approvalCheck] = Approval(ApprovalStatus.Approved, Step("Robin Sample", ApprovalStatus.Approved)) })[0];
        await Assert.That(other.StoppedBy).IsNull();
        await Assert.That(other.CheckUnread).IsFalse();
        await Assert.That(PipelineRunRules.StateText(other)).IsEqualTo("failed");
    }

    [Test]
    public async Task An_unread_approval_is_tracked_even_when_another_check_explains_the_stop()
    {
        var records = RejectedTimeline();
        records.Add(Record(Guid.NewGuid(), _checkpoint, "Checkpoint.TaskCheck", "Business hours"));

        var unread = PipelineRunRules.Stages(records)[0];
        await Assert.That(unread.StoppedBy!.Outcome).IsEqualTo(StageCheckOutcome.CheckFailed);
        await Assert.That(unread.CheckUnread).IsFalse();
        await Assert.That(unread.ApprovalUnread).IsTrue();

        var read = PipelineRunRules.Stages(records, new Dictionary<Guid, Approval> { [_approvalCheck] = _rejected })[0];
        await Assert.That(read.IsRejected).IsTrue();
        await Assert.That(read.ApprovalUnread).IsFalse();
    }

    [Test]
    public async Task A_rejected_run_is_not_failed_its_badge_says_rejected_and_rerun_is_worded_as_a_retry()
    {
        var stages = PipelineRunRules.Stages(RejectedTimeline(), new Dictionary<Guid, Approval> { [_approvalCheck] = _rejected });
        var run = new PipelineRunSnapshot(
            9125, 50, "web Deploy", "release-20261214.1", RunState.Completed, RunResult.Failed, "refs/tags/v2.4", null, null, null,
            "Alex Example", "Manual", _rejectedAt.AddHours(-2), _rejectedAt.AddHours(-2), _rejectedAt, null, stages);

        await Assert.That(run.IsRejected).IsTrue();
        await Assert.That(PipelineRunRules.Status(run)).IsEqualTo(StatusKind.Neutral);
        await Assert.That(PipelineRunRules.StateText(run)).IsEqualTo("Failed");
        await Assert.That(PipelineRunRules.StageBadge(run)).IsEqualTo(("Deploy to Prod rejected", BadgeTone.Neutral));
        await Assert.That(PipelineRunRules.BranchText(run.SourceBranch, null)).IsEqualTo("v2.4");
        await Assert.That(RerunFailedJobs.Check(run).CanRun).IsTrue();
        await Assert.That(RerunFailedJobs.Describe(run)).IsSameReferenceAs(PipelineActions.RetryStage);

        // A run where a job really failed stays failed, even with a rejected stage too.
        var mixed = run with { Stages = [.. stages, new StageSnapshot("Smoke", "smoke", 4, StageState.Completed, StageResult.Failed, [new FailedJobSnapshot("Smoke", "boom")])] };
        await Assert.That(mixed.IsRejected).IsFalse();
        await Assert.That(PipelineRunRules.Status(mixed)).IsEqualTo(StatusKind.Failed);

        // Stages not known: failed, as before.
        var unknown = run with { Stages = null };
        await Assert.That(unknown.IsRejected).IsFalse();
        await Assert.That(PipelineRunRules.Status(unknown)).IsEqualTo(StatusKind.Failed);
        await Assert.That(RerunFailedJobs.Describe(unknown)).IsSameReferenceAs(PipelineActions.RerunFailedJobs);
    }

    [Test]
    public async Task A_timed_out_run_stays_with_the_failures_in_a_warning_tone()
    {
        var stages = PipelineRunRules.Stages(
            RejectedTimeline(),
            new Dictionary<Guid, Approval> { [_approvalCheck] = Approval(ApprovalStatus.TimedOut, Step("Robin Sample", ApprovalStatus.TimedOut)) });
        var run = new PipelineRunSnapshot(
            9124, 50, "web Deploy", "release-20261212.1", RunState.Completed, RunResult.Failed, "refs/heads/main", null, null, null,
            "Alex Example", "Manual", _rejectedAt.AddDays(-2), _rejectedAt.AddDays(-2), _rejectedAt, null, stages);

        await Assert.That(run.IsRejected).IsFalse();
        await Assert.That(PipelineRunRules.Status(run)).IsEqualTo(StatusKind.Waiting);
        await Assert.That(PipelineRunRules.StageBadge(run)).IsEqualTo(("Deploy to Prod: approval timed out", BadgeTone.Waiting));
    }
}
