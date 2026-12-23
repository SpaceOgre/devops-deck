using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

public class PipelineRunRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static PipelineRunSnapshot Run(
        int id,
        RunState state = RunState.Completed,
        RunResult result = RunResult.Failed,
        int pipeline = 1,
        string branch = "refs/heads/main",
        double queuedHoursAgo = 2,
        double? finishedHoursAgo = 1,
        IReadOnlyList<StageSnapshot>? stages = null) =>
        new(
            id,
            pipeline,
            $"pipeline {pipeline}",
            $"run {id}",
            state,
            state == RunState.Completed ? result : RunResult.None,
            branch,
            PipelineRunRules.PullRequestId(branch),
            null,
            null,
            "Alex Example",
            "Push",
            _now.AddHours(-queuedHoursAgo),
            _now.AddHours(-queuedHoursAgo + 0.1),
            state == RunState.Completed && finishedHoursAgo is { } f ? _now.AddHours(-f) : null,
            null,
            stages);

    private static StageSnapshot Stage(string name, StageState state, StageResult result = StageResult.None, int order = 1) =>
        new(name, name.ToLowerInvariant(), order, state, result, []);

    [Test]
    public async Task Running_runs_come_first_newest_queued_first_then_failures_newest_finished_first()
    {
        var active = new[] { Run(1, RunState.Running, queuedHoursAgo: 3), Run(2, RunState.Queued, queuedHoursAgo: 0.1), Run(3, RunState.Cancelling, queuedHoursAgo: 1) };
        var completed = new[]
        {
            Run(10, result: RunResult.Failed, pipeline: 5, finishedHoursAgo: 5),
            Run(11, result: RunResult.Canceled, pipeline: 2, finishedHoursAgo: 1),
            Run(12, result: RunResult.PartiallySucceeded, pipeline: 3, finishedHoursAgo: 3),
            Run(13, result: RunResult.Succeeded, pipeline: 4, finishedHoursAgo: 2),
        };

        var shown = PipelineRunRules.Select(active, completed, _now);

        await Assert.That(shown.Select(r => r.Id)).IsEquivalentTo([2, 3, 1, 11, 12, 10], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_failure_older_than_the_recent_days_is_left_out()
    {
        var completed = new[]
        {
            Run(1, finishedHoursAgo: (PipelineRunRules.RecentDays * 24) + 1, queuedHoursAgo: 80),
            Run(2, finishedHoursAgo: (PipelineRunRules.RecentDays * 24) - 1, queuedHoursAgo: 75, pipeline: 2),
        };

        await Assert.That(PipelineRunRules.Select([], completed, _now).Select(r => r.Id)).IsEquivalentTo([2]);
    }

    [Test]
    public async Task A_later_success_of_the_same_pipeline_and_branch_hides_the_older_failure()
    {
        var failed = Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9);
        var completed = new[]
        {
            failed,
            Run(2, result: RunResult.Succeeded, queuedHoursAgo: 5, finishedHoursAgo: 4),
        };

        await Assert.That(PipelineRunRules.IsReplaced(failed, completed)).IsTrue();
        await Assert.That(PipelineRunRules.Select([], completed, _now)).IsEmpty();
    }

    [Test]
    public async Task Only_a_later_run_of_the_same_pipeline_on_the_same_branch_replaces_a_failure()
    {
        var completed = new[]
        {
            Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9),
            Run(2, result: RunResult.Succeeded, queuedHoursAgo: 20, finishedHoursAgo: 19), // earlier
            Run(3, result: RunResult.Succeeded, queuedHoursAgo: 5, finishedHoursAgo: 4, branch: "refs/heads/feature/x"), // other branch
            Run(4, result: RunResult.Succeeded, queuedHoursAgo: 5, finishedHoursAgo: 4, pipeline: 2), // other pipeline
            Run(5, result: RunResult.Failed, queuedHoursAgo: 3, finishedHoursAgo: 2), // a later failure: only it shows
        };

        await Assert.That(PipelineRunRules.Select([], completed, _now).Select(r => r.Id)).IsEquivalentTo([5], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(RunState.Queued, RunResult.None, true)]
    [Arguments(RunState.Running, RunResult.None, true)]
    [Arguments(RunState.Completed, RunResult.Succeeded, true)]
    [Arguments(RunState.Completed, RunResult.Failed, true)]
    [Arguments(RunState.Completed, RunResult.Canceled, false)]
    [Arguments(RunState.Completed, RunResult.PartiallySucceeded, false)]
    public async Task A_newer_run_of_the_same_pipeline_and_branch_replaces_a_failure(RunState state, RunResult result, bool replaces)
    {
        var failed = Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9);
        var newer = Run(2, state, result, queuedHoursAgo: 5, finishedHoursAgo: 4);

        await Assert.That(PipelineRunRules.IsReplaced(failed, [failed, newer])).IsEqualTo(replaces);
    }

    [Test]
    [Arguments("test", RunState.Running, RunResult.None, false)]
    [Arguments("test", RunState.Completed, RunResult.Succeeded, false)]
    [Arguments("prod", RunState.Queued, RunResult.None, true)]
    [Arguments("prod", RunState.Running, RunResult.None, true)]
    [Arguments("prod", RunState.Completed, RunResult.Succeeded, true)]
    [Arguments("prod", RunState.Completed, RunResult.Failed, false)]
    [Arguments("prod", RunState.Completed, RunResult.Canceled, false)]
    [Arguments(null, RunState.Completed, RunResult.Succeeded, false)]
    public async Task A_deploy_pipelines_failure_is_replaced_only_by_a_good_run_with_the_same_parameters(
        string? parameters, RunState state, RunResult result, bool replaces)
    {
        var failed = Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9) with { ParametersKey = "prod" };
        var newer = Run(2, state, result, queuedHoursAgo: 5, finishedHoursAgo: 4) with { ParametersKey = parameters };

        await Assert.That(PipelineRunRules.IsReplaced(failed, [failed, newer], new HashSet<int> { 1 })).IsEqualTo(replaces);
    }

    [Test]
    public async Task A_deploy_failure_with_unknown_parameters_stays_and_without_a_profile_the_usual_rule_holds()
    {
        var failed = Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9);
        var newer = Run(2, result: RunResult.Succeeded, queuedHoursAgo: 5, finishedHoursAgo: 4);

        await Assert.That(PipelineRunRules.IsReplaced(failed, [failed, newer], new HashSet<int> { 1 })).IsFalse();
        await Assert.That(PipelineRunRules.IsReplaced(failed, [failed, newer])).IsTrue();
    }

    [Test]
    public async Task A_rejected_run_replaces_no_failure_but_an_older_rejection()
    {
        var failed = Run(1, queuedHoursAgo: 10, finishedHoursAgo: 9);
        var older = Run(2, queuedHoursAgo: 8, finishedHoursAgo: 7);
        var newer = Run(3, queuedHoursAgo: 5, finishedHoursAgo: 4);

        await Assert.That(PipelineRunRules.IsReplaced(failed, [newer], rejected: new HashSet<int> { 3 })).IsFalse();
        await Assert.That(PipelineRunRules.IsReplaced(older, [newer], rejected: new HashSet<int> { 2, 3 })).IsTrue();
    }

    [Test]
    public async Task A_closed_pull_requests_failures_and_rejections_are_left_out()
    {
        var completed = new[]
        {
            Run(1, branch: "refs/pull/10/merge"),
            Run(2, branch: "refs/pull/11/merge", pipeline: 2),
            Run(3, pipeline: 3),
        };

        var shown = PipelineRunRules.Select([], completed, _now, isClosed: id => id == 10);

        await Assert.That(shown.Select(r => r.Id)).IsEquivalentTo([2, 3]);
    }

    [Test]
    public async Task The_chosen_days_decide_how_old_a_failure_may_be()
    {
        var completed = new[] { Run(1, finishedHoursAgo: 100, queuedHoursAgo: 101) };

        await Assert.That(PipelineRunRules.Select([], completed, _now, days: 3)).IsEmpty();
        await Assert.That(PipelineRunRules.Select([], completed, _now, days: 7).Select(r => r.Id)).IsEquivalentTo([1]);
    }

    [Test]
    public async Task Hidden_runs_do_not_count_against_the_cap()
    {
        var completed = Enumerable.Range(1, PipelineRunRules.MaxRuns + 3).Select(i => Run(i, pipeline: i, finishedHoursAgo: i)).ToList();

        var shown = PipelineRunRules.Select([], completed, _now, isHidden: r => r.Id <= 2);

        await Assert.That(shown.Count).IsEqualTo(PipelineRunRules.MaxRuns + 2);
    }

    [Test]
    public async Task At_most_the_cap_is_shown_running_first()
    {
        var active = Enumerable.Range(1, 20).Select(i => Run(i, RunState.Running, queuedHoursAgo: i, pipeline: i));
        var completed = Enumerable.Range(100, 20).Select(i => Run(i, pipeline: i, finishedHoursAgo: i - 99)).ToList();

        var shown = PipelineRunRules.Select(active, completed, _now);

        await Assert.That(shown.Count).IsEqualTo(PipelineRunRules.MaxRuns);
        await Assert.That(shown.Take(20).All(r => r.IsActive)).IsTrue();
        await Assert.That(shown.Skip(20).Select(r => r.Id)).IsEquivalentTo([100, 101, 102, 103, 104], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_dot_follows_state_and_result()
    {
        await Assert.That(PipelineRunRules.Status(Run(1, RunState.Running))).IsEqualTo(StatusKind.Running);
        await Assert.That(PipelineRunRules.Status(Run(1, RunState.Queued))).IsEqualTo(StatusKind.Waiting);
        await Assert.That(PipelineRunRules.Status(Run(1, result: RunResult.Failed))).IsEqualTo(StatusKind.Failed);
        await Assert.That(PipelineRunRules.Status(Run(1, result: RunResult.Canceled))).IsEqualTo(StatusKind.Neutral);
        await Assert.That(PipelineRunRules.Status(Run(1, result: RunResult.PartiallySucceeded))).IsEqualTo(StatusKind.Waiting);
        await Assert.That(PipelineRunRules.Status(Run(1, RunState.Unknown))).IsEqualTo(StatusKind.Neutral);
    }

    [Test]
    public async Task A_status_or_result_the_app_does_not_know_is_shown_as_such()
    {
        await Assert.That(PipelineRunRules.StateText(Run(1, RunState.Unknown))).IsEqualTo("A status the app does not know");
        await Assert.That(PipelineRunRules.StateText(Run(1, result: RunResult.Unknown))).IsEqualTo("Completed with a result the app does not know");
        await Assert.That(PipelineRunRules.Map(BuildStatus.Unknown)).IsEqualTo(RunState.Unknown);
        await Assert.That(PipelineRunRules.Map(BuildResult.Unknown)).IsEqualTo(RunResult.Unknown);

        // Still listed: an unknown status with the running ones, an unknown result with the failures.
        var shown = PipelineRunRules.Select([Run(1, RunState.Unknown)], [Run(2, result: RunResult.Unknown, pipeline: 2)], _now);
        await Assert.That(shown.Select(r => r.Id)).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_branch_drops_refs_heads_and_a_pull_request_run_shows_its_id()
    {
        await Assert.That(PipelineRunRules.BranchText("refs/heads/feature/retry-policy", null)).IsEqualTo("feature/retry-policy");
        await Assert.That(PipelineRunRules.BranchText("refs/tags/v1.2", null)).IsEqualTo("v1.2");
        await Assert.That(PipelineRunRules.BranchText("refs/pull/4821/merge", 4821)).IsEqualTo("!4821");
        await Assert.That(PipelineRunRules.PullRequestId("refs/pull/4821/merge")).IsEqualTo(4821);
        await Assert.That(PipelineRunRules.PullRequestId("refs/heads/pull/1/merge")).IsNull();
    }

    [Test]
    public async Task The_badge_names_the_stage_in_progress_or_the_first_failed_stage()
    {
        var running = Run(1, RunState.Running, stages: [Stage("Build", StageState.Completed, StageResult.Succeeded), Stage("Test", StageState.Running, order: 2), Stage("Deploy", StageState.Pending, order: 3)]);
        var failed = Run(2, stages: [Stage("Build", StageState.Completed, StageResult.Succeeded), Stage("Test", StageState.Completed, StageResult.Failed, 2), Stage("Lint", StageState.Completed, StageResult.Failed, 3)]);

        await Assert.That(PipelineRunRules.StageOfNote(running)!.Name).IsEqualTo("Test");
        await Assert.That(PipelineRunRules.StageOfNote(failed)!.Name).IsEqualTo("Test");
        await Assert.That(PipelineRunRules.StageOfNote(Run(3))).IsNull();
        await Assert.That(failed.FailedStages.Select(s => s.Name)).IsEquivalentTo(["Test", "Lint"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_age_counts_from_the_start_while_running_and_from_the_finish_after()
    {
        var running = Run(1, RunState.Running, queuedHoursAgo: 2);
        var done = Run(2, queuedHoursAgo: 3, finishedHoursAgo: 1);

        await Assert.That(PipelineRunRules.AgeFrom(running)).IsEqualTo(running.StartedAt);
        await Assert.That(PipelineRunRules.AgeFrom(done)).IsEqualTo(done.FinishedAt);
        await Assert.That(PipelineRunRules.Duration(done with { StartedAt = _now.AddMinutes(-174) }, _now)).IsEqualTo("1h 54m");
        await Assert.That(PipelineRunRules.Duration(running with { StartedAt = _now.AddSeconds(-252) }, _now)).IsEqualTo("4m 12s");
        await Assert.That(PipelineRunRules.Duration(running with { StartedAt = null }, _now)).IsEmpty();
    }

    [Test]
    public async Task Stages_come_in_order_with_each_failed_job_and_its_first_error()
    {
        var stageA = Guid.NewGuid();
        var stageB = Guid.NewGuid();
        var phase = Guid.NewGuid();
        var jobFailed = Guid.NewGuid();
        var jobNoOwnError = Guid.NewGuid();
        TimelineRecord Record(Guid id, Guid? parent, string type, string name, int order, TimelineRecordState state, TaskResult result, params TimelineIssue[] issues) =>
            new(id, parent, type, name, name.ToLowerInvariant().Replace(' ', '_'), order, state, result, null, null, 1, issues);

        var stages = PipelineRunRules.Stages(
        [
            Record(stageB, null, "Stage", "Integration tests", 2, TimelineRecordState.Completed, TaskResult.Failed),
            Record(phase, stageB, "Phase", "Tests", 1, TimelineRecordState.Completed, TaskResult.Failed),
            Record(jobNoOwnError, phase, "Job", "Indexer tests", 2, TimelineRecordState.Completed, TaskResult.Failed),
            Record(Guid.NewGuid(), jobNoOwnError, "Task", "Run tests", 1, TimelineRecordState.Completed, TaskResult.Failed,
                new TimelineIssue(IssueType.Warning, "Slow."), new TimelineIssue(IssueType.Error, "  2 tests failed.  ")),
            Record(jobFailed, phase, "Job", "Search API tests", 1, TimelineRecordState.Completed, TaskResult.Failed, new TimelineIssue(IssueType.Error, "Exit code 1.")),
            Record(Guid.NewGuid(), phase, "Job", "Contract tests", 3, TimelineRecordState.Completed, TaskResult.Succeeded),
            Record(stageA, null, "Stage", "Build", 1, TimelineRecordState.Completed, TaskResult.Succeeded),
            Record(Guid.NewGuid(), null, "Stage", "Deploy", 3, TimelineRecordState.Pending, TaskResult.Unknown),
        ]);

        await Assert.That(stages.Select(s => s.Name)).IsEquivalentTo(["Build", "Integration tests", "Deploy"], CollectionOrdering.Matching);
        await Assert.That(stages[1].RefName).IsEqualTo("integration_tests");
        await Assert.That(stages[1].Result).IsEqualTo(StageResult.Failed);
        await Assert.That(stages[1].FailedJobs).IsEquivalentTo(
            [new FailedJobSnapshot("Search API tests", "Exit code 1."), new FailedJobSnapshot("Indexer tests", "2 tests failed.")],
            CollectionOrdering.Matching);
        await Assert.That(stages[2].State).IsEqualTo(StageState.Pending);
        await Assert.That(stages[2].Result).IsEqualTo(StageResult.None);
        await Assert.That(PipelineRunRules.StateText(stages[2])).IsEqualTo("not started");
    }
}
