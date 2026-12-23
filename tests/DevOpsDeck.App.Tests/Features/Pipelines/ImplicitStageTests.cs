using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// A pipeline whose YAML has no stages gets one stage from Azure DevOps named <c>__default</c>, which its own pages never
/// show. The app does not either: the row's badge names the job, the pane's section is "Jobs", a notification names the
/// failed job, and the actions still send to the stage underneath. A run with real stages is unchanged, also with one.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ImplicitStageTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static PipelineRunSnapshot Run(RunState state, RunResult result, params StageSnapshot[] stages) => new(
        7, 1, "docs-site CI", "20261214.1", state, state == RunState.Completed ? result : RunResult.None, "refs/heads/main", null, null, null,
        "Alex Example", "Push", _now.AddHours(-1), _now.AddHours(-0.9), state == RunState.Completed ? _now.AddMinutes(-5) : null, null, stages);

    private static JobSnapshot Job(string name, int order, StageState state, StageResult result) =>
        new(Guid.NewGuid(), name, order, state, result, _now.AddMinutes(-20), state == StageState.Completed ? _now.AddMinutes(-10) : null, null, null, []);

    private static StageSnapshot Implicit(StageState state, StageResult result, IReadOnlyList<FailedJobSnapshot>? failed = null, params JobSnapshot[] jobs) =>
        new(PipelineRunRules.ImplicitStageName, PipelineRunRules.ImplicitStageName, 1, state, result, failed ?? [], Jobs: jobs);

    private static StageCheckSnapshot Check(StageCheckOutcome outcome) => new(outcome, "Approval", null, null, null, []);

    [Test]
    public async Task Only_the_exact_name_is_the_implicit_stage()
    {
        await Assert.That(PipelineRunRules.IsImplicitStage("__default")).IsTrue();
        await Assert.That(PipelineRunRules.IsImplicitStage("build.__default")).IsFalse(); // a phase's identifier
        await Assert.That(PipelineRunRules.IsImplicitStage("__Default")).IsFalse();
        await Assert.That(PipelineRunRules.IsImplicitStage("build")).IsFalse();
        await Assert.That(PipelineRunRules.IsImplicitStage(null)).IsFalse();
    }

    [Test]
    public async Task The_badge_names_the_running_or_failed_job_or_says_nothing()
    {
        var running = Run(RunState.Running, RunResult.None, Implicit(
            StageState.Running, StageResult.None, null,
            Job("Build site", 1, StageState.Completed, StageResult.Succeeded),
            Job("Check links", 2, StageState.Running, StageResult.None)));
        await Assert.That(PipelineRunRules.StageBadge(running)).IsEqualTo(("Check links", BadgeTone.Running));
        await Assert.That(PipelineRunRules.StageBadgeCompact(running)).IsEqualTo("Check links");
        await Assert.That(PipelineRunRules.StageBadgeToolTip(running)).IsEqualTo("Job: Check links"); // a review finding: it said "Stage: Check links"

        // Running, with no job started yet: nothing to say beyond the row's state.
        var starting = Run(RunState.Running, RunResult.None, Implicit(StageState.Running, StageResult.None, null, Job("Build site", 1, StageState.Pending, StageResult.None)));
        await Assert.That(PipelineRunRules.StageBadge(starting).Text).IsEmpty();
        await Assert.That(PipelineRunRules.StageBadgeCompact(starting)).IsEmpty();

        var waiting = Run(RunState.Running, RunResult.None, Implicit(StageState.Running, StageResult.None) with { AwaitingApproval = true });
        await Assert.That(PipelineRunRules.StageBadge(waiting)).IsEqualTo(("Waiting for approval", BadgeTone.Waiting));
        await Assert.That(PipelineRunRules.StageBadgeCompact(waiting)).IsEqualTo("Approval");
        await Assert.That(PipelineRunRules.StageBadgeToolTip(waiting)).IsEqualTo("Waiting for approval");

        var failed = Run(RunState.Completed, RunResult.Failed, Implicit(StageState.Completed, StageResult.Failed, [new("Check links", "1 broken link.")]));
        await Assert.That(PipelineRunRules.StageBadge(failed)).IsEqualTo(("Check links", BadgeTone.Failed));
        await Assert.That(PipelineRunRules.StageBadgeCompact(failed)).IsEqualTo("Check links");
        await Assert.That(PipelineRunRules.StageBadgeToolTip(failed)).IsEqualTo("Job: Check links");

        var noJob = Run(RunState.Completed, RunResult.Failed, Implicit(StageState.Completed, StageResult.Failed));
        await Assert.That(PipelineRunRules.StageBadge(noJob).Text).IsEmpty();
        await Assert.That(PipelineRunRules.StageBadgeToolTip(noJob)).IsEmpty();

        var stopped = Implicit(StageState.Completed, StageResult.Failed);
        await Assert.That(PipelineRunRules.StageBadge(Run(RunState.Completed, RunResult.Failed, stopped with { StoppedBy = Check(StageCheckOutcome.ApprovalRejected) })))
            .IsEqualTo(("Rejected", BadgeTone.Neutral));
        await Assert.That(PipelineRunRules.StageBadgeToolTip(Run(RunState.Completed, RunResult.Failed, stopped with { StoppedBy = Check(StageCheckOutcome.ApprovalRejected) })))
            .IsEqualTo("Rejected");
        await Assert.That(PipelineRunRules.StageBadge(Run(RunState.Completed, RunResult.Failed, stopped with { StoppedBy = Check(StageCheckOutcome.ApprovalTimedOut) })))
            .IsEqualTo(("Approval timed out", BadgeTone.Waiting));
        await Assert.That(PipelineRunRules.StageBadge(Run(RunState.Completed, RunResult.Failed, stopped with { StoppedBy = Check(StageCheckOutcome.CheckFailed) })))
            .IsEqualTo(("Check failed", BadgeTone.Waiting));
    }

    [Test]
    public async Task A_run_with_one_real_stage_still_names_it()
    {
        var stage = new StageSnapshot("Build", "build", 1, StageState.Completed, StageResult.Failed, [new("Compile", null)]);
        var run = Run(RunState.Completed, RunResult.Failed, stage);

        await Assert.That(run.HasOnlyImplicitStage).IsFalse();
        await Assert.That(PipelineRunRules.StageBadge(run)).IsEqualTo(("Build", BadgeTone.Failed));
        await Assert.That(PipelineRunRules.StageBadgeToolTip(run)).IsEqualTo("Stage: Build");
        await Assert.That(PipelineRunRules.FailedName(run)).IsEqualTo("Build");
        await Assert.That(StageRow.From(stage).IsImplicit).IsFalse();
    }

    [Test]
    public async Task The_failure_notification_names_the_job()
    {
        var run = Run(RunState.Completed, RunResult.Failed, Implicit(StageState.Completed, StageResult.Failed, [new("Check links", null)]));

        var result = PipelineNotifications.RunFailed(new PipelineRunList([run]), new NotificationContext(null, _now, _ => false));

        await Assert.That(result.Events.Single().WithTitles.Body).IsEqualTo("docs-site CI 20261214.1 · Check links");
        await Assert.That(PipelineRunRules.FailedName(run with { Stages = [Implicit(StageState.Completed, StageResult.Failed)] })).IsNull();
    }

    [Test]
    public async Task An_approval_at_the_implicit_stage_names_the_job_waiting()
    {
        var stage = Implicit(StageState.Running, StageResult.None, null, Job("Deploy site", 1, StageState.Pending, StageResult.None)) with { AwaitingApproval = true };
        var approval = new ApprovalSnapshot(
            Guid.NewGuid(), ApproverStatus.Pending, _now, Run(RunState.Running, RunResult.None, stage), "docs-site CI", "__default", "__default",
            null, "Docs", "environment", null, null, 0, false, null, [], false, [], true, false, null, null);

        await Assert.That(approval.StageText).IsEqualTo("Deploy site");
        await Assert.That(approval.Waiting).IsEqualTo("Deploy site · Docs");
        await Assert.That(approval.ShortLabel).IsEqualTo("Deploy site");
        await Assert.That(approval.StageFactLabel).IsEqualTo("Job");
        await Assert.That(ApproveDeployment.Consequence(approval)).IsEqualTo("Your approval completes it: Deploy site starts on Docs, unless another check still waits.");
        await Assert.That(RejectDeployment.Consequence(approval)).StartsWith("Deploy site does not run and the run ends as failed. ");
        await Assert.That((approval with { Run = null }).StageText).IsEqualTo("the run's jobs");
        await Assert.That((approval with { Stage = "Deploy", StageRefName = "deploy" }).StageText).IsEqualTo("Deploy");
    }

    // A review finding: with two jobs under the approval it named only the first, and the sentences broke ("the jobs
    // starts", "the jobs fails without running its jobs, the stages after it are skipped").
    [Test]
    public async Task An_approval_at_the_implicit_stage_with_two_jobs_names_the_runs_jobs()
    {
        using var fixtures = new DefaultFixtures();
        var stage = Implicit(StageState.Running, StageResult.None, null,
            Job("Deploy site", 1, StageState.Pending, StageResult.None),
            Job("Purge the cache", 2, StageState.Pending, StageResult.None)) with
        { AwaitingApproval = true };
        var approval = new ApprovalSnapshot(
            Guid.NewGuid(), ApproverStatus.Pending, _now, Run(RunState.Running, RunResult.None, stage), "docs-site CI", "__default", "__default",
            null, "Docs", "environment", null, null, 0, false, null, [], false, [], true, false, null, null);

        await Assert.That(approval.StageText).IsEqualTo("the run's jobs");
        await Assert.That(approval.Waiting).IsEqualTo("The run's jobs · Docs");
        await Assert.That(approval.ShortLabel).IsEqualTo("Jobs");
        await Assert.That(approval.StageFactLabel).IsEqualTo("Jobs");
        var row = new ApprovalRowViewModel(approval.Id);
        row.Update(approval, _now);
        await Assert.That(row.Name).IsEqualTo("The jobs of docs-site CI 20261214.1");

        var approve = ApproveDeployment.Create(fixtures.Connection, approval, null);
        await Assert.That(approve.Title).IsEqualTo("Approve the jobs of docs-site CI 20261214.1?");
        await Assert.That(approve.Consequence).IsEqualTo("Your approval completes it: the run's jobs start on Docs, unless another check still waits.");
        var reject = RejectDeployment.Create(fixtures.Connection, approval, null);
        await Assert.That(reject.Title).IsEqualTo("Reject the jobs of docs-site CI 20261214.1?");
        await Assert.That(reject.Consequence).IsEqualTo(
            "The run's jobs do not run and the run ends as failed. One rejection is enough, whatever the other approvers answer. The run can only continue if someone retries it, which asks for approval again.");

        var result = PipelineNotifications.ApprovalWaiting(new ApprovalList([approval]), new NotificationContext(null, _now, _ => false));
        await Assert.That(result.Events.Single().WithTitles.Body).IsEqualTo("docs-site CI 20261214.1: The run's jobs · Docs");
        await Assert.That(result.Events.Single().IdsOnly.Body).IsEqualTo("Run 7 · The run's jobs");
    }

    [Test]
    public async Task An_approval_at_a_real_single_stage_is_unchanged()
    {
        using var fixtures = new DefaultFixtures();
        var stage = new StageSnapshot("Deploy to Prod", "deploy_prod", 1, StageState.Running, StageResult.None, [],
            Jobs: [Job("Deploy", 1, StageState.Pending, StageResult.None), Job("Smoke test", 2, StageState.Pending, StageResult.None)]) with
        { AwaitingApproval = true };
        var approval = new ApprovalSnapshot(
            Guid.NewGuid(), ApproverStatus.Pending, _now, Run(RunState.Running, RunResult.None, stage), "docs-site CI", "Deploy to Prod", "deploy_prod",
            null, "Prod", "environment", null, null, 0, false, null, [], false, [], true, false, null, null);

        await Assert.That(approval.StageText).IsEqualTo("Deploy to Prod");
        await Assert.That(approval.Waiting).IsEqualTo("Deploy to Prod · Prod");
        await Assert.That(approval.ShortLabel).IsEqualTo("Deploy to Prod");
        await Assert.That(approval.StageFactLabel).IsEqualTo("Stage");
        await Assert.That(ApproveDeployment.Create(fixtures.Connection, approval, null).Title).IsEqualTo("Approve Deploy to Prod of docs-site CI 20261214.1?");
        await Assert.That(ApproveDeployment.Consequence(approval))
            .IsEqualTo("Your approval completes it: Deploy to Prod starts on Prod and its jobs run, unless another check on the stage still waits.");
        await Assert.That(RejectDeployment.Consequence(approval)).StartsWith("Deploy to Prod fails without running its jobs, the stages after it are skipped");
    }

    [Test]
    public async Task The_pane_lists_the_jobs_and_the_rerun_still_goes_to_the_stage()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new PipelinesViewModel(test.Services.Connection.Current!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        // 9146 is read on selection: its one stage is the implicit __default, with "Build site" and "Check links".
        await Assert.That(page.StartAction("select-run:9146")).IsTrue();
        await page.WhenLoadedAsync();
        await page.Panel.Detail.Timeline.Loaded;
        var row = page.Panel.Detail.Selected!;
        await Assert.That(row.Snapshot!.HasOnlyImplicitStage).IsTrue();
        await Assert.That(row.SectionTitle).IsEqualTo("Jobs");
        await Assert.That(row.SectionCount).IsEqualTo(2);
        await Assert.That(row.Stages.Single().IsImplicit).IsTrue();
        await Assert.That(row.Stages.Single().Jobs.Select(j => j.Name)).IsEquivalentTo(["Check links"]);
        await Assert.That(row.Stages.Single().MoreJobs!.Text).IsEqualTo("1 job succeeded");
        await Assert.That(row.StageBadge).IsEqualTo("Check links");
        await Assert.That(row.StageBadge.Contains("__default", StringComparison.Ordinal)).IsFalse();

        // The job's log opens as under any stage; its header names the job alone.
        await Assert.That(page.StartAction("open-job:Check links")).IsTrue();
        await page.Panel.Detail.JobLog.Loaded;
        await Assert.That(page.Panel.Detail.JobLog.Title).IsEqualTo("Check links");

        // The steps column names no stage: the implicit one has no header, its jobs are not indented.
        var outline = page.Panel.Detail.JobLog.Outline;
        await Assert.That(outline.OfType<LogStageRow>()).IsEmpty();
        await Assert.That(outline.OfType<LogJobRow>().Select(j => j.Name)).IsEquivalentTo(["Check links", "Build site"]);
        await Assert.That(outline.OfType<LogJobRow>().Any(j => j.IsNested)).IsFalse();
        await Assert.That(outline.Any(o => o.ToString()!.Contains("__default", StringComparison.Ordinal))).IsFalse();

        // Even with a named stage's jobs beside it, the implicit stage gets no header and does not group the column.
        var named = new StageRow("Publish", StatusKind.Succeeded, "succeeded", [])
        {
            Jobs = [new JobRow(new JobSnapshot(Guid.NewGuid(), "Upload", 1, StageState.Completed, StageResult.Succeeded, null, null, null, null, []), "Publish", null)],
        };
        page.Panel.Detail.JobLog.Update([.. row.Stages, named]);
        await Assert.That(outline.OfType<LogStageRow>()).IsEmpty();
        await Assert.That(outline.OfType<LogJobRow>().Count()).IsEqualTo(3);
        await Assert.That(page.Panel.Detail.JobLog.Document!.Lines.Any(l => l.Text.Contains("broken link", StringComparison.Ordinal))).IsTrue();
        page.Panel.Detail.JobLog.CloseCommand.Execute(null);

        // The rerun names the failed job, and is sent to the implicit stage, as Azure DevOps takes it.
        await Assert.That(page.StartAction(PipelineActions.RerunFailedJobs.Name)).IsTrue();
        var action = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That(action.Title).IsEqualTo("Rerun the failed jobs of docs-site CI 20261212.7?");
        await Assert.That(action.Consequence).IsEqualTo("The failed job Check links runs again; jobs that succeeded are kept.");
        test.Services.Actions.Confirm();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(fixtures.Bodies.Single(b => b.Method == "PATCH").Uri).EndsWith("/_apis/build/builds/9146/stages/__default?api-version=7.1");
        page.OnHidden();
    }

    // A review finding: "stage" wording left on a run without stages, and a "Jobs 3" count over one listed job and a
    // "did not run" list of two.
    [Test]
    public async Task A_stopped_run_without_stages_says_jobs_and_counts_what_it_lists()
    {
        using var fixtures = new DefaultFixtures();
        var stopped = new StageSnapshot(
            PipelineRunRules.ImplicitStageName, PipelineRunRules.ImplicitStageName, 1, StageState.Completed, StageResult.Failed, [],
            StoppedBy: Check(StageCheckOutcome.ApprovalTimedOut), NotRunJobs: ["Deploy site", "Purge the cache"],
            Jobs: [Job("Build site", 1, StageState.Completed, StageResult.Succeeded), Job("Deploy site", 2, StageState.Pending, StageResult.None),
                Job("Purge the cache", 3, StageState.Pending, StageResult.None)]);
        var run = Run(RunState.Completed, RunResult.Failed, stopped);

        var row = StageRow.From(stopped);
        await Assert.That(row.JobCount).IsEqualTo(1);
        await Assert.That(row.NotRunJobs.Count).IsEqualTo(2);
        await Assert.That(StageRow.From(stopped with { Jobs = [], NoJobsRecorded = true, NotRunJobs = [] }).NoJobsLine)
            .IsEqualTo("No job of this run was recorded in its timeline; open the run in the browser to see its jobs.");

        // R's wording: "Retry jobs", in the button, the palette and the footer.
        await Assert.That(RerunFailedJobs.Describe(run)).IsSameReferenceAs(PipelineActions.RetryJobs);
        await Assert.That(PipelineActions.RetryJobs.Title).IsEqualTo("Pipeline run: retry the stopped jobs");
        await Assert.That(PipelineActions.RetryJobs.Label).IsEqualTo("Retry jobs");

        var running = Run(RunState.Running, RunResult.None, Implicit(StageState.Running, StageResult.None, null, Job("Build site", 1, StageState.Running, StageResult.None)));
        await Assert.That(CancelPipelineRun.Create(fixtures.Connection, running, null).Consequence)
            .StartsWith("The job in progress is stopped and the run's remaining jobs do not run.");

        // A real single stage is unchanged.
        var real = stopped with { Name = "Deploy", RefName = "deploy" };
        await Assert.That(StageRow.From(real with { Jobs = [], NoJobsRecorded = true, NotRunJobs = [] }).NoJobsLine).IsEqualTo(PipelineRunRules.NoJobsRecordedLine);
        await Assert.That(RerunFailedJobs.Describe(Run(RunState.Completed, RunResult.Failed, real))).IsSameReferenceAs(PipelineActions.RetryStage);
        await Assert.That(CancelPipelineRun.Create(fixtures.Connection, Run(RunState.Running, RunResult.None, real with { State = StageState.Running }), null).Consequence)
            .StartsWith("The job in progress is stopped and the run's remaining stages do not run.");
    }

    [Test]
    public async Task Retrying_a_stopped_implicit_stage_says_the_jobs_run_again()
    {
        using var fixtures = new DefaultFixtures();
        var run = Run(RunState.Completed, RunResult.Failed, Implicit(StageState.Completed, StageResult.Failed) with { StoppedBy = Check(StageCheckOutcome.ApprovalTimedOut) });

        var action = RerunFailedJobs.Create(fixtures.Connection, run, null);

        await Assert.That(action.Title).IsEqualTo("Retry docs-site CI 20261214.1?");
        await Assert.That(action.Consequence).IsEqualTo(
            "The run's jobs run again from their checks (an approval that timed out stopped them before they ran). Its approval is asked for again: nothing deploys until an approver approves.");
        await Assert.That(action.ConfirmText).IsEqualTo("Retry the jobs");
        await Assert.That(action.Details).Contains("/_apis/build/builds/7/stages/__default?api-version=7.1");
        await Assert.That(RerunFailedJobs.Check(Run(RunState.Completed, RunResult.Succeeded, Implicit(StageState.Completed, StageResult.Succeeded))).Reason)
            .IsEqualTo("Nothing in this run failed.");
    }
}
