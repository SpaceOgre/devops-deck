using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The same result needs the same guard, whichever button leads to it (docs/agents/ways-to-deploy.md, "Every way to
/// production"): a rerun of a deploy run, an approval opened beside and a roll back whose run has later stages say what runs
/// now, never confirm with Enter on production, and take the environment's name for an older version.
/// <para>
/// On one thread, as the app's window: the approvals and the deploy targets are two reads that both work the approval rows
/// out again, and on the thread pool the two do it at the same time and break the list.
/// </para>
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployGuardTests
{
    private static readonly DateTimeOffset _day = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DeployTarget _test = new("shop-api", "Test", [11], "deploy_test", When: [new Dictionary<string, string> { ["deployApi"] = "true" }]);
    private static readonly DeployTarget _prod = new("shop-api", "Prod", [11], "deploy_prod", When: [new Dictionary<string, string> { ["deployApi"] = "true" }]);
    private static readonly DeployTarget _docsProd = new("shop-api docs", "Prod", [11], "deploy_prod");
    private static readonly Guid _a115 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115");
    private static readonly Guid _a130 = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130");
    private const string Other = "89abcdef0123456789abcdef0123456789abcdef";
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d003");

    private static readonly ConnectionProfile _profile = new(
        Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod", Production: true)],
        Deployments: new DeploymentSettings([_test, _prod], new Dictionary<string, string> { ["deployApi"] = "true" }, Redeploy: new RedeploySettings(13, "environment", "redeployOf")),
        Versioning: new VersioningSettings("shop-api", "v{major}.{minor}.{patch}"));

    // ---- What a rerun deploys, and whether it is older ----

    [Test]
    public async Task What_a_tag_may_deploy_is_never_less_than_what_is_known()
    {
        IReadOnlyDictionary<string, string> Group(string name, string value) => new Dictionary<string, string> { [name] = value };
        var profile = _profile with
        {
            Deployments = new DeploymentSettings(
                [
                    new DeployTarget("shop", "Test", [11], "deploy_test"),
                    new DeployTarget("shop", "Prod", [11], "deploy_prod", When: [Group("environment", "Live")]),
                    new DeployTarget("shop", "Demo", [11], "deploy_demo", When: [Group("demo", "true")]),
                    new DeployTarget("site", "Prod", [12], "deploy_prod", Source: DeploySource.Branch),
                ],
                ParameterDefaults: new Dictionary<string, string> { ["demo"] = "false" }),
        };
        DeployRunSnapshot Started(int pipeline, params (string Name, string Value)[] given) =>
            Run(1, "refs/tags/v2.8.0", 0) with { DefinitionId = pipeline, Parameters = given.ToDictionary(p => p.Name, p => p.Value) };
        string Of(bool isAll, params DeployRunSnapshot[] started) => string.Join(' ', DeployGuards.TagTargets(started, isAll, profile).Select(t => t.Key));

        // Nobody knows what "environment" will be, so production is possible; "demo" is known to be false.
        await Assert.That(Of(false)).IsEqualTo("shop/Test shop/Prod");
        await Assert.That(Of(true, Started(11))).IsEqualTo("shop/Test shop/Prod");
        await Assert.That(Of(true, Started(11, ("environment", "Trial")))).IsEqualTo("shop/Test");

        // What was seen to start is listed, whatever it deploys usually, together with what may start too.
        await Assert.That(Of(false, Started(12))).IsEqualTo("site/Prod shop/Test shop/Prod");
        await Assert.That(Of(true)).IsEqualTo("");
    }

    private static readonly string[] _environments = ["Test", "Prod", "Other"];

    /// <summary>Where production is no target of tags the desktop lists nothing that is only guessed; the phone asks for all of it.</summary>
    [Test]
    public async Task What_a_tag_may_deploy_is_guessed_without_production_only_when_asked_for()
    {
        var profile = ConnectionProfile.None with
        {
            Environments = [new("Test"), new("Prod", Production: true)],
            Deployments = new DeploymentSettings([new DeployTarget("shop", "Test", [11], "deploy_test", Source: DeploySource.Tag), new DeployTarget("site", "Prod", [12], "deploy_prod", Source: DeploySource.Branch)]),
        };
        await Assert.That(DeployGuards.TagTargets([], false, profile).Select(t => t.Key)).IsEmpty();
        await Assert.That(DeployGuards.TagTargets([], false, profile, guessesAlways: true).Select(t => t.Key)).IsEquivalentTo(["shop/Test"]);
        await Assert.That(DeployGuards.TagTargets([], true, profile, guessesAlways: true)).IsEmpty();
    }

    [Test]
    public async Task What_is_not_known_not_to_be_production_may_be()
    {
        var marked = ConnectionProfile.None with { Environments = [new("Test"), new("Prod", Production: true)] };
        var none = ConnectionProfile.None with { Environments = [new("Test"), new("Prod")] };
        await Assert.That((string[])[.. _environments.Where(e => DeployGuards.MayBeProduction(e, marked))]).IsEquivalentTo(["Prod", "Other"]);
        await Assert.That((string[])[.. _environments.Where(e => DeployGuards.MayBeProduction(e, none))]).IsEquivalentTo(["Test", "Prod", "Other"]);
    }

    [Test]
    public async Task A_rerun_deploys_the_targets_of_its_failed_stages_and_of_those_after_them()
    {
        var old = Run(1, "refs/tags/v2.7.1", 0, ("deploy_test", DeployStageState.Failed), ("deploy_prod", DeployStageState.NotRun));
        var now = Run(2, "refs/tags/v2.8.0", 24, ("deploy_test", DeployStageState.Succeeded), ("deploy_prod", DeployStageState.Succeeded));

        var deploys = Deploys(old, [Stage("build", 1, StageResult.Succeeded), Stage("deploy_test", 2, StageResult.Failed), Stage("deploy_prod", 3, StageResult.Skipped)], old, now);

        await Assert.That(deploys).IsEquivalentTo(
            [
                new RunDeploy("shop-api · Test", "Test", false, "v2.8.0 (run 2)", "v2.7.1", RunDeployAge.Older),
                new RunDeploy("shop-api · Prod", "Prod", true, "v2.8.0 (run 2)", "v2.7.1", RunDeployAge.Older, After: "deploy_prod"),
            ],
            CollectionOrdering.Matching);

        // Only production failed: Test, before it, does not run again. A run that did not deploy the app reaches nothing.
        IReadOnlyList<StageSnapshot> prodFailed = [Stage("deploy_test", 2, StageResult.Succeeded), Stage("deploy_prod", 3, StageResult.Failed)];
        await Assert.That(Deploys(old, prodFailed, old, now).Select(d => d.Target)).IsEquivalentTo(["shop-api · Prod"]);
        await Assert.That(Deploys(old with { Parameters = new Dictionary<string, string> { ["deployApi"] = "false" } }, prodFailed, old, now)).IsEmpty();
    }

    [Test]
    public async Task A_run_is_compared_by_version_else_by_the_same_commit_of_the_same_branch_else_not_at_all()
    {
        async Task Is(RunDeployAge expected, DeployRunSnapshot run, params DeployRunSnapshot[] others)
        {
            IReadOnlyList<StageSnapshot> failed = [Stage("deploy_prod", 3, StageResult.Failed)];
            await Assert.That(Deploys(run, failed, [run, .. others]).Single().Age).IsEqualTo(expected);
        }

        DeployRunSnapshot Failed(int id, string branch, int hours) => Run(id, branch, hours, ("deploy_prod", DeployStageState.Failed));
        DeployRunSnapshot Done(int id, string branch, int hours) => Run(id, branch, hours, ("deploy_prod", DeployStageState.Succeeded));

        await Is(RunDeployAge.Older, Failed(1, "refs/tags/v2.7.1", 0), Done(2, "refs/tags/v2.8.0", 24));
        // By version, not by when it was queued.
        await Is(RunDeployAge.Older, Failed(3, "refs/tags/v2.7.1", 48), Done(2, "refs/tags/v2.8.0", 24));
        await Is(RunDeployAge.NotOlder, Failed(1, "refs/tags/v2.8.0", 0), Done(2, "refs/tags/v2.8.0", 24));
        await Is(RunDeployAge.NotOlder, Failed(3, "refs/tags/v2.9.0", 48), Done(2, "refs/tags/v2.8.0", 24));
        // The same commit of the same branch, whichever run was queued first.
        await Is(RunDeployAge.NotOlder, Failed(1, "refs/heads/main", 0), Done(2, "refs/heads/main", 24));
        await Is(RunDeployAge.NotOlder, Failed(3, "refs/heads/main", 48), Done(2, "refs/heads/main", 24));
        // Another commit of it: a run can be queued at an older commit, so the one queued later may be the older code.
        await Is(RunDeployAge.Unknown, Failed(3, "refs/heads/main", 48) with { Commit = Other }, Done(2, "refs/heads/main", 24));
        await Is(RunDeployAge.Unknown, Failed(1, "refs/heads/main", 0) with { Commit = Other }, Done(2, "refs/heads/main", 24));
        await Is(RunDeployAge.Unknown, Failed(3, "refs/heads/main", 48) with { Commit = null }, Done(2, "refs/heads/main", 24) with { Commit = null });
        // Another branch, a branch over a version, nothing deployed in the runs read: not known, never "newer".
        await Is(RunDeployAge.Unknown, Failed(3, "refs/heads/hotfix", 48), Done(2, "refs/heads/main", 24));
        await Is(RunDeployAge.Unknown, Failed(3, "refs/heads/main", 48), Done(2, "refs/tags/v2.8.0", 24));
        await Is(RunDeployAge.Unknown, Failed(3, "refs/tags/v2.9.0", 48));
        // A run there whose stages could not be read may have deployed something newer.
        // Finished or not: one that has finished may be what runs there now.
        await Is(RunDeployAge.Unknown, Failed(3, "refs/tags/v2.9.0", 48), Done(2, "refs/tags/v2.8.0", 24), Done(4, "refs/tags/v3.0.0", 60) with { Stages = null, TimelineError = "No answer." });
        await Is(RunDeployAge.Unknown, Failed(3, "refs/tags/v2.9.0", 48), Done(2, "refs/tags/v2.8.0", 24), Done(4, "refs/tags/v3.0.0", 60) with { Status = RunState.Running, Stages = null, TimelineError = "No answer." });
    }

    [Test]
    public async Task What_an_approval_brings_is_called_newer_only_by_version_and_the_same_only_when_it_is()
    {
        async Task Is(ApprovalChange expected, DeployRunSnapshot waiting, params DeployRunSnapshot[] others)
        {
            var target = State(_prod, [waiting, .. others]);
            await Assert.That(DeployGuards.ChangeOf(target.Deployments.First(d => d.RunId == waiting.Id), target)).IsEqualTo(expected);
        }

        DeployRunSnapshot Waits(string branch) => Run(3, branch, 48, ("deploy_prod", DeployStageState.Waiting));
        DeployRunSnapshot Done(int id, string branch, int hours = 24) => Run(id, branch, hours, ("deploy_prod", DeployStageState.Succeeded));
        var unread = Done(4, "refs/tags/v3.0.0", 60) with { Stages = null, TimelineError = "No answer." };

        await Is(ApprovalChange.Older, Waits("refs/tags/v2.7.1"), Done(2, "refs/tags/v2.8.0"));
        await Is(ApprovalChange.Same, Waits("refs/tags/v2.8.0"), Done(2, "refs/tags/v2.8.0"));
        await Is(ApprovalChange.Newer, Waits("refs/tags/v2.9.0"), Done(2, "refs/tags/v2.8.0"));
        await Is(ApprovalChange.Same, Waits("refs/heads/main"), Done(2, "refs/heads/main"));
        await Is(ApprovalChange.Unknown, Waits("refs/heads/main") with { Commit = Other }, Done(2, "refs/heads/main"));
        await Is(ApprovalChange.Unknown, Waits("refs/heads/hotfix"), Done(2, "refs/heads/main"));
        await Is(ApprovalChange.Unknown, Waits("refs/tags/v2.9.0"), Done(2, "refs/heads/main"));
        await Is(ApprovalChange.Unknown, Waits("refs/tags/v2.9.0"));

        // A run whose stages could not be read may have put something else there: never newer or the same, still older.
        await Is(ApprovalChange.Unknown, Waits("refs/tags/v2.9.0"), Done(2, "refs/tags/v2.8.0"), unread);
        await Is(ApprovalChange.Unknown, Waits("refs/tags/v2.8.0"), Done(2, "refs/tags/v2.8.0"), unread);
        await Is(ApprovalChange.Unknown, Waits("refs/heads/main"), Done(2, "refs/heads/main"), unread);
        await Is(ApprovalChange.Older, Waits("refs/tags/v2.7.1"), Done(2, "refs/tags/v2.8.0"), unread);
    }

    [Test]
    public async Task A_rerun_says_what_is_there_already_and_not_what_only_may_come()
    {
        var old = Run(1, "refs/tags/v2.7.1", 0, ("deploy_prod", DeployStageState.Failed));
        var waiting = Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Waiting));
        var unsure = Run(3, "refs/tags/v2.9.0", 48, ("deploy_prod", DeployStageState.Queued)) with { MayGoTo = ["Prod"] };
        IReadOnlyList<StageSnapshot> failed = [Stage("deploy_prod", 3, StageResult.Failed)];

        await Assert.That(Deploys(old, failed, old, waiting, unsure).Single().InFlight).IsEqualTo("v2.8.0 waiting for approval (run 2)");
        await Assert.That(Deploys(old, failed, old, unsure).Single().InFlight).IsNull();
    }

    [Test]
    public async Task What_a_pull_requests_run_deployed_is_what_a_rerun_is_compared_with()
    {
        // The target shows the pull request's code as what runs now, so a version over it cannot be compared.
        var old = Run(1, "refs/tags/v2.7.1", 0, ("deploy_prod", DeployStageState.Failed));
        var version = Run(2, "refs/tags/v2.7.0", -24, ("deploy_prod", DeployStageState.Succeeded));
        var pullRequest = Run(3, "refs/pull/4821/merge", 24, ("deploy_prod", DeployStageState.Succeeded));

        var deploys = Deploys(old, [Stage("deploy_prod", 3, StageResult.Failed)], old, version, pullRequest).Single();

        await Assert.That(deploys.Now).EndsWith("(run 3)");
        await Assert.That(deploys.Age).IsEqualTo(RunDeployAge.Unknown);
    }

    // ---- The rerun's dialog ----

    [Test]
    public async Task Rerunning_an_older_run_onto_production_takes_the_environments_name_and_never_enter()
    {
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9125);
        var action = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.Read(
            [new RunDeploy("web · Prod", "Prod", true, "v2.8.0 (run 9128)", "v2.7.1", RunDeployAge.Older, "v2.8.1 waiting for approval (run 9131)")]));

        await Assert.That(action.Consequence).EndsWith("\n\nweb · Prod (production): v2.8.0 (run 9128) → v2.7.1");
        await Assert.That(action.Warning).IsEqualTo(
            "v2.7.1 is older than what web · Prod runs now, v2.8.0 (run 9128): this takes Prod back.\n"
            + "web · Prod has v2.8.1 waiting for approval (run 9131) already: this run deploys there as well.");
        await Assert.That(action.IsDestructive).IsTrue();

        var pipeline = new ActionPipeline();
        _ = pipeline.RunAsync(action);
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.TypedNameLabel).IsEqualTo("Type Prod to confirm");
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type the environment's name, Prod, exactly to enable Retry the stage.");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Confirm();
        await Assert.That(pipeline.IsConfirming).IsTrue();
        pipeline.TypedName = "Prod";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        await Assert.That(pipeline.PendingReadyText).IsNull();
        pipeline.Cancel();
    }

    [Test]
    [Arguments(true, RunDeployAge.NotOlder, false, null)]
    [Arguments(true, RunDeployAge.Unknown, false, "Prod")]
    [Arguments(false, RunDeployAge.NotOlder, true, null)]
    [Arguments(false, RunDeployAge.Older, true, null)]
    public async Task On_production_enter_never_confirms_and_what_cannot_be_compared_takes_the_name(bool production, RunDeployAge age, bool enter, string? name)
    {
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9125);
        var environment = production ? "Prod" : "Test";

        var action = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.Read([new RunDeploy($"web · {environment}", environment, production, "v1 (run 1)", "v2", age)]));

        await Assert.That(action.ConfirmsOnEnter).IsEqualTo(enter);
        await Assert.That(action.RequiredName).IsEqualTo(name);
        await Assert.That(action.Warning is not null).IsEqualTo(age != RunDeployAge.NotOlder);
    }

    [Test]
    public async Task Targets_not_read_or_not_found_are_said_and_take_the_stages_name()
    {
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9125);

        var notRead = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.NotRead("No answer."));
        await Assert.That(notRead.Warning).IsEqualTo("What runs now where this run deploys could not be read, so it could not be compared: No answer. It may put an older version back.");
        var noTarget = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.Read([]));
        await Assert.That(noTarget.Warning!).StartsWith("None of the profile's deploy targets matches the stages that run again");

        // Asked for without having read anything, the dialog has the same guard.
        foreach (var action in new[] { notRead, noTarget, RerunFailedJobs.Create(fixtures.Connection, run, null) })
        {
            await Assert.That(action.ConfirmsOnEnter).IsFalse();
            await Assert.That(action.RequiredName).IsEqualTo("Deploy to Prod");
            await Assert.That(action.RequiredNameOf).IsEqualTo("stage");
        }

        // The implicit stage is never shown: the pipeline's name instead.
        var implicitStage = run with { Stages = [Stage("__default", 1, StageResult.Failed)] };
        var jobs = RerunFailedJobs.Create(fixtures.Connection, implicitStage, null);
        await Assert.That(jobs.RequiredName).IsEqualTo("web Deploy");
        await Assert.That(jobs.RequiredNameOf).IsEqualTo("pipeline");
        await Assert.That(jobs.ConfirmsOnEnter).IsFalse();
    }

    [Test]
    public async Task A_failed_stage_that_fits_no_target_is_only_said_beside_one_that_does()
    {
        var run = Run(3, "refs/tags/v2.8.0", 24, ("deploy_test", DeployStageState.Failed));
        IReadOnlyList<StageSnapshot> stages = [Stage("deploy_test", 1, StageResult.Failed), Stage("deploy_eu", 2, StageResult.Failed), Stage("clean_up", 3, StageResult.Skipped)];
        await Assert.That(DeployGuards.UnmatchedStages(run, StagesRunAgain.OfFailed(stages).Again, _profile)).IsEquivalentTo(["deploy_eu"]);
        // A target that the run left out is no fit either.
        await Assert.That(DeployGuards.UnmatchedStages(run with { Parameters = new Dictionary<string, string> { ["deployApi"] = "false" } }, StagesRunAgain.OfFailed(stages).Again, _profile)).IsEquivalentTo(["deploy_test", "deploy_eu"]);

        using var fixtures = new DefaultFixtures();
        var failed = await RunAsync(fixtures, 9125);
        RunDeploy To(string environment, bool production, RunDeployAge age) => new($"web · {environment}", environment, production, "v1 (run 1)", "v2", age);

        var action = RerunFailedJobs.Create(fixtures.Connection, failed, null, new RunDeploys.Read([To("Test", false, RunDeployAge.NotOlder)], Unmatched: ["Deploy to EU"]));
        await Assert.That(action.Warning).IsEqualTo("Deploy to EU fits none of the profile's deploy targets, so what it replaces is not known. It may put an older version back.");
        await Assert.That((action.RequiredName, action.RequiredNameOf, action.ConfirmsOnEnter)).IsEqualTo(((string?)null, "environment", true));

        var both = RerunFailedJobs.Create(fixtures.Connection, failed, null, new RunDeploys.Read([To("Prod", true, RunDeployAge.Older)], Unmatched: ["Deploy to EU"]));
        await Assert.That((both.RequiredName, both.RequiredNameOf)).IsEqualTo(("Prod", "environment"));
        await Assert.That(both.Warning!).Contains("Deploy to EU fits none");
    }

    [Test]
    public async Task A_run_that_deploys_nothing_keeps_its_plain_dialog()
    {
        using var fixtures = new DefaultFixtures();

        var build = await RunAsync(fixtures, 9117);
        var pullRequest = (await RunAsync(fixtures, 9125)) with
        {
            SourceBranch = "refs/pull/4821/merge",
            PullRequestId = 4821,
            Stages = [Stage("deploy_test", 1, StageResult.Succeeded), Stage("tests", 2, StageResult.Failed)],
        };
        // The jobs of a pipeline without stages say nothing about a deployment.
        var jobs = pullRequest with { Stages = [Stage("__default", 1, StageResult.Failed)] };
        foreach (var run in new[] { build, pullRequest, jobs })
        {
            await Assert.That(RerunFailedJobs.Deploys(fixtures.Connection, run)).IsFalse();
            var action = RerunFailedJobs.Create(fixtures.Connection, run, null);
            await Assert.That(action.ConfirmsOnEnter).IsTrue();
            await Assert.That(action.RequiredName).IsNull();
            await Assert.That(action.Warning).IsNull();
        }
    }

    [Test]
    public async Task A_pull_request_run_whose_stage_deploys_a_target_has_the_rules_too()
    {
        using var fixtures = new DefaultFixtures();
        var run = (await RunAsync(fixtures, 9125)) with { SourceBranch = "refs/pull/4821/merge", PullRequestId = 4821 };
        await Assert.That(RerunFailedJobs.Deploys(fixtures.Connection, run)).IsTrue();
        await Assert.That(RerunFailedJobs.Create(fixtures.Connection, run, null).RequiredName).IsEqualTo("Deploy to Prod");

        // It is on another branch than what runs there, so it cannot be compared.
        var failed = Run(3, "refs/pull/4821/merge", 48, ("deploy_prod", DeployStageState.Failed));
        var deploys = Deploys(failed, [Stage("deploy_prod", 3, StageResult.Failed)], failed, Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Succeeded)));
        await Assert.That(deploys.Single().Age).IsEqualTo(RunDeployAge.Unknown);
    }

    [Test]
    public async Task The_run_pane_reads_the_targets_before_the_rerun_dialog_opens()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var tab = new PipelineRunItemTab(9125, test.Services.Connection.Primary!, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.StartAction("rerun-failed")).IsTrue();
        await Assert.That(tab.Detail.RerunPreparing).IsEqualTo("Reading what runs now where web Deploy release-20261214.1 deploys…");
        await tab.Detail.WhenPreparedAsync();
        var action = await test.Services.Actions.WhenConfirmingAsync();

        await Assert.That(tab.Detail.RerunPreparing).IsNull();
        await Assert.That(action.Consequence).Contains("\nweb · Prod (production): main @ ");
        await Assert.That(action.Consequence).Contains("\nweb · Demo: main @ ");
        await Assert.That(action.Consequence).EndsWith(", if Deploy to Demo runs after it");
        await Assert.That(action.ConfirmsOnEnter).IsFalse();
        await Assert.That(DeploymentLists.Peek(test.Services.Connection.Primary!)).IsNull();
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task A_failed_read_of_the_targets_is_said_in_the_rerun_dialog()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9125, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;

        tab.StartAction("rerun-failed");
        await tab.Detail.WhenPreparedAsync();
        var action = await test.Services.Actions.WhenConfirmingAsync();

        await Assert.That(action.Warning!).StartsWith("What runs now where this run deploys could not be read");
        await Assert.That(action.RequiredName).IsEqualTo("Deploy to Prod");
        test.Services.Actions.Cancel();
    }

    [Test]
    public async Task Leaving_while_the_targets_are_read_opens_no_dialog()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PipelineRunItemTab(9125, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixtures.Capture.Hold = _ => release.Task;

        tab.StartAction("rerun-failed");
        tab.OnHidden();
        var preparing = tab.Detail.RerunPreparing;
        release.SetResult();
        await tab.Detail.WhenPreparedAsync();

        await Assert.That(preparing).IsNull();
        await Assert.That(test.Services.Actions.Pending).IsNull();
    }

    // ---- Approvals ----

    [Test]
    public async Task An_approval_opened_beside_has_the_targets_warning_and_takes_the_name_to_approve()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a115"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        var row = tab.Detail.Selected!;
        await Assert.That(row.NewerWarning).IsEqualTo(
            "Another run of v2.7.1 (run 9119) was deployed to orders-api · Prod: approving this one deploys the same version.");
        var approval = row.Snapshot!;
        await Assert.That(ApproveDeployment.Create(fixtures.Connection, approval, null).RequiredName).IsNull();

        // The same label over itself takes nothing back; an older one does.
        var older = approval with { Guard = new ApprovalGuard("Prod") };
        var approve = ApproveDeployment.Create(fixtures.Connection, older, null);
        await Assert.That(approve.RequiredName).IsEqualTo("Prod");
        await Assert.That(approve.ConfirmsOnEnter).IsFalse();
        var reject = RejectDeployment.Create(fixtures.Connection, older, null);
        await Assert.That(reject.RequiredName).IsNull();
        await Assert.That(reject.ConfirmsOnEnter).IsTrue();
    }

    [Test]
    public async Task Home_keeps_the_targets_judgement_after_the_Deployments_page_was_shown_and_hidden()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        _ = test.Services.Connection.VerifyAsync();
        using var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();

        // Each page keeps what it registered while it is hidden: only the shown one's judges.
        home.OnHidden();
        using var page = new DeploymentsViewModel(home.Approvals!.Lists.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.OnHidden();
        home.OnShown();
        await home.WhenLoadedAsync();

        var row = home.Approvals!.Rows.Single(r => r.Id == _a130);
        await Assert.That(row.Snapshot!.Targets.Select(t => t.App)).IsEquivalentTo(["web"]);
        await Assert.That(row.NewerWarning).StartsWith("main @ 0b1c2d3 also waits for approval at web · Prod");
        await Assert.That(ApproveDeployment.Check(row.Snapshot!).CanRun).IsTrue();
    }

    [Test]
    public async Task The_Deployments_page_keeps_its_judgement_when_home_registers_later_and_needs_none()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = new DeploymentsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.Approvals!.IsOthersOpen = true;
        await page.WhenLoadedAsync();

        // Home's: registered last, and nothing waits for me there.
        using var later = DeploymentApprovalTargets.For(fixtures.Connection, test.Services.Sync, test.Services.Settings)!;
        using var handle = page.Approvals!.Lists.UseTargets(later);
        var row = page.Approvals!.OtherRows.Single(r => r.Id == _a115);
        await Assert.That(row.Snapshot!.Targets.Select(t => t.App)).IsEquivalentTo(["orders-api"]);
        await Assert.That(ApproveDeployment.Check(row.Snapshot!).CanRun).IsTrue();

        // Needed by nobody is not read: nothing is answered on it.
        page.OnHidden();
        await Assert.That(later.State).IsEqualTo(ApprovalReadState.Reading);
        await Assert.That(row.Snapshot!.Details).IsEqualTo(ApprovalReadState.Reading);
        await Assert.That(ApproveDeployment.Check(row.Snapshot!).CanRun).IsFalse();
    }

    [Test]
    public async Task An_approval_opened_beside_is_not_answered_while_the_targets_cannot_be_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        fixtures.Capture.Status = (_, uri) => uri.Contains("tagFilters=", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        await Assert.That(tab.Detail.ApproveAction.CanRun).IsFalse();
        await Assert.That(tab.Detail.UnavailableReason!).StartsWith("What runs now where it deploys could not be read");
    }

    [Test]
    public async Task Approving_older_over_newer_on_production_is_marked_and_elsewhere_or_when_the_newer_only_waits_is_not()
    {
        var waiting = Run(1, "refs/tags/v2.7.2", 0, ("deploy_prod", DeployStageState.Waiting));
        ApprovalGuard? Guard(DeployTarget target, params DeployRunSnapshot[] runs) => GuardOf(target, runs);
        var before = Run(3, "refs/tags/v2.7.1", -24, ("deploy_prod", DeployStageState.Succeeded));

        await Assert.That(Guard(_prod, waiting, before, Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Succeeded)))).IsEqualTo(new ApprovalGuard("Prod"));
        await Assert.That(Guard(_prod, waiting, before, Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Running)))).IsEqualTo(new ApprovalGuard("Prod"));
        await Assert.That(Guard(_prod, waiting, before, Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Queued)))).IsNull();
        await Assert.That(Guard(_test, Run(1, "refs/tags/v2.7.2", 0, ("deploy_test", DeployStageState.Waiting)), Run(2, "refs/tags/v2.8.0", 24, ("deploy_test", DeployStageState.Succeeded)))).IsNull();
    }

    [Test]
    public async Task Approving_a_stage_that_deploys_two_production_environments_takes_both_names()
    {
        var us = new DeployTarget("shop-api", "Prod-US", [11], "deploy_prod");
        var profile = _profile with
        {
            Environments = [.. _profile.EnvironmentList, new EnvironmentSettings("Prod-US", Production: true)],
            Deployments = _profile.Deployments! with { Targets = [_prod, us] },
        };
        var list = new DeploymentList(
            [Run(1, "refs/tags/v2.7.2", 0, ("deploy_prod", DeployStageState.Waiting)), Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Succeeded))],
            [],
            DeploymentList.CurrentVersion);

        var guard = DeployGuards.ApprovalGuardOf(DeploymentRules.StateOfAll(list, profile), _approval, list, profile);

        await Assert.That(guard).IsEqualTo(new ApprovalGuard("Prod and Prod-US", null, TypedNames.Several));

        // Runs missed on one of them: one pair of brackets.
        var missed = list with { Runs = [Run(3, "refs/tags/v2.9.0", 48, ("deploy_prod", DeployStageState.Waiting)), list.Runs[1]], Missed = ["shop-api/Prod"] };
        var warning = DeployGuards.ApprovalGuardOf(DeploymentRules.StateOfAll(missed, profile), _approval, missed, profile)!.Warning!;
        await Assert.That(warning).StartsWith("v2.9.0 could not be compared with what shop-api · Prod runs now, not known (v2.8.0 on ");
        await Assert.That(warning).EndsWith(", later runs not all read): it may be older.");

        // Also when it is the second approval the stage waits for.
        var second = list with
        {
            Runs = [.. list.Runs.Select(r => r with
            {
                Stages = [.. r.Stages!.Select(s => s.State == DeployStageState.Waiting ? s with { ApprovalId = Guid.NewGuid(), OtherApprovals = [_approval] } : s)],
            })],
        };
        await Assert.That(DeployGuards.ApprovalGuardOf(DeploymentRules.StateOfAll(second, profile), _approval, second, profile)).IsEqualTo(guard);
    }

    [Test]
    public async Task Approving_onto_production_what_cannot_be_compared_takes_the_name()
    {
        DeployRunSnapshot Waiting(string branch) => Run(5, branch, 48, ("deploy_prod", DeployStageState.Waiting));
        DeployRunSnapshot Done(string branch) => Run(2, branch, 24, ("deploy_prod", DeployStageState.Succeeded));

        // Nothing known there, another branch, a version over a branch, and a run there whose stages could not be read.
        await Assert.That(GuardOf(_prod, Waiting("refs/tags/v2.8.0"))).IsEqualTo(
            new ApprovalGuard("Prod", "v2.8.0 could not be compared with what shop-api · Prod runs now, not known: it may be older."));
        await Assert.That(GuardOf(_prod, Waiting("refs/heads/hotfix"), Done("refs/heads/main"))!.Name).IsEqualTo("Prod");
        await Assert.That(GuardOf(_prod, Waiting("refs/tags/v2.8.0"), Done("refs/heads/main"))!.Name).IsEqualTo("Prod");
        await Assert.That(GuardOf(_prod, Waiting("refs/heads/main") with { Commit = Other }, Done("refs/heads/main"))!.Name).IsEqualTo("Prod");
        await Assert.That(GuardOf(_prod, Waiting("refs/tags/v2.8.0"), Done("refs/tags/v2.7.1"), Done("refs/tags/v2.9.0") with { Id = 4, Stages = null, TimelineError = "No answer." })!.Name).IsEqualTo("Prod");

        // The same or newer, and any environment that is not production, needs nothing.
        await Assert.That(GuardOf(_prod, Waiting("refs/tags/v2.8.0"), Done("refs/tags/v2.7.1"))).IsNull();
        await Assert.That(GuardOf(_prod, Waiting("refs/heads/main"), Done("refs/heads/main"))).IsNull();
        await Assert.That(GuardOf(_test, Run(5, "refs/tags/v2.8.0", 48, ("deploy_test", DeployStageState.Waiting)))).IsNull();

        // The dialog says why, after the newer run's own warning.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var approval = tab.Detail.Selected!.Snapshot!;
        await Assert.That(approval.Guard).IsEqualTo(new ApprovalGuard(
            "Prod", "main @ 4e5f6a7 could not be compared with what web · Prod runs now, main @ 9a3b7d8 (run 9118): it may be older."));
        var guarded = approval with { Guard = new ApprovalGuard("Prod", "It may be older.") };
        var approve = ApproveDeployment.Create(fixtures.Connection, guarded, null);
        await Assert.That(approve.Warning).IsEqualTo($"{ApprovalRules.NewerWarning(approval)}\nIt may be older.");
        await Assert.That(approve.RequiredName).IsEqualTo("Prod");
        await Assert.That(approve.ConfirmsOnEnter).IsFalse();
        await Assert.That(ApproveDeployment.Create(fixtures.Connection, guarded with { Newer = null }, null).Warning).IsEqualTo("It may be older.");
        await Assert.That(RejectDeployment.Create(fixtures.Connection, guarded, null).RequiredName).IsNull();
    }

    [Test]
    public async Task A_deploy_pipelines_approval_that_no_target_waits_for_takes_the_stages_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        using var targets = DeploymentApprovalTargets.For(fixtures.Connection, test.Services.Sync, test.Services.Settings)!;
        targets.IsNeeded = true;
        await targets.WhenReadAsync();

        // Judged once the targets were read after it was first seen.
        var unknown = tab.Detail.Selected!.Snapshot! with { Id = Guid.NewGuid() };
        await Assert.That(ApprovalRules.WithTargets(unknown, targets).Guard).IsNull();
        await DeploymentLists.Peek(fixtures.Connection)!.Source.RefreshNowAsync();
        // Whatever its resource is called: it need not be the environment's name in the profile.
        foreach (var resource in new[] { "Prod", "web-production", null })
        {
            var guarded = ApprovalRules.WithTargets(unknown with { Resource = resource }, targets);
            var approve = ApproveDeployment.Create(fixtures.Connection, guarded, null);
            await Assert.That(approve.RequiredName).IsEqualTo("Deploy to Prod");
            await Assert.That(approve.RequiredNameOf).IsEqualTo("stage");
            await Assert.That(approve.ConfirmsOnEnter).IsFalse();
            await Assert.That(approve.Warning!).EndsWith("None of the profile's deploy targets waits for this approval, so what it replaces is not known. It may put an older version back.");
        }

        var jobs = ApprovalRules.WithTargets(unknown with { StageRefName = "__default", Stage = "__default" }, targets).Guard!;
        await Assert.That((jobs.Name, jobs.NameOf)).IsEqualTo(("web Deploy", "pipeline"));
        await Assert.That(ApprovalRules.WithTargets(unknown with { Run = unknown.Run! with { PipelineId = 999 } }, targets).Guard).IsNull();
    }

    [Test]
    public async Task A_verdict_and_a_dialog_name_every_target_the_stage_deploys()
    {
        var waiting = Run(1, "refs/tags/v2.7.2", 0, ("deploy_prod", DeployStageState.Waiting));
        var newer = Run(2, "refs/tags/v2.8.0", 24, ("deploy_prod", DeployStageState.Succeeded));
        var verdict = DeploymentRules.ApprovalVerdictOf([State(_prod, waiting, newer), State(_docsProd, waiting, newer)], _approval)!.Newer!;
        await Assert.That(verdict.Warning!.Split('\n').Select(l => l[..l.IndexOf(" runs", StringComparison.Ordinal)])).IsEquivalentTo(["shop-api · Prod", "shop-api docs · Prod"], CollectionOrdering.Matching);

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();

        // Run 9131 deploys the docs too: its one stage then waits for two targets.
        fixtures.Capture.MapBody = (_, body) => WithDocs(body);
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var row = tab.Detail.Selected!;
        await Assert.That(ApprovalRules.DeploysSentence(row.Snapshot!)).IsEqualTo("The stage deploys orders-api and orders-api docs to Test.");
        await Assert.That(row.TargetLine).StartsWith("orders-api and 1 more to Test");
        await Assert.That(ApproveDeployment.Create(fixtures.Connection, row.Snapshot!, null).Consequence).EndsWith("The stage deploys orders-api and orders-api docs to Test.");
        await Assert.That(ApprovalRules.TargetLine(row.Snapshot! with { Targets = [new("orders-api", "Test"), new("web", "Prod")] })).StartsWith("orders-api to Test and 1 more");
    }

    [Test]
    public async Task Without_a_targets_verdict_a_newer_run_on_a_production_resource_takes_the_name_too()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var approval = tab.Detail.Selected!.Snapshot! with { Resource = "Prod", Guard = null };
        string? Name(NewerRunProgress progress, string resource) => ApproveDeployment.TakesBack(
            fixtures.Connection, approval with { Resource = resource, Newer = new NewerRunSnapshot(9140, "web Deploy", progress, null) });

        await Assert.That(Name(NewerRunProgress.Deployed, "Prod")).IsEqualTo("Prod");
        await Assert.That(Name(NewerRunProgress.Running, "Prod")).IsEqualTo("Prod");
        await Assert.That(Name(NewerRunProgress.Waiting, "Prod")).IsNull();
        await Assert.That(Name(NewerRunProgress.Deployed, "Test")).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Any_approval_is_answered_only_once_its_details_are_read(bool forOthers)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var approval = tab.Detail.Selected!.Snapshot! with { ForOthers = forOthers };

        await Assert.That(ApproveDeployment.Check(approval).CanRun).IsTrue();
        foreach (var state in new[] { ApprovalReadState.Reading, ApprovalReadState.Failed })
        {
            await Assert.That(ApproveDeployment.Check(approval with { Details = state }).CanRun).IsFalse();
            await Assert.That(RejectDeployment.Check(approval with { Details = state }).CanRun).IsFalse();
        }
    }

    // ---- Roll back ----

    [Test]
    public async Task Roll_back_names_the_later_stages_and_takes_productions_name_when_one_deploys_there()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await DeploymentActionsTests.StartAsync<RollBackForm>(test, page, "web/Test", "roll-back");
        await Assert.That(form.Facts).DoesNotContain(f => f.Contains("not rolled back", StringComparison.Ordinal));
        await Assert.That(form.Fill("run:9105")).IsTrue();

        await Assert.That(form.Facts).Contains(
            "Azure DevOps may run the stages after it again: Deploy to Prod (web · Prod, production) and Deploy to Demo (web · Demo). They would go back to that run too.");
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Cancel();
        await pipeline.LastRun;

        // The last stage has none after it.
        var last = await DeploymentActionsTests.StartAsync<RollBackForm>(test, page, "orders-api/Demo", "roll-back");
        await Assert.That(last.Fill("run:9080")).IsTrue();
        await Assert.That(last.Facts).Contains("That run has no stage after it.");
        await Assert.That(pipeline.PendingRequiredName).IsNull();
        pipeline.Cancel();
    }

    // ---- An answer that did not come ----

    [Test]
    public async Task A_rerun_or_an_approval_with_no_clear_answer_is_not_known_and_is_sent_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(Guid.Parse("5a3c1e00-0000-4000-8000-00000000a131"), fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var run = await RunAsync(fixtures, 9125);
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? System.Net.HttpStatusCode.ServiceUnavailable : null;

        var refreshed = 0;
        var rerun = RerunFailedJobs.Create(fixtures.Connection, run, () => refreshed++);
        var approve = ApproveDeployment.Create(fixtures.Connection, tab.Detail.Selected!.Snapshot!, null);

        var rerunError = await Assert.That(() => rerun.Send(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(rerunError!.Message).IsEqualTo(
            "It is not known whether the rerun of Deploy to Prod started: Azure DevOps answered with an error of its own (HTTP 503). It may have. Look at the run before sending it again.");
        await Assert.That(rerunError.ReadAgain).IsTrue();
        await Assert.That(refreshed).IsEqualTo(1);
        var approveError = await Assert.That(() => approve.Send(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(approveError!.Message).StartsWith("It is not known whether your answer was recorded: Azure DevOps answered");
        await Assert.That(approveError.ReadAgain).IsTrue();
        await Assert.That(fixtures.Capture.Sent.Count(r => r.Method == "PATCH")).IsEqualTo(2);
    }

    // ---- A guard only holds in the dialog ----

    [Test]
    public async Task A_request_with_a_guard_is_never_sent_without_its_dialog()
    {
        var pipeline = new ActionPipeline();
        var local = ActionRequest.Copy("the id", "1", "Copied 1", _ => Task.FromResult(true));

        await Assert.That(() => pipeline.RunAsync(local with { RequiredName = "Prod" })).Throws<ArgumentException>();
        await Assert.That(() => pipeline.RunAsync(local with { ConfirmsOnEnter = false })).Throws<ArgumentException>();
    }

    // ---- A branch the profile does not allow, started elsewhere ----

    [Test]
    [Arguments("refs/heads/feature/x", "The profile does not allow this branch for Prod.", null)]
    [Arguments("refs/heads/main", "The profile does not allow this branch for Prod.", null)]
    [Arguments("refs/pull/4821/merge", "The profile does not allow a pull request's code for Prod.", "The profile does not allow a pull request's code for Test.")]
    [Arguments("refs/tags/v2.8.0", null, "The profile does not allow this tag for Test.")]
    public async Task A_run_no_mode_would_queue_is_said_before_it_is_rerun_or_approved(string sourceBranch, string? prod, string? test)
    {
        // Prod takes versions, Test main and feature branches. The same thing runs in both, so nothing else is to be said.
        var profile = WithModes(new DeployMode("Release", "tag", Environments: ["Prod"]), new DeployMode("Trial", "branch", Environments: ["Test"], Branches: ["main", "feature/*"]));
        var now = Run(1, sourceBranch, 0, ("deploy_test", DeployStageState.Succeeded), ("deploy_prod", DeployStageState.Succeeded));
        var failed = Run(2, sourceBranch, 24, ("deploy_test", DeployStageState.Failed), ("deploy_prod", DeployStageState.NotRun));
        var list = new DeploymentList([now, failed], [], DeploymentList.CurrentVersion);

        var deploys = DeployGuards.RerunDeploys(
            failed, StagesRunAgain.OfFailed([Stage("deploy_test", 2, StageResult.Failed), Stage("deploy_prod", 3, StageResult.Skipped)]), DeploymentRules.StateOfAll(list, profile), list, profile);
        await Assert.That(deploys.Single(d => d.Environment == "Prod").NotAllowed).IsEqualTo(prod);
        await Assert.That(deploys.Single(d => d.Environment == "Test").NotAllowed).IsEqualTo(test);

        // An approval: only a warning, which asks for no name of its own.
        await Assert.That(GuardOf(_prod, profile, now, Run(3, sourceBranch, 48, ("deploy_prod", DeployStageState.Waiting)))).IsEqualTo(prod is null ? null : new ApprovalGuard(null, prod));
        await Assert.That(GuardOf(_test, profile, now, Run(3, sourceBranch, 48, ("deploy_test", DeployStageState.Waiting)))).IsEqualTo(test is null ? null : new ApprovalGuard(null, test));
    }

    [Test]
    public async Task The_profile_says_nothing_of_other_pipelines_and_a_redeploy_is_judged_by_its_source()
    {
        var profile = WithModes(new DeployMode("Release", "tag", Environments: ["Prod"]));
        var list = new DeploymentList(
            [Run(1, "refs/heads/feature/x", 0, ("deploy_prod", DeployStageState.Succeeded)), Run(2, "refs/tags/v2.8.0", 0, ("deploy_prod", DeployStageState.Succeeded))],
            [], DeploymentList.CurrentVersion);
        var run = Run(3, "refs/heads/feature/x", 24, ("deploy_prod", DeployStageState.Failed));
        string? Of(DeployRunSnapshot r, DeployTarget? target = null, ConnectionProfile? by = null) => DeployGuards.NotAllowed(r, target ?? _prod, list, by ?? profile);

        await Assert.That(Of(run)).IsEqualTo("The profile does not allow this branch for Prod.");
        // Another pipeline than the one the modes queue, an environment without a mode, a profile without Deploy.
        await Assert.That(Of(run with { DefinitionId = 12 })).IsNull();
        await Assert.That(Of(run, _test)).IsNull();
        await Assert.That(Of(run, by: _profile)).IsNull();
        // A redeploy runs on main always: what counts is the run whose build it puts back; one that is not held says nothing.
        DeployRunSnapshot Redeploy(string source) => Run(4, "refs/heads/main", 24, ("deploy_prod", DeployStageState.Failed)) with
        {
            DefinitionId = 13,
            Parameters = new Dictionary<string, string> { ["environment"] = "Prod", ["redeployOf"] = source },
        };
        await Assert.That(Of(Redeploy("1"))).IsEqualTo("The profile does not allow this branch for Prod.");
        await Assert.That(Of(Redeploy("2"))).IsNull();
        await Assert.That(Of(Redeploy("99"))).IsNull();
    }

    [Test]
    public async Task The_dialogs_show_that_the_profile_does_not_allow_the_branch_once()
    {
        const string line = "The profile does not allow this branch for Test.";
        using var fixtures = new DefaultFixtures();
        var run = await RunAsync(fixtures, 9125);
        var rerun = RerunFailedJobs.Create(fixtures.Connection, run, null, new RunDeploys.Read(
            [
                new RunDeploy("web · Test", "Test", false, "main (run 9128)", "main", RunDeployAge.NotOlder, NotAllowed: line),
                new RunDeploy("docs · Test", "Test", false, "main (run 9128)", "main", RunDeployAge.NotOlder, NotAllowed: line),
            ]));
        await Assert.That(rerun.Warning).IsEqualTo(line);
        await Assert.That(rerun.RequiredName).IsNull();

        using var test = fixtures.Services();
        using var tab = new ApprovalItemTab(_a130, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var approval = tab.Detail.Selected!.Snapshot! with { Newer = null, Guard = new ApprovalGuard(null, line) };
        var approve = ApproveDeployment.Create(fixtures.Connection, approval, null);
        await Assert.That(approve.Warning).IsEqualTo(line);
        await Assert.That(approve.RequiredName).IsNull();
    }

    // ---- Helpers ----

    private static ConnectionProfile WithModes(params DeployMode[] modes) =>
        _profile with { Deployments = _profile.Deployments! with { Deploy = new DeploySettings(11, modes, []) } };

    private static IReadOnlyList<RunDeploy> Deploys(DeployRunSnapshot run, IReadOnlyList<StageSnapshot> stages, params DeployRunSnapshot[] runs)
    {
        var list = new DeploymentList(runs, [], DeploymentList.CurrentVersion);
        return DeployGuards.RerunDeploys(run, StagesRunAgain.OfFailed(stages), DeploymentRules.StateOfAll(list, _profile), list, _profile);
    }

    private static ApprovalGuard? GuardOf(DeployTarget target, params DeployRunSnapshot[] runs) => GuardOf(target, _profile, runs);

    private static ApprovalGuard? GuardOf(DeployTarget target, ConnectionProfile profile, params DeployRunSnapshot[] runs)
    {
        var list = new DeploymentList(runs, [], DeploymentList.CurrentVersion);
        return DeployGuards.ApprovalGuardOf([DeploymentRules.StateOf(target, list, profile)], _approval, list, profile);
    }

    private static string WithDocs(string body)
    {
        if (!body.Contains("9131", StringComparison.Ordinal) || JsonNode.Parse(body) is not JsonObject { } root)
        {
            return body;
        }

        foreach (var run in root["value"] is JsonArray runs ? runs.OfType<JsonObject>() : [root])
        {
            if (run["definition"] is not null && run["id"] is JsonValue id && id.TryGetValue<int>(out var number) && number == 9131)
            {
                run["templateParameters"] = new JsonObject { ["includeDocs"] = "true" };
            }
        }

        return root.ToJsonString();
    }

    private static TargetDeployments State(DeployTarget target, params DeployRunSnapshot[] runs) =>
        DeploymentRules.StateOf(target, new DeploymentList(runs, [], DeploymentList.CurrentVersion), _profile);

    private static StageSnapshot Stage(string name, int order, StageResult result) => new(name, name, order, StageState.Completed, result, []);

    private static DeployRunSnapshot Run(int id, string branch, int hours, params (string Stage, DeployStageState State)[] stages) => new(
        id, 11, "shop Deploy", $"run {id}",
        stages.Any(s => s.State is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting) ? RunState.Running : RunState.Completed,
        branch, "0123456789abcdef0123456789abcdef01234567", _day.AddHours(hours), null, null, [], new Dictionary<string, string>(), "Robin Sample",
        Stages:
        [
            .. stages.Select(s => new DeployStageSnapshot(
                s.Stage, s.Stage, s.State, _day.AddHours(hours + 1),
                s.State is DeployStageState.Succeeded or DeployStageState.Failed ? _day.AddHours(hours + 2) : null,
                ApprovalId: s.State == DeployStageState.Waiting ? _approval : null)),
        ]);

    private static async Task<PipelineRunSnapshot> RunAsync(DefaultFixtures fixtures, int id) =>
        (await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None)).Runs.Single(r => r.Id == id);
}
