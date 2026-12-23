using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using static DevOpsDeck.App.Tests.Support.TestTimeline;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The deploy target rules (<see cref="DeploymentRules"/>) on invented runs: a stage's state, which runs count for a
/// target (pipelines and <c>when</c> with defaults; the run tag only finds runs), labels and versions (tag and branch
/// sources, redeploys), the part note, and current, incoming, failed, history and superseded (by a success, else a
/// running, waiting or queued deployment) with the approvals' verdict and warning.
/// </summary>
public class DeploymentRulesTests
{
    private static readonly DateTimeOffset _day = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static readonly DeployTarget _apiTest = new("shop-api", "Test", [11, 13], "deploy_test", RunTag: "Test", When: [new Dictionary<string, string> { ["deployApi"] = "true" }]);
    private static readonly DeployTarget _docsTest = new("shop-api docs", "Test", [11], "deploy_test", RunTag: "Test", When: [new Dictionary<string, string> { ["includeDocs"] = "true" }], Rollback: false);
    private static readonly DeployTarget _siteProd = new("site", "Prod", [20], "deploy_prod", Source: DeploySource.Branch);
    private static readonly DeployTarget _apiProd = new("shop-api", "Prod", [11, 13], "deploy_prod", RunTag: "Prod", When: [new Dictionary<string, string> { ["deployApi"] = "true" }]);

    private static ConnectionProfile Profile(params DeployTarget[] targets) => new(
        Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod", Production: true)],
        Deployments: new DeploymentSettings(
            targets,
            new Dictionary<string, string> { ["deployApi"] = "true", ["includeDocs"] = "false" },
            Redeploy: new RedeploySettings(13, "environment", "redeployOf")),
        Versioning: new VersioningSettings("shop-api", "v{major}.{minor}.{patch}"));

    private static DeployRunSnapshot Run(
        int id,
        string branch,
        int hoursAfter,
        DeployStageState state,
        string stage = "deploy_test",
        int definition = 11,
        string[]? tags = null,
        Dictionary<string, string>? parameters = null,
        int attempt = 1,
        int? finishedHoursAfter = null,
        Guid? approval = null) =>
        new(
            id,
            definition,
            "shop Deploy",
            $"run {id}",
            state is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting ? RunState.Running : RunState.Completed,
            branch,
            "0123456789abcdef0123456789abcdef01234567",
            _day.AddHours(hoursAfter),
            null,
            null,
            tags ?? ["Test", "Prod"],
            parameters ?? [],
            "Robin Sample",
            Stages:
            [
                new DeployStageSnapshot(
                    stage,
                    stage,
                    state,
                    _day.AddHours(hoursAfter + 1),
                    state is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting ? null : _day.AddHours(finishedHoursAfter ?? hoursAfter + 2),
                    attempt,
                    approval),
            ]);

    private static TargetDeployments State(DeployTarget target, params DeployRunSnapshot[] runs) =>
        DeploymentRules.StateOf(target, new DeploymentList(runs, [], DeploymentList.CurrentVersion), Profile(_apiTest, _docsTest, _siteProd));

    // ---- A stage's state ----

    private static readonly Guid _stage = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d001");
    private static readonly Guid _suite = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d002");
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d003");

    [Test]
    [Arguments(TimelineRecordState.Completed, TaskResult.Succeeded, false, DeployStageState.Succeeded)]
    [Arguments(TimelineRecordState.Completed, TaskResult.SucceededWithIssues, false, DeployStageState.Succeeded)]
    [Arguments(TimelineRecordState.Completed, TaskResult.Failed, true, DeployStageState.Failed)]
    [Arguments(TimelineRecordState.Completed, TaskResult.Canceled, true, DeployStageState.Canceled)]
    [Arguments(TimelineRecordState.Completed, TaskResult.Abandoned, true, DeployStageState.Canceled)]
    [Arguments(TimelineRecordState.Completed, TaskResult.Skipped, true, DeployStageState.NotRun)]
    [Arguments(TimelineRecordState.Pending, TaskResult.Unknown, true, DeployStageState.NotRun)]
    [Arguments(TimelineRecordState.InProgress, TaskResult.Unknown, true, DeployStageState.NotRun)]
    [Arguments(TimelineRecordState.InProgress, TaskResult.Unknown, false, DeployStageState.Running)]
    [Arguments(TimelineRecordState.Pending, TaskResult.Unknown, false, DeployStageState.Queued)]
    public async Task A_stage_state_follows_its_record_and_the_run(TimelineRecordState state, TaskResult result, bool runCompleted, DeployStageState expected)
    {
        var stages = DeploymentRules.Stages([Record(_stage, null, TimelineIndex.StageType, "Deploy to Test", result, state, "deploy_test")], runCompleted);

        await Assert.That(stages.Single().State).IsEqualTo(expected);
        await Assert.That(stages.Single().Identifier).IsEqualTo("deploy_test");
    }

    [Test]
    public async Task A_stage_with_an_approval_in_progress_waits_and_names_it()
    {
        var stages = DeploymentRules.Stages(
        [
            Record(_stage, null, TimelineIndex.StageType, "Deploy to Prod", TaskResult.Unknown, TimelineRecordState.Pending, "deploy_prod"),
            Record(_suite, _stage, TimelineIndex.CheckpointType, "Checkpoint", TaskResult.Unknown, TimelineRecordState.InProgress),
            Record(_approval, _suite, TimelineIndex.ApprovalCheckType, "Checkpoint.Approval", TaskResult.Unknown, TimelineRecordState.InProgress),
        ], runCompleted: false);

        await Assert.That(stages.Single().State).IsEqualTo(DeployStageState.Waiting);
        await Assert.That(stages.Single().ApprovalId).IsEqualTo(_approval);
        await Assert.That(stages.Single().OtherApprovals).IsNull();
    }

    [Test]
    public async Task A_stage_waits_for_each_of_its_approvals()
    {
        var second = Guid.NewGuid();
        var stage = DeploymentRules.Stages(
        [
            Record(_stage, null, TimelineIndex.StageType, "Deploy to Prod", TaskResult.Unknown, TimelineRecordState.Pending, "deploy_prod"),
            Record(_suite, _stage, TimelineIndex.CheckpointType, "Checkpoint", TaskResult.Unknown, TimelineRecordState.InProgress),
            Record(_approval, _suite, TimelineIndex.ApprovalCheckType, "Checkpoint.Approval", TaskResult.Unknown, TimelineRecordState.InProgress),
            Record(second, _suite, TimelineIndex.ApprovalCheckType, "Checkpoint.Approval", TaskResult.Unknown, TimelineRecordState.InProgress),
        ], runCompleted: false).Single();
        var run = new DeployRunSnapshot(1, 11, "p", "n", RunState.Running, "refs/tags/v2.8.0", null, null, null, null, [], new Dictionary<string, string>(), "x", Stages: [stage]);
        var target = new DeployTarget("shop-api", "Prod", [11], "deploy_prod");
        var state = DeploymentRules.StateOf(target, new DeploymentList([run], [], DeploymentList.CurrentVersion), new ConnectionProfile(Deployments: new DeploymentSettings([target])));

        foreach (var id in new[] { _approval, second })
        {
            await Assert.That(state.Waiting.Single().WaitsFor(id)).IsTrue();
            await Assert.That(DeploymentRules.ApprovalVerdictOf([state], id)).IsNotNull();
        }

        await Assert.That(state.Waiting.Single().WaitsFor(Guid.NewGuid())).IsFalse();
    }

    [Test]
    public async Task An_approval_already_answered_does_not_make_the_stage_wait()
    {
        var stages = DeploymentRules.Stages(
        [
            Record(_stage, null, TimelineIndex.StageType, "Deploy to Prod", TaskResult.Unknown, TimelineRecordState.InProgress, "deploy_prod"),
            Record(_approval, _stage, TimelineIndex.ApprovalCheckType, "Checkpoint.Approval", TaskResult.Succeeded, TimelineRecordState.Completed),
        ], runCompleted: false);

        await Assert.That(stages.Single().State).IsEqualTo(DeployStageState.Running);
        await Assert.That(stages.Single().ApprovalId).IsNull();
    }

    // ---- Which runs count ----

    [Test]
    public async Task A_run_counts_for_its_pipelines_and_condition_whatever_its_tags()
    {
        var defaults = Profile().Deployments;
        var plain = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded);

        await Assert.That(DeploymentRules.Counts(_apiTest, plain, defaults)).IsTrue();
        await Assert.That(DeploymentRules.Counts(_apiTest, plain with { DefinitionId = 99 }, defaults)).IsFalse();
        // The tag only finds runs: the environment's tag comes from a job inside its stage, after any approval.
        await Assert.That(DeploymentRules.Counts(_apiTest, plain with { Tags = ["Prod"] }, defaults)).IsTrue();
        await Assert.That(DeploymentRules.Counts(_apiTest, plain with { Tags = [] }, defaults)).IsTrue();
        await Assert.That(DeploymentRules.Counts(_apiTest, plain with { Parameters = new Dictionary<string, string> { ["deployApi"] = "False" } }, defaults)).IsFalse();
        await Assert.That(DeploymentRules.Counts(_apiTest, plain with { Parameters = new Dictionary<string, string> { ["deployApi"] = "True" } }, defaults)).IsTrue();
    }

    [Test]
    public async Task A_parameter_left_out_takes_the_profile_default_and_without_one_does_not_count()
    {
        await Assert.That(DeploymentRules.MeetsWhen([new Dictionary<string, string> { ["deployApi"] = "true" }], new Dictionary<string, string>(), new Dictionary<string, string> { ["deployApi"] = "true" })).IsTrue();
        await Assert.That(DeploymentRules.MeetsWhen([new Dictionary<string, string> { ["includeDocs"] = "true" }], new Dictionary<string, string>(), new Dictionary<string, string> { ["includeDocs"] = "false" })).IsFalse();
        await Assert.That(DeploymentRules.MeetsWhen([new Dictionary<string, string> { ["region"] = "eu" }], new Dictionary<string, string>(), null)).IsFalse();
        await Assert.That(DeploymentRules.MeetsWhen(null, new Dictionary<string, string>(), null)).IsTrue();
    }

    [Test]
    public async Task An_untagged_target_counts_every_run_of_its_pipeline()
    {
        var run = Run(1, "refs/heads/main", 0, DeployStageState.Succeeded, "deploy_prod", 20, tags: []);

        await Assert.That(DeploymentRules.Counts(_siteProd, run, null)).IsTrue();
    }

    [Test]
    public async Task A_docs_only_run_changes_the_docs_target_and_not_the_app()
    {
        var api = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded);
        var docsOnly = Run(2, "refs/tags/v1.0.0", 10, DeployStageState.Succeeded,
            parameters: new() { ["deployApi"] = "false", ["includeDocs"] = "true" });

        var app = State(_apiTest, api, docsOnly);
        var docs = State(_docsTest, api, docsOnly);

        await Assert.That(app.Current!.RunId).IsEqualTo(1);
        await Assert.That(app.Deployments.Count).IsEqualTo(1);
        await Assert.That(docs.Current!.RunId).IsEqualTo(2);
        await Assert.That(docs.Deployments.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_run_whose_stage_did_not_run_or_is_missing_is_no_deployment()
    {
        var skipped = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.NotRun);
        var otherStage = Run(2, "refs/tags/v1.0.0", 1, DeployStageState.Succeeded, "deploy_prod");
        var unread = Run(3, "refs/tags/v1.0.0", 2, DeployStageState.Succeeded) with { Stages = null };

        var state = State(_apiTest, skipped, otherStage, unread);

        await Assert.That(state.IsEmpty).IsTrue();
        await Assert.That(state.Current).IsNull();
    }

    [Test]
    public async Task The_stage_identifier_matches_ignoring_case()
    {
        var state = State(_apiTest, Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded, "Deploy_Test"));

        await Assert.That(state.Current!.RunId).IsEqualTo(1);
    }

    // ---- Labels and versions ----

    [Test]
    public async Task A_tag_run_is_labelled_and_versioned_by_its_tag_and_a_branch_run_by_branch_and_commit()
    {
        var tag = State(_apiTest, Run(1, "refs/tags/v2.10.0", 0, DeployStageState.Succeeded)).Current!;
        var branch = State(_siteProd, Run(2, "refs/heads/main", 0, DeployStageState.Succeeded, "deploy_prod", 20, tags: [])).Current!;

        await Assert.That(tag.Label).IsEqualTo("v2.10.0");
        await Assert.That(tag.Version).IsEqualTo(new VersionNumber(2, 10, 0));
        await Assert.That(branch.Label).IsEqualTo("main @ 0123456");
        await Assert.That(branch.Version).IsNull();
    }

    [Test]
    public async Task A_tag_outside_the_pattern_is_a_label_without_a_version()
    {
        var current = State(_apiTest, Run(1, "refs/tags/nightly-42", 0, DeployStageState.Succeeded)).Current!;

        await Assert.That(current.Label).IsEqualTo("nightly-42");
        await Assert.That(current.Version).IsNull();
    }

    [Test]
    public async Task A_label_without_a_commit_is_the_branch_alone()
    {
        await Assert.That(DeploymentRules.Label("refs/heads/release/2.7", null)).IsEqualTo("release/2.7");
        await Assert.That(DeploymentRules.Label("refs/heads/main", "abc")).IsEqualTo("main @ abc");
    }

    [Test]
    public async Task A_redeploy_is_labelled_by_the_run_it_deployed_again()
    {
        var source = Run(5, "refs/tags/v1.4.0", 0, DeployStageState.Succeeded, tags: ["Prod"]);
        var redeploy = Run(9, "refs/heads/main", 30, DeployStageState.Succeeded, definition: 13,
            parameters: new() { ["redeployOf"] = "5", ["environment"] = "Test" });

        var state = State(_apiTest, source, redeploy);

        await Assert.That(state.Current!.RunId).IsEqualTo(9);
        await Assert.That(state.Current.Label).IsEqualTo("v1.4.0");
        await Assert.That(state.Current.Version).IsEqualTo(new VersionNumber(1, 4, 0));
        await Assert.That(state.Current.RedeployOf).IsEqualTo(5);
    }

    [Test]
    public async Task A_redeploy_of_a_source_read_by_id_takes_its_label_and_an_unknown_one_says_so()
    {
        var redeploy = Run(9, "refs/heads/main", 30, DeployStageState.Succeeded, definition: 13, parameters: new() { ["redeployOf"] = "5" });
        var profile = Profile(_apiTest);

        var known = DeploymentRules.StateOf(_apiTest, new DeploymentList([redeploy], [new SourceRunSnapshot(5, 11, "refs/tags/v1.3.2", null)], 1), profile);
        var unknown = DeploymentRules.StateOf(_apiTest, new DeploymentList([redeploy], [], 1), profile);

        await Assert.That(known.Current!.Label).IsEqualTo("v1.3.2");
        await Assert.That(unknown.Current!.Label).IsEqualTo("redeploy of 5");
        await Assert.That(unknown.Current.Version).IsNull();
    }

    [Test]
    public async Task Only_the_redeploy_pipeline_reads_a_source_run()
    {
        var redeploy = new RedeploySettings(13, "environment", "redeployOf");
        var run = Run(9, "refs/heads/main", 0, DeployStageState.Succeeded, definition: 13, parameters: new() { ["redeployOf"] = "5" });

        await Assert.That(DeploymentRules.SourceRunOf(run, redeploy)).IsEqualTo(5);
        await Assert.That(DeploymentRules.SourceRunOf(run with { DefinitionId = 11 }, redeploy)).IsNull();
        await Assert.That(DeploymentRules.SourceRunOf(run with { Parameters = new Dictionary<string, string> { ["redeployOf"] = "abc" } }, redeploy)).IsNull();
        await Assert.That(DeploymentRules.SourceRunOf(run, null)).IsNull();
    }

    // ---- Current, failed, history ----

    [Test]
    public async Task Current_is_the_newest_success_by_time_and_a_rollback_rerun_counts()
    {
        var old = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded, attempt: 2, finishedHoursAfter: 100);
        var newer = Run(2, "refs/tags/v1.1.0", 10, DeployStageState.Succeeded);

        var state = State(_apiTest, old, newer);

        await Assert.That(state.Current!.RunId).IsEqualTo(1);
        await Assert.That(state.Current.IsRerun).IsTrue();
        await Assert.That(state.History.Select(d => d.RunId)).IsEquivalentTo([1, 2], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Failed_is_the_newest_finished_deployment_when_it_failed_or_was_cancelled()
    {
        var ok = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded);
        var broke = Run(2, "refs/tags/v1.1.0", 10, DeployStageState.Failed);
        var cancelled = Run(3, "refs/tags/v1.1.1", 20, DeployStageState.Canceled);

        var failed = State(_apiTest, ok, broke);
        var canceled = State(_apiTest, ok, broke, cancelled);

        await Assert.That(failed.Current!.RunId).IsEqualTo(1);
        await Assert.That(failed.Failed!.RunId).IsEqualTo(2);
        await Assert.That(canceled.Failed!.RunId).IsEqualTo(3);
        await Assert.That(canceled.Failed.State).IsEqualTo(DeployStageState.Canceled);
    }

    [Test]
    public async Task A_failure_followed_by_a_success_is_not_failed()
    {
        var state = State(_apiTest, Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Failed), Run(2, "refs/tags/v1.0.0", 10, DeployStageState.Succeeded));

        await Assert.That(state.Failed).IsNull();
        await Assert.That(state.Current!.RunId).IsEqualTo(2);
    }

    [Test]
    public async Task A_running_deployment_does_not_hide_the_failure_before_it()
    {
        var state = State(_apiTest,
            Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded),
            Run(2, "refs/tags/v1.1.0", 10, DeployStageState.Failed),
            Run(3, "refs/tags/v1.2.0", 20, DeployStageState.Running));

        await Assert.That(state.Failed!.RunId).IsEqualTo(2);
        await Assert.That(state.Incoming.Single().RunId).IsEqualTo(3);
    }

    // ---- Incoming and superseded ----

    [Test]
    public async Task Incoming_is_in_flight_with_no_newer_success_newest_queued_first()
    {
        var state = State(_apiTest,
            Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded),
            Run(2, "refs/tags/v1.1.0", 10, DeployStageState.Queued),
            Run(3, "refs/tags/v1.2.0", 20, DeployStageState.Running));

        await Assert.That(state.Incoming.Select(d => d.RunId)).IsEquivalentTo([3, 2], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(state.Superseded).IsEmpty();
    }

    [Test]
    public async Task A_higher_version_that_succeeded_supersedes_a_waiting_lower_one_queued_later()
    {
        // The hotfix v1.2.1 went out while v1.1.0 still waits: newer is the higher version, whatever the queue times.
        var waiting = Run(1, "refs/tags/v1.1.0", 50, DeployStageState.Waiting, approval: _approval);
        var hotfix = Run(2, "refs/tags/v1.2.1", 10, DeployStageState.Succeeded);

        var state = State(_apiTest, waiting, hotfix);

        await Assert.That(state.Incoming).IsEmpty();
        await Assert.That(state.Superseded.Single().Deployment.RunId).IsEqualTo(1);
        await Assert.That(state.Superseded.Single().By.RunId).IsEqualTo(2);
        await Assert.That(state.Superseded.Single().ByInFlight).IsFalse();
    }

    [Test]
    public async Task Equal_versions_compare_by_queue_time()
    {
        var waitingOlder = Run(1, "refs/tags/v1.1.0", 0, DeployStageState.Waiting);
        var successLater = Run(2, "refs/tags/v1.1.0", 10, DeployStageState.Succeeded, definition: 13);
        var waitingLater = Run(3, "refs/tags/v1.1.0", 20, DeployStageState.Waiting);

        var state = State(_apiTest, waitingOlder, successLater, waitingLater);

        await Assert.That(state.Superseded.Single().Deployment.RunId).IsEqualTo(1);
        await Assert.That(state.Incoming.Single().RunId).IsEqualTo(3);
    }

    [Test]
    public async Task Branch_runs_compare_by_queue_time()
    {
        var a = new Deployment(1, "1", 20, "site", DeployStageState.Succeeded, _day, _day, "main @ 1", null, null, 1, null, "x", null, null, "Deploy", null);
        var b = a with { RunId = 2, QueuedAt = _day.AddHours(1) };

        await Assert.That(DeploymentRules.IsNewer(b, a)).IsTrue();
        await Assert.That(DeploymentRules.IsNewer(a, b)).IsFalse();
        await Assert.That(DeploymentRules.IsNewer(a with { RunId = 3 }, a)).IsTrue();
    }

    [Test]
    public async Task A_waiting_deployment_is_superseded_by_a_newer_one_waiting_at_the_same_target()
    {
        var older = Run(1, "refs/heads/main", 0, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval);
        var newer = Run(2, "refs/heads/main", 5, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _suite);

        var targets = new[] { State(_siteProd, older, newer) };
        var state = targets[0];

        await Assert.That(state.Incoming.Select(d => d.RunId)).IsEquivalentTo([2, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(state.Waiting.Count).IsEqualTo(2);
        await Assert.That(state.Superseded.Single().Deployment.RunId).IsEqualTo(1);
        await Assert.That(state.Superseded.Single().ByInFlight).IsTrue();
        await Assert.That(DeploymentRules.SupersededApproval(targets, _approval)!.By.RunId).IsEqualTo(2);
        await Assert.That(DeploymentRules.SupersededApproval(targets, _suite)).IsNull();
    }

    [Test]
    public async Task A_redeploy_pipeline_run_supersedes_across_pipelines()
    {
        var waiting = Run(1, "refs/tags/v1.1.0", 0, DeployStageState.Waiting);
        var redeployLater = Run(2, "refs/heads/main", 10, DeployStageState.Succeeded, definition: 13,
            parameters: new() { ["redeployOf"] = "7" });
        var source = Run(7, "refs/tags/v1.1.0", -50, DeployStageState.NotRun);

        var state = State(_apiTest, waiting, redeployLater, source);

        await Assert.That(state.Superseded.Single().By.RunId).IsEqualTo(2);
    }

    // ---- A run through several environments ----

    private static DeployRunSnapshot Through(
        int id,
        string branch,
        int hoursAfter,
        string[] tags,
        params (string Stage, DeployStageState State, Guid? Approval, DeployStop? Stop)[] stages) =>
        Run(id, branch, hoursAfter, DeployStageState.NotRun, tags: tags) with
        {
            Status = stages.Any(s => s.State is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting) ? RunState.Running : RunState.Completed,
            Stages =
            [
                .. stages.Select((s, i) => new DeployStageSnapshot(
                    s.Stage,
                    s.Stage,
                    s.State,
                    s.State is DeployStageState.Queued or DeployStageState.Waiting ? null : _day.AddHours(hoursAfter + i + 1),
                    s.State is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting ? null : _day.AddHours(hoursAfter + i + 1.5),
                    1,
                    s.Approval,
                    s.Stop)),
            ],
        };

    [Test]
    [Arguments(DeployStageState.Waiting, null)]
    [Arguments(DeployStageState.Queued, null)]
    [Arguments(DeployStageState.Running, null)]
    [Arguments(DeployStageState.Failed, DeployStop.Rejected)]
    [Arguments(DeployStageState.Failed, DeployStop.TimedOut)]
    [Arguments(DeployStageState.Canceled, null)]
    public async Task A_run_found_by_the_test_tag_is_a_prod_deployment_in_the_state_of_its_prod_stage(DeployStageState prodState, DeployStop? stop)
    {
        var current = Through(1, "refs/tags/v1.0.0", 0, ["Test", "Prod"],
            ("deploy_test", DeployStageState.Succeeded, null, null), ("deploy_prod", DeployStageState.Succeeded, null, null));
        var next = Through(2, "refs/tags/v1.1.0", 10, ["Test"],
            ("deploy_test", DeployStageState.Succeeded, null, null),
            ("deploy_prod", prodState, prodState == DeployStageState.Waiting ? _approval : null, stop));

        var prod = State(_apiProd, current, next);

        var deployment = prod.Deployments.Single(d => d.RunId == 2);
        await Assert.That(deployment.State).IsEqualTo(prodState);
        await Assert.That(deployment.StoppedBy).IsEqualTo(stop);
        await Assert.That(prod.Current!.RunId).IsEqualTo(1);
        if (deployment.IsInFlight)
        {
            await Assert.That(prod.Incoming.Single().RunId).IsEqualTo(2);
        }
        else
        {
            await Assert.That(prod.Failed!.RunId).IsEqualTo(2);
            await Assert.That(prod.Failed.IsRejected).IsEqualTo(stop == DeployStop.Rejected);
        }
    }

    [Test]
    public async Task A_stage_skipped_or_never_reached_is_no_deployment_there()
    {
        var skipped = Through(1, "refs/tags/v1.0.0", 0, ["Test"],
            ("deploy_test", DeployStageState.Succeeded, null, null), ("deploy_prod", DeployStageState.NotRun, null, null));

        await Assert.That(State(_apiProd, skipped).IsEmpty).IsTrue();
        await Assert.That(State(_apiTest, skipped).Current!.RunId).IsEqualTo(1);
    }

    // ---- Superseded approvals (a newer success, else a newer running, waiting or queued deployment) ----

    private static readonly Guid _approval2 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d004");

    [Test]
    public async Task A_waiting_approval_is_superseded_by_a_newer_run_still_deploying_an_earlier_environment()
    {
        // v1.1.0 waits at Prod; v1.2.0 is still deploying Test, so its Prod stage is queued: approving v1.1.0 is pointless.
        var waiting = Through(1, "refs/tags/v1.1.0", 0, ["Test"],
            ("deploy_test", DeployStageState.Succeeded, null, null), ("deploy_prod", DeployStageState.Waiting, _approval, null));
        var deploying = Through(2, "refs/tags/v1.2.0", 5, [],
            ("deploy_test", DeployStageState.Running, null, null), ("deploy_prod", DeployStageState.Queued, null, null));

        var prod = State(_apiProd, waiting, deploying);

        await Assert.That(prod.Incoming.Select(d => d.RunId)).IsEquivalentTo([2, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(prod.Superseded.Single().Deployment.RunId).IsEqualTo(1);
        await Assert.That(prod.Superseded.Single().By.RunId).IsEqualTo(2);
        await Assert.That(prod.Superseded.Single().ByInFlight).IsTrue();
        var verdict = DeploymentRules.ApprovalVerdictOf([prod], _approval)!;
        await Assert.That(verdict.Newer!.Progress).IsEqualTo(NewerRunProgress.Queued);
        await Assert.That(verdict.Newer.Warning).IsEqualTo(
            "v1.2.0 is on its way to shop-api · Prod (run 2, at an earlier stage). Approving deploys v1.1.0 until v1.2.0 replaces it.");
    }

    [Test]
    public async Task An_older_run_on_its_way_does_not_supersede_a_waiting_approval()
    {
        var waiting = Through(2, "refs/tags/v1.1.0", 5, ["Test"],
            ("deploy_test", DeployStageState.Succeeded, null, null), ("deploy_prod", DeployStageState.Waiting, _approval, null));
        var older = Through(1, "refs/tags/v1.0.1", 0, [],
            ("deploy_test", DeployStageState.Running, null, null), ("deploy_prod", DeployStageState.Queued, null, null));

        var prod = State(_apiProd, waiting, older);

        await Assert.That(prod.Superseded).IsEmpty();
        await Assert.That(DeploymentRules.ApprovalVerdictOf([prod], _approval)!.Newer).IsNull();
    }

    [Test]
    public async Task A_success_comes_before_one_on_its_way_and_running_before_waiting_before_queued()
    {
        var waiting = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval);
        var queued = Run(4, "refs/tags/v1.3.0", 40, DeployStageState.Queued, "deploy_prod", 20, tags: []);
        var waitingNewer = Run(3, "refs/tags/v1.2.0", 30, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval2);
        var running = Run(2, "refs/tags/v1.1.0", 20, DeployStageState.Running, "deploy_prod", 20, tags: []);
        var success = Run(5, "refs/tags/v1.0.1", 50, DeployStageState.Succeeded, "deploy_prod", 20, tags: []);

        static SupersededDeployment Of(TargetDeployments target) => target.Superseded.Single(s => s.Deployment.RunId == 1);

        await Assert.That(Of(State(_siteProd, waiting, queued, waitingNewer, running, success)).By.RunId).IsEqualTo(5);
        await Assert.That(Of(State(_siteProd, waiting, queued, waitingNewer, running)).By.RunId).IsEqualTo(2);
        await Assert.That(Of(State(_siteProd, waiting, queued, waitingNewer)).By.RunId).IsEqualTo(3);
        await Assert.That(Of(State(_siteProd, waiting, queued)).By.RunId).IsEqualTo(4);
    }

    [Test]
    public async Task The_verdict_says_how_far_the_newer_deployment_got_in_the_targets_words()
    {
        var waiting = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval);
        var running = Run(2, "refs/tags/v1.1.0", 20, DeployStageState.Running, "deploy_prod", 20, tags: []);
        var waitingNewer = Run(3, "refs/tags/v1.2.0", 30, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval2);
        var success = Run(5, "refs/tags/v1.0.1", 50, DeployStageState.Succeeded, "deploy_prod", 20, tags: [], finishedHoursAfter: 52);

        var byRunning = DeploymentRules.ApprovalVerdictOf([State(_siteProd, waiting, running)], _approval)!.Newer!;
        var byWaiting = DeploymentRules.ApprovalVerdictOf([State(_siteProd, waiting, waitingNewer)], _approval)!.Newer!;
        var bySuccess = DeploymentRules.ApprovalVerdictOf([State(_siteProd, waiting, success)], _approval)!.Newer!;

        await Assert.That(byRunning.Progress).IsEqualTo(NewerRunProgress.Running);
        await Assert.That(byRunning.Warning).IsEqualTo("v1.1.0 is deploying to site · Prod now (run 2). Approving deploys v1.0.0 over it once it is done.");
        await Assert.That(byWaiting.Progress).IsEqualTo(NewerRunProgress.Waiting);
        await Assert.That(byWaiting.Warning).IsEqualTo("v1.2.0 also waits for approval at site · Prod (run 3). Approve that one instead, unless this one must go first.");
        await Assert.That(bySuccess.Progress).IsEqualTo(NewerRunProgress.Deployed);
        await Assert.That(bySuccess.Warning).IsEqualTo(
            $"site · Prod runs v1.0.1 (deployed {PipelineRunRules.At(_day.AddHours(52))}, run 5). Approving deploys v1.0.0 over it.");
        await Assert.That(bySuccess.Name).IsEqualTo("shop Deploy run 5");
        await Assert.That(byWaiting.IsByVersion).IsTrue();
    }

    [Test]
    public async Task Without_versions_the_later_run_is_called_queued_later_and_never_newer()
    {
        var waiting = Run(1, "refs/heads/main", 0, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval);
        var branch = Run(3, "refs/heads/feature/x", 30, DeployStageState.Waiting, "deploy_prod", 20, tags: [], approval: _approval2);
        var target = State(_siteProd, waiting, branch);

        var later = DeploymentRules.ApprovalVerdictOf([target], _approval)!.Newer!;
        await Assert.That(later.IsByVersion).IsFalse();
        await Assert.That(later.Warning).EndsWith("also waits for approval at site · Prod (run 3) and was queued later, which does not say that its code is newer. Approve the one you mean.");
        await Assert.That(DeploymentPresenter.SupersededReason(target)).IsEqualTo("a deployment queued later takes their place");

        // The same version twice is not newer either; a higher one is.
        TargetDeployments Tagged(string tag) => State(
            _siteProd,
            waiting with { SourceBranch = "refs/tags/v1.0.0" },
            branch with { SourceBranch = tag });
        await Assert.That(DeploymentRules.ApprovalVerdictOf([Tagged("refs/tags/v1.0.0")], _approval)!.Newer!.IsByVersion).IsFalse();
        await Assert.That(DeploymentRules.ApprovalVerdictOf([Tagged("refs/tags/v1.1.0")], _approval)!.Newer!.IsByVersion).IsTrue();
        await Assert.That(DeploymentPresenter.SupersededReason(Tagged("refs/tags/v1.1.0"))).IsEqualTo("a newer deployment makes them pointless");
    }

    // ---- Parts ----

    private static readonly DeploySettings _deploy = new(
        11,
        [new DeployMode("Release", "tag", null, null)],
        [new DeployPart("deployApi", "API"), new DeployPart("deployWeb", "Web"), new DeployPart("includeDocs", "Docs site", false)]);

    private static ConnectionProfile PartsProfile(IReadOnlyDictionary<string, string>? defaults = null) => Profile(_apiTest) with
    {
        Deployments = new DeploymentSettings(
            [_apiTest],
            defaults ?? new Dictionary<string, string> { ["deployApi"] = "true", ["deployWeb"] = "true", ["includeDocs"] = "false" },
            Deploy: _deploy,
            Redeploy: new RedeploySettings(13, "environment", "redeployOf", [new DeployPart("deployApi", "API"), new DeployPart("deployWeb", "Web", false)])),
    };

    [Test]
    public async Task A_run_that_left_out_a_part_on_by_default_names_the_parts_it_deployed()
    {
        var profile = PartsProfile();
        DeployRunSnapshot With(Dictionary<string, string> parameters, int definition = 11) =>
            Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded, definition: definition, parameters: parameters);

        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployWeb"] = "false" }), profile)).IsEquivalentTo(["API"]);
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployApi"] = "False", ["includeDocs"] = "true" }), profile)).IsEquivalentTo(["Web", "Docs site"]);
        // Every part on by default deployed (the docs site is off by default): no note.
        await Assert.That(DeploymentRules.OnlyParts(With([]), profile)).IsNull();
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["includeDocs"] = "true" }), profile)).IsNull();
        // Nothing on at all: no "only" to say.
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployApi"] = "false", ["deployWeb"] = "false" }), profile)).IsNull();
        // A part left out takes the profile's default.
        var webOff = PartsProfile(new Dictionary<string, string> { ["deployWeb"] = "false" });
        await Assert.That(DeploymentRules.OnlyParts(With([]), webOff)).IsEquivalentTo(["API"]);
        // A redeploy run reads the redeploy parts (Web off by default there: no note).
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployWeb"] = "false" }, definition: 13), profile)).IsNull();
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployApi"] = "false", ["deployWeb"] = "true" }, definition: 13), profile)).IsEquivalentTo(["Web"]);
        // Another pipeline has no parts.
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployWeb"] = "false" }, definition: 20), profile)).IsNull();
    }

    [Test]
    public async Task A_target_with_alternatives_counts_a_run_that_meets_any_one_group_whole()
    {
        var either = _apiTest with
        {
            When = [new Dictionary<string, string> { ["deployApi"] = "true" }, new Dictionary<string, string> { ["environment"] = "Docs", ["region"] = "eu" }],
        };
        var settings = Profile(either).Deployments;
        DeployRunSnapshot With(Dictionary<string, string> parameters) => Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded, parameters: parameters);

        // deployApi left out takes the default "true": the first group.
        await Assert.That(DeploymentRules.Counts(either, With([]), settings)).IsTrue();
        await Assert.That(DeploymentRules.Counts(either, With(new() { ["deployApi"] = "false" }), settings)).IsFalse();
        // The second group, whole, ignoring case.
        await Assert.That(DeploymentRules.Counts(either, With(new() { ["deployApi"] = "false", ["ENVIRONMENT"] = "docs", ["region"] = "EU" }), settings)).IsTrue();
        // Half of the second group is not enough.
        await Assert.That(DeploymentRules.Counts(either, With(new() { ["deployApi"] = "false", ["environment"] = "Docs" }), settings)).IsFalse();

        // One group is the older map: all of it.
        await Assert.That(DeploymentRules.MeetsWhen([new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }], new Dictionary<string, string> { ["a"] = "1" }, null)).IsFalse();
        await Assert.That(DeploymentRules.MeetsWhen([new Dictionary<string, string> { ["a"] = "1" }, new Dictionary<string, string> { ["b"] = "2" }], new Dictionary<string, string> { ["b"] = "2" }, null)).IsTrue();
        await Assert.That(DeploymentRules.MeetsWhen([], new Dictionary<string, string>(), null)).IsFalse();
    }

    [Test]
    public async Task A_parameter_left_out_takes_the_default_of_the_runs_own_pipeline_else_the_shared_one()
    {
        var target = _apiTest with { When = [new Dictionary<string, string> { ["deployApi"] = "true" }] };
        var settings = Profile(target).Deployments! with
        {
            PipelineParameterDefaults = [new PipelineParameterDefaults(13, new Dictionary<string, string> { ["DeployApi"] = "false" })],
        };
        var run = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded);

        // Pipeline 11 has no own entry: the shared "true". Pipeline 13 left deployApi out meaning "false".
        await Assert.That(DeploymentRules.Counts(target, run, settings)).IsTrue();
        await Assert.That(DeploymentRules.Counts(target, run with { DefinitionId = 13 }, settings)).IsFalse();
        // What the run sent wins over any default.
        await Assert.That(DeploymentRules.Counts(target, run with { DefinitionId = 13, Parameters = new Dictionary<string, string> { ["deployApi"] = "true" } }, settings)).IsTrue();
        // The shared map fills what the pipeline's own entry does not name.
        await Assert.That(settings.DefaultsFor(13)!.Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["DeployApi=false", "includeDocs=false"], CollectionOrdering.Any);
        await Assert.That(settings.DefaultsFor(11)).IsSameReferenceAs(settings.ParameterDefaults);
        await Assert.That((settings with { ParameterDefaults = null }).DefaultsFor(11)).IsNull();
    }

    [Test]
    public async Task A_run_of_a_mode_with_its_own_parts_names_those_parts()
    {
        var docs = new DeployMode("Docs", "tag", new Dictionary<string, string> { ["environment"] = "Docs" }, ["Test"],
            [new DeployPart("apiReference", "API reference"), new DeployPart("guides", "Guides")]);
        var branch = new DeployMode("Main", "refs/heads/main", new Dictionary<string, string> { ["environment"] = "Main" }, null, []);
        var profile = PartsProfile() with
        {
            Deployments = PartsProfile().Deployments! with { Deploy = _deploy with { Modes = [.. _deploy.Modes!, docs, branch] } },
        };
        DeployRunSnapshot With(Dictionary<string, string> parameters, string source = "refs/tags/v1.0.0") =>
            Run(1, source, 0, DeployStageState.Succeeded, parameters: parameters);

        var deploy = profile.Deployments!.Deploy!;
        await Assert.That(DeploymentRules.ModeOf(With(new() { ["environment"] = "Docs" }), deploy, null)).IsEqualTo(docs);
        await Assert.That(DeploymentRules.ModeOf(With(new() { ["environment"] = "Docs" }, "refs/heads/main"), deploy, null)).IsNull();
        await Assert.That(DeploymentRules.ModeOf(With(new() { ["environment"] = "Main" }, "refs/heads/main"), deploy, null)).IsEqualTo(branch);
        await Assert.That(DeploymentRules.ModeOf(With([]), deploy, null)).IsNull();

        // The Docs mode's own parts: Guides off names API reference; the shared parts say nothing here.
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["environment"] = "Docs", ["guides"] = "false" }), profile)).IsEquivalentTo(["API reference"]);
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["environment"] = "Docs", ["deployWeb"] = "false" }), profile)).IsNull();
        // A mode with no parts says nothing; a run of no known mode reads the shared parts.
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["environment"] = "Main", ["deployWeb"] = "false" }, "refs/heads/main"), profile)).IsNull();
        await Assert.That(DeploymentRules.OnlyParts(With(new() { ["deployWeb"] = "false" }), profile)).IsEquivalentTo(["API"]);
    }

    // Every part reads one group, so the ticks together meet it.
    [Test]
    public async Task The_parts_start_from_one_alternative_that_fits_the_mode()
    {
        var api = new DeployPart("api", "API");
        var web = new DeployPart("web", "Web");
        var target = _docsTest with
        {
            When = [new Dictionary<string, string> { ["api"] = "true", ["web"] = "false" }, new Dictionary<string, string> { ["api"] = "false", ["web"] = "true", ["mode"] = "web" }],
        };

        // The first alternative: API on, Web off (never both on, which meets neither).
        await Assert.That((DeploymentActionRules.PartDefault(api, target), DeploymentActionRules.PartDefault(web, target))).IsEqualTo((true, false));
        var sent = new Dictionary<string, string> { ["api"] = "true", ["web"] = "false" };
        await Assert.That(DeploymentRules.MeetsWhen(target.When, sent, null)).IsTrue();

        // A mode that sends api=false contradicts the first (the mode's own value wins over a part): the second fits, so
        // Web on; a mode that only adds another parameter contradicts neither, and the first still holds.
        var webMode = new DeployMode("Web", "tag", new Dictionary<string, string> { ["api"] = "false", ["mode"] = "web" });
        await Assert.That(DeploymentActionRules.GroupFor(target, new DeployMode("Other", "tag", new Dictionary<string, string> { ["mode"] = "web" }))).IsSameReferenceAs(target.When![0]);
        await Assert.That(DeploymentActionRules.GroupFor(target, webMode)).IsSameReferenceAs(target.When![1]);
        await Assert.That((DeploymentActionRules.PartDefault(api, target, webMode), DeploymentActionRules.PartDefault(web, target, webMode))).IsEqualTo((false, true));
        await Assert.That(DeploymentActionRules.GroupFor(_docsTest with { When = null }, webMode)).IsNull();
    }

    [Test]
    public async Task A_part_starts_ticked_when_any_alternative_wants_it()
    {
        var part = new DeployPart("includeDocs", "Docs site", false);
        var api = new DeployPart("deployApi", "API");
        var docsOrApi = _docsTest with { When = [new Dictionary<string, string> { ["includeDocs"] = "true" }, new Dictionary<string, string> { ["deployApi"] = "true" }] };
        var apiOff = _docsTest with { When = [new Dictionary<string, string> { ["deployApi"] = "false" }, new Dictionary<string, string> { ["region"] = "eu" }] };

        await Assert.That(DeploymentActionRules.PartDefault(part, docsOrApi)).IsTrue();
        await Assert.That(DeploymentActionRules.PartDefault(api, docsOrApi)).IsTrue();
        // No group wants it on and one wants it off: off.
        await Assert.That(DeploymentActionRules.PartDefault(api, apiOff)).IsFalse();
        await Assert.That(DeploymentActionRules.PartDefault(part, apiOff)).IsFalse();
    }

    [Test]
    public async Task A_deployment_carries_its_part_note_to_the_row_and_the_pane()
    {
        var profile = PartsProfile();
        var run = Run(1, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded, parameters: new() { ["deployWeb"] = "false" });
        var waiting = Run(2, "refs/tags/v1.1.0", 5, DeployStageState.Waiting, parameters: new() { ["deployWeb"] = "false" }, approval: _approval);

        var target = DeploymentRules.StateOf(_apiTest, new DeploymentList([run, waiting], [], DeploymentList.CurrentVersion), profile);

        await Assert.That(target.Current!.PartsNote).IsEqualTo("API only");
        await Assert.That(DeploymentPresenter.CurrentParts(target)).IsEqualTo("API only");
        await Assert.That(DeploymentPresenter.IncomingBadge(target)).IsEqualTo("↑ v1.1.0 waiting · API only");
        await Assert.That(DeploymentPresenter.IncomingCompact(target)).IsEqualTo("↑ v1.1.0");
        await Assert.That(DeploymentPresenter.DeploymentNote(target.Current)).EndsWith(" · Robin Sample · API only");
        var row = new DeploymentTargetRowViewModel(target.Key);
        row.Update(target, _day.AddDays(1));
        await Assert.That(row.CurrentParts).IsEqualTo("API only");
        await Assert.That(row.HasCurrentParts).IsTrue();
    }

    // ---- Shared stages and rollback ----

    [Test]
    public async Task Targets_on_the_same_stage_of_a_same_pipeline_share_it()
    {
        var targets = new[] { _apiTest, _docsTest, _siteProd, new DeployTarget("other", "Test", [30], "deploy_test") };

        await Assert.That(DeploymentRules.SharesStageWith(_apiTest, targets)).IsEquivalentTo(["shop-api docs/Test"]);
        await Assert.That(DeploymentRules.SharesStageWith(_siteProd, targets)).IsEmpty();
        await Assert.That(DeploymentRules.RollbackOf(_apiTest, targets)).IsEqualTo(RollbackPolicy.RefusedSharedStage);
        await Assert.That(DeploymentRules.RollbackOf(_docsTest, targets)).IsEqualTo(RollbackPolicy.RefusedByProfile);
        await Assert.That(DeploymentRules.RollbackOf(_apiTest with { Rollback = true }, targets)).IsEqualTo(RollbackPolicy.Allowed);
        await Assert.That(DeploymentRules.RollbackOf(_siteProd, targets)).IsEqualTo(RollbackPolicy.Allowed);
    }

    [Test]
    public async Task A_run_whose_timeline_failed_is_unknown_for_the_targets_it_counts_for()
    {
        var unread = Run(4, "refs/tags/v1.0.0", 0, DeployStageState.Succeeded) with { Stages = null, TimelineError = "Azure DevOps answered with HTTP 500." };

        var state = State(_apiTest, unread);
        var site = State(_siteProd, unread);

        await Assert.That(state.UnknownRuns.Single()).IsEqualTo(new UnknownRun(4, "Azure DevOps answered with HTTP 500.", IsFinished: true));
        await Assert.That(site.UnknownRuns).IsEmpty();
        await Assert.That(State(_apiTest, unread with { Status = RunState.Running }).UnknownRuns.Single().IsFinished).IsFalse();
    }

    [Test]
    public async Task The_runs_read_default_to_ten()
    {
        await Assert.That(DeploymentRules.RunsOf(_siteProd)).IsEqualTo(DeploymentRules.DefaultRuns);
        await Assert.That(DeploymentRules.RunsOf(_siteProd with { Runs = 25 })).IsEqualTo(25);
        await Assert.That(DeploymentRules.RunsOf(_siteProd with { Runs = 0 })).IsEqualTo(DeploymentRules.DefaultRuns);
    }

    [Test]
    public async Task An_environment_comes_from_the_profile()
    {
        var state = State(_siteProd);

        await Assert.That(state.Environment!.Production).IsTrue();
        await Assert.That(state.Key).IsEqualTo("site/Prod");
    }
}
