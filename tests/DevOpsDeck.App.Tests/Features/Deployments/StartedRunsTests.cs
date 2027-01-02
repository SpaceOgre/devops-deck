using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What the Deployments page shows before a runs list says it (<see cref="StartedRuns"/>, <see cref="DeploymentOverlay"/>):
/// a run the app sent from the answer on, a rollback's stage, other people's untagged runs, and that nothing shows twice.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class StartedRunsTests
{
    private const int Deploy = 51;

    private static readonly DateTimeOffset _now = new(2026, 12, 14, 22, 0, 0, TimeSpan.Zero);

    private static readonly string[] _three = ["Test", "Prod", "Demo"];

    [Test]
    public async Task A_run_sent_here_shows_queued_on_every_environment_before_any_read()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);

        started.AddRun(Run(9150), _three);

        var targets = Targets(List(), profile, started);
        foreach (var key in new[] { "orders-api/Test", "orders-api/Prod", "orders-api/Demo" })
        {
            var incoming = targets[key].Incoming.Single();
            await Assert.That(incoming.RunId).IsEqualTo(9150);
            await Assert.That(incoming.State).IsEqualTo(DeployStageState.Queued);
            await Assert.That(incoming.Label).IsEqualTo("v2.8.0");
        }

        await Assert.That(targets["web/Test"].Incoming.Count).IsEqualTo(0);
        // Not the docs target: the run did not ask for the docs site.
        await Assert.That(targets["orders-api docs/Test"].Incoming.Count).IsEqualTo(0);
    }

    [Test]
    public async Task The_read_takes_over_once_and_keeps_the_later_stages_queued_also_after_the_tag()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);

        foreach (var tags in new IReadOnlyList<string>[] { [], ["Test"] })
        {
            var read = List(Run(9150, RunState.Running, tags, Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued), Stage("deploy_demo", DeployStageState.Queued)));

            var targets = Targets(read, profile, started);

            await Assert.That(targets["orders-api/Test"].Incoming.Single().State).IsEqualTo(DeployStageState.Running);
            await Assert.That(targets["orders-api/Prod"].Incoming.Single().State).IsEqualTo(DeployStageState.Queued);
            await Assert.That(targets["orders-api/Demo"].Incoming.Single().State).IsEqualTo(DeployStageState.Queued);
        }

        await Assert.That(started.Sent.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(DeployStageState.Failed)]
    [Arguments(DeployStageState.Canceled)]
    public async Task A_finished_run_is_dropped_and_the_read_says_the_rest(DeployStageState state)
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);
        var read = List(Run(9150, RunState.Completed, ["Test"], Stage("deploy_test", state), Stage("deploy_prod", DeployStageState.NotRun)));

        var targets = Targets(read, profile, started);

        await Assert.That(started.Sent.Count).IsEqualTo(0);
        await Assert.That(targets["orders-api/Test"].Incoming.Count).IsEqualTo(0);
        await Assert.That(targets["orders-api/Test"].Failed!.State).IsEqualTo(state);
        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Two_sends_in_a_row_are_both_on_their_way_newest_first()
    {
        using var fixtures = new DefaultFixtures();
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);
        fixtures.Time.Advance(TimeSpan.FromSeconds(20));
        started.AddRun(Run(9151) with { QueuedAt = _now.AddSeconds(20) }, ["Test"]);

        var targets = Targets(List(), fixtures.Connection.Profile, started);

        await Assert.That(targets["orders-api/Test"].Incoming.Select(d => d.RunId)).IsEquivalentTo([9151, 9150], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(targets["orders-api/Prod"].Incoming.Single().RunId).IsEqualTo(9150);
    }

    [Test]
    public async Task A_rollback_shows_its_stage_queued_until_a_later_read_has_the_new_attempt()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        var old = Run(9100, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded)) with
        {
            SourceBranch = "refs/tags/v2.6.0",
            QueuedAt = _now.AddDays(-3),
        };
        var newest = Run(9119, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded)) with { QueuedAt = _now.AddDays(-1) };
        started.AddRetry(old, "deploy_prod", 1, ["Prod"]);

        // The list from before the send still says the old attempt succeeded.
        var before = Targets(List(old, newest), profile, started)["orders-api/Prod"];
        await Assert.That(before.Incoming.Single().RunId).IsEqualTo(9100);
        await Assert.That(before.Incoming.Single().State).IsEqualTo(DeployStageState.Queued);
        await Assert.That(before.Superseded.Count).IsEqualTo(0);
        await Assert.That(before.Current!.RunId).IsEqualTo(9119);

        // A run no list holds any more is shown from what was known.
        await Assert.That(Targets(List(newest), profile, started)["orders-api/Prod"].Incoming.Single().RunId).IsEqualTo(9100);

        await ReadStartedAndAppliedAsync(started);
        var running = old with { Status = RunState.Running, Stages = [Stage("deploy_prod", DeployStageState.Running) with { Attempt = 2 }] };
        var after = Targets(List(running, newest), profile, started)["orders-api/Prod"];
        await Assert.That(after.Incoming.Single().State).IsEqualTo(DeployStageState.Running);
        await Assert.That(started.Sent.Count).IsEqualTo(1);

        var done = old with { Stages = [Stage("deploy_prod", DeployStageState.Succeeded) with { Attempt = 2 }] };
        Targets(List(done, newest), profile, started);
        await Assert.That(started.Sent.Count).IsEqualTo(0);
    }

    [Test]
    public async Task What_may_follow_a_rerun_stage_may_go_there_until_it_has_begun_or_the_run_has_ended()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;

        // Build is no target. Prod had succeeded, was skipped, or had failed: each may be deployed after it.
        foreach (var was in new[] { DeployStageState.Succeeded, DeployStageState.NotRun, DeployStageState.Failed })
        {
            var started = Store(fixtures);
            var old = Run(9100, RunState.Completed, ["Prod"], Stage("build", DeployStageState.Succeeded), Stage("deploy_prod", was)) with
            {
                SourceBranch = "refs/tags/v2.6.0",
                QueuedAt = _now.AddDays(-3),
            };
            var newest = Run(9119, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded)) with { QueuedAt = _now.AddDays(-1) };
            started.AddRetry(old, "build", 1, ["Prod"], ["deploy_prod"]);

            async Task MayAsync(string when, DeployRunSnapshot? held)
            {
                var prod = Targets(held is null ? List(newest) : List(held, newest), profile, started)["orders-api/Prod"];
                await Assert.That((prod.Incoming.SingleOrDefault()?.RunId, prod.Incoming.SingleOrDefault()?.MayGoTo)).IsEqualTo(((int?)9100, "Prod")).Because($"{was}, {when}");
                await Assert.That(prod.Current?.RunId).IsEqualTo(9119).Because($"{was}, {when}: what runs there stays known");
            }

            DeployRunSnapshot Now(RunState state, DeployStageState build, DeployStageSnapshot prod) =>
                old with { Status = state, Stages = [Stage("build", build) with { Attempt = 2 }, prod] };

            await MayAsync("before a read", old);
            await MayAsync("in no list", null);
            await ReadStartedAndAppliedAsync(started);
            await MayAsync("read, not begun", old);
            await MayAsync("build running", Now(RunState.Running, DeployStageState.Running, Stage("deploy_prod", was)));
            await MayAsync("build done, Prod not shown", Now(RunState.Running, DeployStageState.Succeeded, Stage("deploy_prod", was)));
            await MayAsync("Prod queued", Now(RunState.Running, DeployStageState.Succeeded, Stage("deploy_prod", DeployStageState.Queued) with { Attempt = was == DeployStageState.NotRun ? 1 : 2 }));

            // It waits for its approval: there for certain.
            var waiting = Targets(List(Now(RunState.Running, DeployStageState.Succeeded, Stage("deploy_prod", DeployStageState.Waiting) with { Attempt = 2 }), newest), profile, started)["orders-api/Prod"];
            await Assert.That((waiting.Incoming.Single().State, waiting.Incoming.Single().MayGoTo)).IsEqualTo((DeployStageState.Waiting, (string?)null));

            // The run ended without it.
            var ended = Targets(List(Now(RunState.Completed, DeployStageState.Failed, Stage("deploy_prod", DeployStageState.NotRun)), newest), profile, started)["orders-api/Prod"];
            await Assert.That(ended.Incoming).IsEmpty();
            await Assert.That(started.Sent).IsEmpty();
        }
    }

    [Test]
    public async Task A_rerun_stage_that_is_sure_stays_so_beside_one_that_may_follow_to_the_same_environment()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var prod = profile.Targets.Single(t => t.Key == "orders-api/Prod");
        profile = profile with { Deployments = profile.Deployments! with { Targets = [.. profile.Targets, prod with { App = "orders-jobs", Stage = "deploy_jobs" }] } };
        var started = Store(fixtures);
        var old = Run(9100, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded), Stage("deploy_jobs", DeployStageState.Succeeded));
        started.AddRetry(old, "deploy_prod", 1, ["Prod"], ["deploy_jobs"]);

        var targets = Targets(List(old), profile, started);

        await Assert.That(targets["orders-api/Prod"].Incoming.Single().MayGoTo).IsNull();
        await Assert.That(targets["orders-jobs/Prod"].Incoming.Single().MayGoTo).IsEqualTo("Prod");
    }

    [Test]
    public async Task A_rollback_that_never_shows_stops_being_queued_after_twenty_minutes()
    {
        using var fixtures = new DefaultFixtures();
        var started = Store(fixtures);
        var old = Run(9100, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded));
        started.AddRetry(old, "deploy_prod", 1, ["Prod"]);
        fixtures.Time.Advance(StartedRuns.FastFor + TimeSpan.FromSeconds(1));
        await ReadStartedAndAppliedAsync(started);

        Targets(List(old), fixtures.Connection.Profile, started);

        await Assert.That(started.Sent.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Each_connection_keeps_its_own()
    {
        using var fixtures = new DefaultFixtures();
        using var other = new DefaultFixtures();
        Store(fixtures).AddRun(Run(9150), _three);

        await Assert.That(StartedRuns.For(fixtures.Connection).Sent.Count).IsEqualTo(1);
        await Assert.That(StartedRuns.For(other.Connection).Sent.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(51, "Release", "Test,Prod,Demo")]
    [Arguments(51, "Hotfix", "Prod,Demo")]
    [Arguments(51, "Docs", "Test")]
    [Arguments(51, "Nightly", null)]
    [Arguments(53, "Prod", "Prod")]
    [Arguments(53, "Nowhere", null)]
    [Arguments(54, null, "Test,Prod")]
    [Arguments(50, "Release", null)]
    public async Task Another_runs_environments_are_told_from_its_parameters(int pipeline, string? environment, string? expected)
    {
        using var fixtures = new DefaultFixtures();
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (environment is not null)
        {
            parameters["environment"] = environment;
        }

        // The docs mode's own parameters (no API, no web) go with its environment.
        if (environment == "Docs")
        {
            parameters["deployApi"] = "false";
            parameters["deployWeb"] = "false";
        }

        var run = Run(9200) with { DefinitionId = pipeline, Parameters = parameters };

        var told = DeploymentOverlay.EnvironmentsOf(run, fixtures.Connection.Profile);

        await Assert.That(told is null ? null : string.Join(",", told)).IsEqualTo(expected);
    }

    [Test]
    public async Task Another_persons_untagged_run_shows_queued_and_stays_when_its_first_stage_tags_it()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        var untagged = Run(9200, RunState.Queued, []);

        await Assert.That(Targets(List(untagged), profile, started)["orders-api/Prod"].Incoming.Single().State).IsEqualTo(DeployStageState.Queued);

        var tagged = Run(9200, RunState.Running, ["Test"], Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued));
        var targets = Targets(List(tagged), profile, started);
        await Assert.That(targets["orders-api/Test"].Incoming.Single().State).IsEqualTo(DeployStageState.Running);
        await Assert.That(targets["orders-api/Prod"].Incoming.Single().State).IsEqualTo(DeployStageState.Queued);

        var done = tagged with { Status = RunState.Completed, Stages = [Stage("deploy_test", DeployStageState.Succeeded), Stage("deploy_prod", DeployStageState.NotRun)] };
        await Assert.That(Targets(List(done), profile, started)["orders-api/Prod"].Incoming.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_skipped_stage_and_a_stage_the_timeline_does_not_list_show_nothing()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        started.AddRun(Run(9201), _three);

        // Test failed, so Prod is skipped; the run's YAML has no Demo stage.
        var read = Run(9201, RunState.Running, ["Test"], Stage("deploy_test", DeployStageState.Failed), Stage("deploy_prod", DeployStageState.NotRun));
        var targets = Targets(List(read), profile, started);

        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);
        await Assert.That(targets["orders-api/Demo"].Incoming.Count).IsEqualTo(0);
    }

    [Test]
    public async Task An_untagged_run_that_does_not_say_where_it_goes_shows_only_what_it_has_reached()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        var ci = Run(9300, RunState.Running, [], Stage("deploy_test", DeployStageState.Queued), Stage("deploy_prod", DeployStageState.Queued)) with
        {
            Parameters = new Dictionary<string, string>(),
            SourceBranch = "refs/heads/main",
        };

        var targets = Targets(List(ci), profile, started);
        await Assert.That(targets["orders-api/Test"].Incoming.Count).IsEqualTo(0);
        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);

        var reached = ci with { Stages = [Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued)] };
        targets = Targets(List(reached), profile, started);
        await Assert.That(targets["orders-api/Test"].Incoming.Single().RunId).IsEqualTo(9300);
        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);

        var unreadable = ci with { Stages = null, TimelineError = "no" };
        await Assert.That(Targets(List(unreadable), profile, started)["orders-api/Prod"].UnknownRuns.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_pull_request_run_counts_where_it_deployed_and_never_where_it_may_still_go(bool tagged)
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        IReadOnlyList<string> tags = tagged ? ["Test"] : [];
        var validation = Run(9301, RunState.Running, tags, Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued)) with { SourceBranch = "refs/pull/17/merge" };

        var targets = Targets(List(validation), profile, started);
        await Assert.That(targets["orders-api/Test"].Incoming.Single().RunId).IsEqualTo(9301);
        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);

        // It deployed Test and finished: that is what Test runs now.
        var done = validation with { Status = RunState.Completed, Stages = [Stage("deploy_test", DeployStageState.Succeeded), Stage("deploy_prod", DeployStageState.NotRun)] };
        await Assert.That(Targets(List(done), profile, started)["orders-api/Test"].Current!.RunId).IsEqualTo(9301);

        await Assert.That(DeploymentOverlay.EnvironmentsOf(validation, profile)).IsNull();
        await Assert.That(DeploymentOverlay.EnvironmentsOf(validation with { DefinitionId = 54 }, profile)).IsNull();
    }

    [Test]
    public async Task A_pull_request_run_of_a_pipeline_without_stages_deployed_nothing()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        profile = profile with
        {
            Deployments = profile.Deployments! with { Targets = [.. profile.Targets.Select(t => t.Key == "orders-api/Prod" ? t with { Stage = "__default" } : t)] },
        };
        var deployed = Run(9119, RunState.Completed, [], Stage("__default", DeployStageState.Succeeded)) with { QueuedAt = _now.AddDays(-1) };
        var validation = Run(9303, RunState.Completed, [], Stage("__default", DeployStageState.Succeeded)) with { SourceBranch = "refs/pull/17/merge" };

        var prod = Targets(List(validation, deployed), profile, Store(fixtures))["orders-api/Prod"];

        await Assert.That(prod.Current!.RunId).IsEqualTo(9119);
        await Assert.That(prod.History.Select(d => d.RunId)).IsEquivalentTo([9119]);
        await Assert.That(DeploymentActionRules.Sources(prod).Select(s => s.RunId)).IsEquivalentTo([9119]);
        await Assert.That(DeploymentActionRules.RollbackRuns(prod)).IsEmpty();

        // Nor does one that failed, runs or could not be read say anything about it.
        foreach (var other in new[]
        {
            validation with { Stages = [Stage("__default", DeployStageState.Failed)] },
            validation with { Status = RunState.Running, Stages = [Stage("__default", DeployStageState.Running)] },
            validation with { Stages = null, TimelineError = "no" },
        })
        {
            prod = Targets(List(other, deployed), profile, Store(fixtures))["orders-api/Prod"];
            await Assert.That(prod.Deployments.Select(d => d.RunId)).IsEquivalentTo([9119]);
            await Assert.That(prod.UnknownRuns).IsEmpty();
        }
    }

    [Test]
    public async Task A_pull_request_run_cancelled_before_its_deploy_stage_started_did_nothing_there()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var stage = Stage("deploy_prod", DeployStageState.Canceled);
        var validation = Run(9304, RunState.Completed, [], stage) with { SourceBranch = "refs/pull/17/merge" };
        TargetDeployments Prod(DeployRunSnapshot run) => Targets(List(run), profile, Store(fixtures))["orders-api/Prod"];

        await Assert.That(Prod(validation).IsEmpty).IsTrue();
        await Assert.That(Prod(validation).Failed).IsNull();

        // One that had started, and any other run, was cancelled there.
        await Assert.That(Prod(validation with { Stages = [stage with { StartedAt = _now }] }).Failed!.RunId).IsEqualTo(9304);
        await Assert.That(Prod(validation with { SourceBranch = "refs/tags/v2.8.0" }).Failed!.RunId).IsEqualTo(9304);
    }

    [Test]
    public async Task A_pull_request_run_shows_no_queued_stage_on_a_target_without_a_run_tag()
    {
        using var fixtures = new DefaultFixtures();
        var validation = Run(9302, RunState.Running, [], Stage("deploy_test", DeployStageState.Queued)) with { DefinitionId = 50, SourceBranch = "refs/pull/17/merge" };

        await Assert.That(Targets(List(validation), fixtures.Connection.Profile, Store(fixtures))["web/Test"].Incoming.Count).IsEqualTo(0);
        await Assert.That(Targets(List(validation with { SourceBranch = "refs/heads/main" }), fixtures.Connection.Profile, Store(fixtures))["web/Test"].Incoming.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments("refs/heads/main", "Test,Prod")]
    [Arguments("refs/tags/v1.2.0", "Test,Prod")]
    // The fixture's mode Trial allows feature/*, but for the pipeline the modes queue, not for this one.
    [Arguments("refs/heads/feature/trial", null)]
    [Arguments("refs/heads/Feature/trial", null)]
    [Arguments("refs/heads/hotfix/trial", null)]
    [Arguments("refs/heads/maintenance", null)]
    public async Task An_apps_own_pipeline_tells_its_environments_only_at_a_ref_it_deploys_from(string branch, string? expected)
    {
        using var fixtures = new DefaultFixtures();
        var run = Run(9200) with { DefinitionId = 54, SourceBranch = branch, Parameters = new Dictionary<string, string>() };

        var told = DeploymentOverlay.EnvironmentsOf(run, fixtures.Connection.Profile);

        await Assert.That(told is null ? null : string.Join(",", told)).IsEqualTo(expected);
    }

    [Test]
    public async Task A_run_from_a_branch_shows_where_the_mode_that_allows_it_goes()
    {
        using var fixtures = new DefaultFixtures();
        var parameters = new Dictionary<string, string> { ["environment"] = "Trial", ["deployApi"] = "true", ["deployWeb"] = "true", ["includeDocs"] = "false" };
        IReadOnlyList<string>? Told(string branch) => DeploymentOverlay.EnvironmentsOf(
            Run(9200) with { SourceBranch = branch, Parameters = parameters }, fixtures.Connection.Profile);

        await Assert.That(Told("refs/heads/feature/trial")!).IsEquivalentTo(["Test"]);
        // Not from a branch no mode allows, nor at a version, which Trial does not offer.
        await Assert.That(Told("refs/heads/hotfix/trial")).IsNull();
        await Assert.That(Told("refs/tags/v2.8.0")).IsNull();
    }

    [Test]
    public async Task When_several_modes_fit_only_what_none_of_them_deploys_is_hidden_and_the_tag_changes_nothing()
    {
        using var fixtures = new DefaultFixtures();
        var started = Store(fixtures);
        var release = new Dictionary<string, string> { ["environment"] = "Release" };
        var profile = WithModes(
            fixtures.Connection.Profile,
            new DeployMode("To test", "tag", release, ["Test"]),
            new DeployMode("To production", "tag", release, ["Prod"]));

        foreach (var tags in new IReadOnlyList<string>[] { [], ["Test"] })
        {
            var run = Run(9200, RunState.Running, tags, Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued), Stage("deploy_demo", DeployStageState.Queued));

            var targets = Targets(List(run), profile, started);

            await Assert.That(targets["orders-api/Test"].Incoming.Single().State).IsEqualTo(DeployStageState.Running);
            var prod = targets["orders-api/Prod"].Incoming.Single();
            await Assert.That(prod.State).IsEqualTo(DeployStageState.Queued);
            await Assert.That(targets["orders-api/Demo"].Incoming.Count).IsEqualTo(0);

            // Only one of the two modes names Prod, so it is not said to go there; Test it has reached.
            await Assert.That(prod.MayGoTo).IsEqualTo("Prod");
            await Assert.That(targets["orders-api/Test"].Incoming.Single().MayGoTo).IsNull();
            await Assert.That(DeploymentPresenter.IncomingBadge(targets["orders-api/Prod"])).IsEqualTo("↑ v2.8.0 may go to Prod");
            await Assert.That(DeploymentPresenter.DeploymentNote(prod)).StartsWith("may go to Prod · queued ");
            await Assert.That(ReleaseAttempts.Of(targets.Values, profile).Single(d => d.Environment == "Prod").State).IsEqualTo(DeployAttemptState.MayCome);

            // Nor does it make approving another run there pointless.
            var waiting = Run(9190, RunState.Running, ["Test"], Stage("deploy_prod", DeployStageState.Waiting)) with { QueuedAt = _now.AddHours(-1) };
            var beside = Targets(List(run, waiting), profile, started);
            await Assert.That(beside["orders-api/Prod"].Superseded).IsEmpty();

            // Nor does it stand before that run, though it was queued later: not on the row, nor for a work item.
            await Assert.That(beside["orders-api/Prod"].Incoming.Select(d => d.RunId)).IsEquivalentTo([9190, 9200], CollectionOrdering.Matching);
            await Assert.That(DeploymentPresenter.IncomingBadge(beside["orders-api/Prod"])).IsEqualTo("↑ v2.8.0 waiting +1");
            await Assert.That(DeploymentPresenter.IncomingTone(beside["orders-api/Prod"])).IsEqualTo(BadgeTone.Waiting);
            var onProd = WorkItemEnvironmentsRule.Runs(profile, [.. beside.Values], null).Single(r => r.Environment == "Prod");
            await Assert.That(onProd.InFlight.Select(d => d.Deployment.RunId)).IsEquivalentTo([9190, 9200], CollectionOrdering.Matching);

            // A version that runs there still reads deployed, with the run that deployed it.
            var deployed = Run(9180, RunState.Completed, ["Test"], Stage("deploy_prod", DeployStageState.Succeeded)) with { QueuedAt = _now.AddHours(-2) };
            var known = ReleaseAttempts.Of(Targets(List(run, deployed), profile, started).Values, profile);
            var version = new VersionNumber(2, 8, 0);
            await Assert.That(known.Count(d => d.Environment == "Prod")).IsEqualTo(2);
            await Assert.That(LineReleases.Cell(version, "Prod", ReleaseAttempts.Attempts(known))).IsEqualTo(ReleaseCellState.Succeeded);
            await Assert.That(ReleaseAttempts.Latest(known, version, "Prod")!.Deployment.RunId).IsEqualTo(9180);
        }

        // What every fitting mode names is sure, however many fit.
        var both = WithModes(
            profile,
            new DeployMode("To test", "tag", release, ["Test"]),
            new DeployMode("Everywhere", "tag", release));
        await Assert.That(DeploymentOverlay.MayGoTo(Run(9200), both)).DoesNotContain("Test");
        await Assert.That(DeploymentOverlay.MayGoTo(Run(9200), both)).Contains("Prod");
        await Assert.That(DeploymentOverlay.MayGoTo(Run(9200), fixtures.Connection.Profile)).IsEmpty();

        // A mode that sets nothing may be the one it was queued in, but alone it tells nothing.
        var anything = new DeployMode("Anything", "tag", null, ["Demo"]);
        var unread = Run(9200);
        var modes = profile.Deployments!.Deploy!.Modes!;
        await Assert.That(string.Join(",", DeploymentOverlay.EnvironmentsOf(unread, WithModes(profile, [.. modes, anything]))!)).IsEqualTo("Test,Prod,Demo");
        await Assert.That(DeploymentOverlay.EnvironmentsOf(unread, WithModes(profile, anything))).IsNull();
    }

    [Test]
    public async Task An_applied_profile_decides_at_once_where_another_persons_run_goes()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);
        var run = Run(9200, RunState.Queued, []);
        await Assert.That(Targets(List(run), profile, started)["orders-api/Prod"].Incoming.Count).IsEqualTo(2);

        var applied = WithModes(profile, new DeployMode("Release", "tag", new Dictionary<string, string> { ["environment"] = "Release" }, ["Test"]));
        var targets = Targets(List(run), applied, started);

        // The other person's run follows the new profile; the one sent here stays where it was sent.
        await Assert.That(targets["orders-api/Test"].Incoming.Count).IsEqualTo(2);
        await Assert.That(targets["orders-api/Prod"].Incoming.Single().RunId).IsEqualTo(9150);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_timeline_that_failed_for_a_running_run_keeps_its_error_and_is_never_queued(bool sentHere)
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        if (sentHere)
        {
            started.AddRun(Run(9150), _three);
        }

        var unread = Run(9150, RunState.Running, []) with { Stages = null, TimelineError = "Azure DevOps did not answer." };
        var test = Targets(List(unread), profile, started)["orders-api/Test"];
        await Assert.That(test.Incoming.Count).IsEqualTo(0);
        await Assert.That(test.UnknownRuns.Single().Error).IsEqualTo("Azure DevOps did not answer.");

        // One that has not started has done nothing yet: queued, whatever its timeline says.
        var queued = Targets(List(unread with { Status = RunState.Queued }), profile, started)["orders-api/Test"];
        await Assert.That(queued.Incoming.Single().State).IsEqualTo(DeployStageState.Queued);
        await Assert.That(queued.UnknownRuns.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_send_to_one_environment_shows_nowhere_else_while_the_others_are_pending()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var started = Store(fixtures);
        started.AddRun(Run(9150), ["Test"]);
        var current = Run(9100, RunState.Completed, ["Prod"], Stage("deploy_prod", DeployStageState.Succeeded)) with
        {
            SourceBranch = "refs/tags/v2.9.0",
            QueuedAt = _now.AddDays(-1),
        };
        var read = Run(9150, RunState.Running, [], Stage("deploy_test", DeployStageState.Running), Stage("deploy_prod", DeployStageState.Queued), Stage("deploy_demo", DeployStageState.Queued));

        var targets = Targets(List(read, current), profile, started);

        await Assert.That(targets["orders-api/Test"].Incoming.Single().RunId).IsEqualTo(9150);
        await Assert.That(targets["orders-api/Prod"].Incoming.Count).IsEqualTo(0);
        await Assert.That(targets["orders-api/Demo"].Incoming.Count).IsEqualTo(0);
    }

    [Test]
    public async Task What_was_sent_stands_where_the_read_leaves_a_parameter_out()
    {
        using var fixtures = new DefaultFixtures();
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);
        var read = Run(9150, RunState.Running, [], Stage("deploy_test", DeployStageState.Running)) with
        {
            Parameters = new Dictionary<string, string> { ["environment"] = "Release" },
        };

        var shown = DeploymentOverlay.Apply(List(read), fixtures.Connection.Profile, started).Runs.Single();

        await Assert.That(shown.Parameters["deployApi"]).IsEqualTo("true");
        await Assert.That(Targets(List(read), fixtures.Connection.Profile, started)["orders-api/Test"].Incoming.Count).IsEqualTo(1);
    }

    [Test]
    public async Task An_applied_profile_and_cleared_data_keep_what_was_sent_and_answered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var before = test.Services.Connection.Primary!;
        StartedRuns.For(before).AddRun(Run(9150), _three);

        test.Services.Connection.ApplyProfile(before.Profile, null);
        await test.Services.Connection.ClearCachedDataAsync();

        var after = test.Services.Connection.Primary!;
        await Assert.That(ReferenceEquals(before, after)).IsFalse();
        await Assert.That(StartedRuns.For(after).Sent.Count).IsEqualTo(1);
        await Assert.That(AnsweredApprovals.For(after)).IsSameReferenceAs(AnsweredApprovals.For(before));
    }

    [Test]
    public async Task A_refused_read_of_the_unfinished_runs_keeps_those_found_before()
    {
        using var fixtures = new DefaultFixtures();
        var first = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var untagged = Run(9150, RunState.Queued, []) with { Stages = null };
        fixtures.Capture.Status = (_, uri) => uri.Contains("statusFilter=notStarted", StringComparison.Ordinal) ? System.Net.HttpStatusCode.BadRequest : null;

        await LoadDeployments.RunAsync(fixtures.Connection, first with { Runs = [.. first.Runs, untagged] }, CancellationToken.None);

        // Read by id, so one that has finished since is seen as finished.
        await Assert.That(fixtures.Requests.Any(r => r.Contains("buildIds=", StringComparison.Ordinal) && r.Contains("9150", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task The_loader_reads_a_sent_run_by_id_and_drops_it_when_azure_devops_has_none()
    {
        using var fixtures = new DefaultFixtures();
        var started = Store(fixtures);
        started.AddRun(Run(9150), _three);

        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, started, CancellationToken.None);

        await Assert.That(list.Runs.Count(r => r.Id == 9150)).IsEqualTo(1);
        await Assert.That(fixtures.Requests.Count(r => r.Contains("/_apis/build/builds/9150?", StringComparison.Ordinal))).IsEqualTo(1);

        fixtures.Capture.Status = (_, uri) => uri.Contains("/_apis/build/builds/9150?", StringComparison.Ordinal) ? System.Net.HttpStatusCode.NotFound : null;
        await LoadDeployments.RunAsync(fixtures.Connection, list, started, CancellationToken.None);
        await Assert.That(started.Sent.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_deploy_shows_on_the_page_before_the_next_read_and_once_after_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var lists = page.Targets.Lists!;
        var form = await DeploymentActionsTests.StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await DeploymentActionsTests.CheckAsync(form);
        // The targets are read just before a send to production; the reads after it are held.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posts = fixtures.Capture.Sent.Count(r => r.Method == "POST");
        fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) || fixtures.Capture.Sent.Count(r => r.Method == "POST") == posts)
            {
                return Task.CompletedTask;
            }

            held.TrySetResult();
            return release.Task;
        };

        test.Services.Actions.Confirm();
        await test.Services.Actions.LastRun;

        // No list was answered since the send: the answer alone put it there.
        foreach (var key in new[] { "orders-api/Test", "orders-api/Prod", "orders-api/Demo" })
        {
            await Assert.That(lists.Target(key)!.Incoming.Count(d => d.RunId == 9150)).IsEqualTo(1);
        }

        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api/Test");
        await Assert.That(test.Services.Actions.LastResult!.FollowUp!.Label).IsEqualTo("Open run 9150 beside");

        await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var parks = lists.Source.ParkedAsync(0);
        release.SetResult();
        var next = await parks;
        foreach (var key in new[] { "orders-api/Test", "orders-api/Prod", "orders-api/Demo" })
        {
            await Assert.That(lists.Target(key)!.Incoming.Count(d => d.RunId == 9150)).IsEqualTo(1);
        }

        // The one still waiting for approval at Test is told what was queued, not that it is at an earlier stage.
        await Assert.That(page.Targets.Detail.SupersededLines).Contains(
            "Another run of v2.8.0 (run 9150) is queued for orders-api · Test: approving this one deploys the same version.");

        // While it is unfinished and the page is shown, the list is read every 15 seconds.
        await Assert.That(next.Wait).IsEqualTo(StartedRuns.FastInterval);
    }

    private static StartedRuns Store(DefaultFixtures fixtures)
    {
        var started = StartedRuns.For(fixtures.Connection);
        started.Time = fixtures.Time;
        return started;
    }

    private static ConnectionProfile WithModes(ConnectionProfile profile, params DeployMode[] modes) =>
        profile with { Deployments = profile.Deployments! with { Deploy = profile.Deployments.Deploy! with { Modes = modes } } };

    // A read that started after the sends so far, and was applied.
    private static async Task ReadStartedAndAppliedAsync(StartedRuns started)
    {
        await started.Marks.Wrap(_ => Task.FromResult(0))(CancellationToken.None);
        started.Marks.OnApplied();
    }

    private static Dictionary<string, TargetDeployments> Targets(DeploymentList read, ConnectionProfile profile, StartedRuns started) =>
        DeploymentRules.StateOfAll(DeploymentOverlay.Apply(read, profile, started), profile).ToDictionary(t => t.Key);

    private static DeploymentList List(params DeployRunSnapshot[] runs) => new(runs, [], DeploymentList.CurrentVersion);

    private static DeployRunSnapshot Run(int id, RunState status = RunState.Queued, IReadOnlyList<string>? tags = null, params DeployStageSnapshot[] stages) =>
        new(
            id,
            Deploy,
            "orders-api Deploy",
            "20261214.4",
            status,
            "refs/tags/v2.8.0",
            null,
            _now,
            null,
            null,
            tags ?? [],
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["environment"] = "Release",
                ["deployApi"] = "true",
                ["deployWeb"] = "true",
                ["includeDocs"] = "false",
            },
            "Alex Example",
            Stages: stages.Length == 0 ? [] : stages);

    private static DeployStageSnapshot Stage(string identifier, DeployStageState state) => new(identifier, identifier, state, null, null);
}
