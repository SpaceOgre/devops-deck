using System.Text.Json;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using static DevOpsDeck.App.Tests.Support.TestTimeline;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// Stages cached by an older version of the app are read again (<see cref="PipelineRunList.StageVersion"/>); a failed
/// stage that nothing explains says why (<see cref="PipelineRunRules.UnexplainedLine"/>); and a stage's checks are found
/// however the timeline links them (<see cref="TimelineIndex"/>).
/// </summary>
public class StageCacheAndShapeTests
{
    private const string Timeline9125 = "GET Sample Project/_apis/build/builds/9125/timeline?api-version=7.1";
    private const string Approval9125 = "GET Sample Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a125?$expand=steps&api-version=7.1";

    private static readonly Guid _stage = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0001");
    private static readonly Guid _suite = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0002");
    private static readonly Guid _approvalCheck = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0003");
    private static readonly Guid _phase = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0004");
    private static readonly Guid _job = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0005");
    private static readonly Guid _otherStage = Guid.Parse("5a3c1e00-0000-4000-8000-0000000e0006");
    private static readonly DateTimeOffset _at = TestTimeline.FinishedAt;

    // ---- Stages cached by an older version ----

    // What the version before stopped stages cached for a rejected stage: failed, no check, no jobs.
    private static PipelineRunList OldShape(PipelineRunList current) => new(
        [.. current.Runs.Select(r => r.Id == 9125
            ? r with { Stages = [new StageSnapshot("Deploy to Prod", "deploy_prod", 2, StageState.Completed, StageResult.Failed, [])] }
            : r)]);

    [Test]
    public async Task Stages_cached_in_an_older_shape_are_read_again_and_the_run_comes_out_rejected()
    {
        using var fixtures = new DefaultFixtures();
        var current = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        var old = OldShape(current);
        await Assert.That(old.StageVersion).IsEqualTo(0);
        await Assert.That(old.Runs.Single(r => r.Id == 9125).IsRejected).IsFalse();
        var before = fixtures.Requests.Count;

        var refreshed = await LoadPipelineRuns.RunAsync(fixtures.Connection, old, fixtures.Time, CancellationToken.None);

        var reads = fixtures.Requests.Skip(before).ToList();
        await Assert.That(reads).Contains(Timeline9125);
        await Assert.That(reads).Contains(Approval9125);
        var run = refreshed.Runs.Single(r => r.Id == 9125);
        await Assert.That(run.IsRejected).IsTrue();
        await Assert.That(PipelineRunRules.StageBadge(run)).IsEqualTo(("Deploy to Prod rejected", BadgeTone.Neutral));
        await Assert.That(refreshed.StageVersion).IsEqualTo(PipelineRunList.CurrentStageVersion);
    }

    [Test]
    public async Task Stages_of_the_current_shape_are_kept()
    {
        using var fixtures = new DefaultFixtures();
        var current = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);
        var same = OldShape(current) with { StageVersion = PipelineRunList.CurrentStageVersion };
        var before = fixtures.Requests.Count;

        var refreshed = await LoadPipelineRuns.RunAsync(fixtures.Connection, same, fixtures.Time, CancellationToken.None);

        // Kept as they were: proof that only the version decides.
        await Assert.That(fixtures.Requests.Skip(before)).DoesNotContain(Timeline9125);
        await Assert.That(refreshed.Runs.Single(r => r.Id == 9125).IsRejected).IsFalse();
    }

    [Test]
    public async Task A_cached_list_without_a_version_reads_as_old_and_shows_without_its_stages()
    {
        var json = """{"Runs":[{"Id":1,"PipelineId":2,"Pipeline":"web Deploy","RunName":"r1","State":"Completed","Result":"Failed","SourceBranch":"refs/heads/main","RequestedFor":"Alex Example","Reason":"Manual","Stages":[{"Name":"Deploy to Prod","RefName":"deploy_prod","Order":2,"State":"Completed","Result":"Failed","FailedJobs":[]}]}]}""";

        var list = JsonSerializer.Deserialize(json, PipelinesJsonContext.Default.PipelineRunList)!;

        await Assert.That(list.StageVersion).IsEqualTo(0);
        await Assert.That(list.HasCurrentStages).IsFalse();
        await Assert.That(list.WithCurrentStagesOnly().Runs.Single().Stages).IsNull();

        // Written now, the version goes with it.
        var written = JsonSerializer.Serialize(PipelineRunList.Empty, PipelinesJsonContext.Default.PipelineRunList);
        await Assert.That(written).Contains($"\"StageVersion\":{PipelineRunList.CurrentStageVersion}");
        await Assert.That(PipelineRunList.Empty.WithCurrentStagesOnly()).IsSameReferenceAs(PipelineRunList.Empty);
    }

    // ---- A failed stage nothing explains ----

    private static Approval Approval(ApprovalStatus status) =>
        new(_approvalCheck, status, _at, _at, ApprovalExecutionOrder.AnyOrder, 1, null, null,
            [new ApprovalStep(new IdentityRef("alex", "Alex Example", null, null, null), new IdentityRef("alex", "Alex Example", null, null, null), status, "No.", null, _at, 1, ApprovalPermissions.View)],
            ApprovalPermissions.View, null);

    private static StageSnapshot Prod(IReadOnlyList<TimelineRecord> records, Approval? approval = null, string? error = null) =>
        PipelineRunRules.Stages(
            records,
            approval is null ? null : new Dictionary<Guid, Approval> { [_approvalCheck] = approval },
            error is null ? null : new Dictionary<Guid, string> { [_approvalCheck] = error })
            .Single(s => s.Name == "Deploy to Prod");

    private static List<TimelineRecord> WithApprovalCheck(TaskResult checkResult = TaskResult.Failed) =>
    [
        Record(_stage, null, "Stage", "Deploy to Prod"),
        Record(_suite, _stage, "Checkpoint", "Checkpoint"),
        Record(_approvalCheck, _suite, TimelineIndex.ApprovalCheckType, "Approval", checkResult),
    ];

    [Test]
    public async Task No_check_in_the_timeline_says_so()
    {
        var stage = Prod([Record(_stage, null, "Stage", "Deploy to Prod")]);

        await Assert.That(stage.Unexplained!.Reason).IsEqualTo(StageUnexplainedReason.NoCheckFound);
        await Assert.That(StageRow.From(stage).UnexplainedLine).IsEqualTo("No job failed and no check was found in the run's timeline.");
        await Assert.That(StageRow.From(stage).HasUnexplainedLine).IsTrue();
    }

    [Test]
    public async Task Checks_that_all_passed_say_so()
    {
        var stage = Prod(WithApprovalCheck(TaskResult.Succeeded));

        await Assert.That(PipelineRunRules.UnexplainedLine(stage.Unexplained!))
            .IsEqualTo("No job failed, and none of its checks in the run's timeline failed.");
    }

    [Test]
    public async Task An_approval_that_could_not_be_read_names_the_error()
    {
        var stage = Prod(WithApprovalCheck(), error: "Azure DevOps refused the request (403): the token lacks a permission.");

        await Assert.That(stage.CheckUnread).IsTrue();
        await Assert.That(PipelineRunRules.UnexplainedLine(stage.Unexplained!))
            .IsEqualTo("No job failed. Its approval could not be read: Azure DevOps refused the request (403): the token lacks a permission.");

        // Without a message (the error was not kept), it still says which case it is.
        await Assert.That(PipelineRunRules.UnexplainedLine(Prod(WithApprovalCheck()).Unexplained!))
            .IsEqualTo("No job failed. Its approval could not be read: it was not read");
    }

    [Test]
    public async Task An_approval_in_a_status_that_does_not_explain_it_names_the_status()
    {
        var approved = Prod(WithApprovalCheck(), Approval(ApprovalStatus.Approved));
        await Assert.That(PipelineRunRules.UnexplainedLine(approved.Unexplained!))
            .IsEqualTo("No job failed. Its approval's status is 'approved', which the app does not read as rejected or timed out.");

        var unknown = Prod(WithApprovalCheck(), Approval(ApprovalStatus.Unknown));
        await Assert.That(unknown.Unexplained!.Detail).IsEqualTo("a status the app does not know");
    }

    [Test]
    public async Task A_check_that_ended_otherwise_names_its_result()
    {
        List<TimelineRecord> records =
        [
            Record(_stage, null, "Stage", "Deploy to Prod"),
            Record(_suite, _stage, "Checkpoint", "Checkpoint"),
            Record(Guid.NewGuid(), _suite, "Checkpoint.TaskCheck", "Business hours", TaskResult.Abandoned),
        ];

        await Assert.That(PipelineRunRules.UnexplainedLine(Prod(records).Unexplained!))
            .IsEqualTo("No job failed. Its check 'Business hours' ended as 'abandoned'.");

        records[2] = records[2] with { Result = TaskResult.Unknown, State = TimelineRecordState.InProgress };
        await Assert.That(PipelineRunRules.UnexplainedLine(Prod(records).Unexplained!))
            .IsEqualTo("No job failed. Its check 'Business hours' ended as 'no result'.");
    }

    [Test]
    public async Task A_stage_with_a_failed_job_or_a_known_stop_has_no_such_line()
    {
        List<TimelineRecord> failedJob =
        [
            Record(_stage, null, "Stage", "Deploy to Prod"),
            Record(_phase, _stage, "Phase", "Prod"),
            Record(_job, _phase, "Job", "Deploy web"),
        ];
        await Assert.That(Prod(failedJob).Unexplained).IsNull();
        await Assert.That(StageRow.From(Prod(failedJob)).HasUnexplainedLine).IsFalse();
        await Assert.That(Prod(WithApprovalCheck(), Approval(ApprovalStatus.Rejected)).Unexplained).IsNull();

        // Nor a stage that did not fail.
        await Assert.That(Prod([Record(_stage, null, "Stage", "Deploy to Prod", TaskResult.Succeeded)]).Unexplained).IsNull();
    }

    // ---- Timeline shapes ----

    [Test]
    public async Task An_approval_check_directly_under_the_stage_is_found()
    {
        List<TimelineRecord> records =
        [
            Record(_stage, null, "Stage", "Deploy to Prod"),
            Record(_approvalCheck, _stage, TimelineIndex.ApprovalCheckType, "Approval"),
        ];

        await Assert.That(PipelineRunRules.ApprovalChecksToRead(records)).IsEquivalentTo([_approvalCheck]);
        await Assert.That(Prod(records, Approval(ApprovalStatus.Rejected)).IsRejected).IsTrue();
        await Assert.That(LoadApprovals.WaitingStage(records, _approvalCheck).Stage?.Id).IsEqualTo(_stage);
    }

    [Test]
    [Arguments(null, "Deploy_Prod")]
    [Arguments("Deploy to Prod", "Checkpoint")]
    [Arguments("Checkpoint", "Deploy_Prod.Checkpoint")]
    public async Task A_check_suite_beside_the_stage_is_matched_by_the_name_or_identifier_it_carries(string? name, string identifier)
    {
        List<TimelineRecord> records =
        [
            Record(_otherStage, null, "Stage", "Deploy to Test", TaskResult.Succeeded, identifier: "Deploy_Test"),
            Record(_stage, null, "Stage", "Deploy to Prod", identifier: "Deploy_Prod"),
            Record(_suite, null, "Checkpoint", name ?? "Checkpoint", identifier: identifier),
            Record(_approvalCheck, _suite, TimelineIndex.ApprovalCheckType, "Approval"),
        ];

        await Assert.That(PipelineRunRules.ApprovalChecksToRead(records)).IsEquivalentTo([_approvalCheck]);
        var stage = Prod(records, Approval(ApprovalStatus.Rejected));
        await Assert.That(stage.IsRejected).IsTrue();
        await Assert.That(LoadApprovals.WaitingStage(records, _approvalCheck)).IsEqualTo((records[1], (Guid?)_suite));
    }

    [Test]
    public async Task A_check_beside_every_stage_that_names_none_is_not_given_to_one()
    {
        List<TimelineRecord> records =
        [
            Record(_stage, null, "Stage", "Deploy to Prod"),
            Record(_suite, null, "Checkpoint", "Checkpoint", identifier: "Checkpoint"),
            Record(_approvalCheck, _suite, TimelineIndex.ApprovalCheckType, "Approval"),
        ];

        await Assert.That(PipelineRunRules.ApprovalChecksToRead(records)).IsEmpty();
        await Assert.That(Prod(records).Unexplained!.Reason).IsEqualTo(StageUnexplainedReason.NoCheckFound);
        await Assert.That(LoadApprovals.WaitingStage(records, _approvalCheck)).IsEqualTo(((TimelineRecord?)null, (Guid?)_suite));
    }

    [Test]
    public async Task A_rejected_stage_without_job_records_is_rejected_and_says_no_job_was_recorded()
    {
        var stage = Prod(WithApprovalCheck(), Approval(ApprovalStatus.Rejected));

        await Assert.That(stage.IsRejected).IsTrue();
        await Assert.That(stage.NotRunJobs!).IsEmpty();
        await Assert.That(stage.NoJobsRecorded).IsTrue();
        var row = StageRow.From(stage);
        await Assert.That(row.HasNotRunJobs).IsFalse();
        await Assert.That(row.NoJobsLine).StartsWith("No job of this stage was recorded");
    }

    [Test]
    public async Task A_stage_that_was_not_stopped_says_nothing_about_recorded_jobs()
    {
        var stage = Prod([Record(_stage, null, "Stage", "Deploy to Prod", TaskResult.Succeeded)]);

        await Assert.That(stage.NoJobsRecorded).IsFalse();
        await Assert.That(StageRow.From(stage).NoJobsLine).IsNull();
    }

    // ---- How the jobs of a stage that never started may be recorded (not documented) ----

    [Test]
    public async Task Phases_without_job_records_count_as_one_job_each_named_by_the_phase()
    {
        List<TimelineRecord> records =
        [
            .. WithApprovalCheck(),
            Record(_phase, _stage, "Phase", "Deploy web", TaskResult.Unknown, TimelineRecordState.Pending) with { Order = 1 },
            Record(Guid.NewGuid(), _stage, "Phase", "Smoke tests", TaskResult.Skipped) with { Order = 2 },
            Record(Guid.NewGuid(), _stage, "Phase", "Purge CDN", TaskResult.Abandoned) with { Order = 3 },
        ];

        var stage = Prod(records, Approval(ApprovalStatus.Rejected));

        await Assert.That(stage.NotRunJobs!).IsEquivalentTo(["Deploy web", "Smoke tests", "Purge CDN"], CollectionOrdering.Matching);
        await Assert.That(stage.NoJobsRecorded).IsFalse();
    }

    [Test]
    public async Task With_job_records_the_jobs_are_listed_and_not_their_phase()
    {
        List<TimelineRecord> records =
        [
            .. WithApprovalCheck(),
            Record(_phase, _stage, "Phase", "Prod", TaskResult.Unknown, TimelineRecordState.Pending),
            Record(_job, _phase, "Job", "Deploy web", TaskResult.Unknown, TimelineRecordState.Pending),
        ];

        await Assert.That(Prod(records, Approval(ApprovalStatus.Rejected)).NotRunJobs!).IsEquivalentTo(["Deploy web"]);
    }

    [Test]
    public async Task Job_and_phase_records_outside_every_stage_are_found_by_the_stages_identifier()
    {
        List<TimelineRecord> records =
        [
            .. WithApprovalCheck(),
            // Another stage's job must not be taken.
            Record(_otherStage, null, "Stage", "Deploy to Test", TaskResult.Succeeded),
            Record(Guid.NewGuid(), null, "Job", "Test job", TaskResult.Unknown, TimelineRecordState.Pending, "Deploy_to_Test.Test_job"),
            // Without a parent, named Deploy_to_Prod.*: its phase and that phase's job (the job's identifier names no stage).
            Record(_phase, null, "Phase", "Prod", TaskResult.Unknown, TimelineRecordState.Pending, "Deploy_to_Prod.__default"),
            Record(_job, _phase, "Job", "Deploy web", TaskResult.Unknown, TimelineRecordState.Pending, "__default") with { Order = 1 },
            Record(Guid.NewGuid(), null, "Job", "Smoke tests", TaskResult.Canceled, TimelineRecordState.Completed, "Deploy_to_Prod.Smoke_tests") with { Order = 2 },
        ];

        var stage = Prod(records, Approval(ApprovalStatus.Rejected));

        await Assert.That(stage.NotRunJobs!).IsEquivalentTo(["Deploy web", "Smoke tests"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_phase_or_job_that_ran_is_not_listed()
    {
        List<TimelineRecord> records =
        [
            .. WithApprovalCheck(),
            Record(_phase, _stage, "Phase", "Prepare", TaskResult.Succeeded),
            Record(Guid.NewGuid(), _stage, "Phase", "Deploy web", TaskResult.Unknown, TimelineRecordState.Pending),
        ];

        await Assert.That(Prod(records, Approval(ApprovalStatus.Rejected)).NotRunJobs!).IsEquivalentTo(["Deploy web"]);
    }

    [Test]
    public async Task The_fixtures_timed_out_stage_lists_its_phases_one_linked_only_by_identifier()
    {
        using var fixtures = new DefaultFixtures();

        var runs = await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None);

        var stage = runs.Runs.Single(r => r.Id == 9124).Stages!.Single(s => s.Name == "Deploy to Test");
        await Assert.That(stage.StoppedBy!.Outcome).IsEqualTo(StageCheckOutcome.ApprovalTimedOut);
        await Assert.That(stage.NotRunJobs!).IsEquivalentTo(["Migrate database", "Deploy api"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task An_approval_check_not_marked_completed_on_a_failed_stage_is_still_read()
    {
        var records = WithApprovalCheck(TaskResult.Unknown);
        records[2] = records[2] with { State = TimelineRecordState.InProgress };

        await Assert.That(PipelineRunRules.ApprovalChecksToRead(records)).IsEquivalentTo([_approvalCheck]);
        await Assert.That(Prod(records, Approval(ApprovalStatus.Rejected)).IsRejected).IsTrue();
    }

    [Test]
    public async Task Never_run_jobs_with_any_unfinished_result_are_listed_in_order()
    {
        List<TimelineRecord> records =
        [
            .. WithApprovalCheck(),
            Record(_phase, _stage, "Phase", "Prod", TaskResult.Unknown, TimelineRecordState.Pending),
            Record(_job, _phase, "Job", "Deploy web", TaskResult.Unknown, TimelineRecordState.Pending) with { Order = 1 },
            Record(Guid.NewGuid(), _phase, "Job", "Smoke tests", TaskResult.Skipped) with { Order = 2 },
            Record(Guid.NewGuid(), _phase, "Job", "Purge CDN", TaskResult.Canceled) with { Order = 3 },
        ];

        var stage = Prod(records, Approval(ApprovalStatus.Rejected));

        await Assert.That(stage.NotRunJobs!).IsEquivalentTo(["Deploy web", "Smoke tests", "Purge CDN"], CollectionOrdering.Matching);
    }
}
