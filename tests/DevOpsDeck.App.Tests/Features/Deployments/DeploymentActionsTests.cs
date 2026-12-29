using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// Deploy, Redeploy and Roll back on the default fixture's targets: when each applies (every reason), the
/// exact bodies, the dry-run gate (no send without a passing dry run of the same body; a change after it disables Confirm
/// again), a refused dry run, Deploy with no part ticked, the production rules (Enter, the name to type; Redeploy's older
/// source is any but the newest), the shared-stage refusal, and what a send reports and refreshes.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeploymentActionsTests
{
    private const string Runs51 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/51/runs?api-version=7.1";
    private const string Runs53 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/53/runs?api-version=7.1";

    [Test]
    public async Task Each_action_says_why_it_does_not_apply()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var profile = fixtures.Connection.Profile;
        TargetDeployments Target(string key) => page.Targets.Lists!.Target(key)!;

        // Deploy: the deploy pipeline is not one of web's, no mode deploys there, or there is no deploy section.
        await Assert.That(DeployToTarget.Check(Target("orders-api/Test"), profile).CanRun).IsTrue();
        await Assert.That(DeployToTarget.Check(Target("orders-api docs/Test"), profile).CanRun).IsTrue();
        await Assert.That(DeployToTarget.Check(Target("web/Prod"), profile).Reason)
            .IsEqualTo("The profile's deploy pipeline (51) is not one of web · Prod's pipelines (50), so Deploy does not deploy it.");
        var hotfixOnly = profile with { Deployments = profile.Deployments! with { Deploy = profile.Deployments.Deploy! with { Modes = [profile.Deployments.Deploy.Modes![1]] } } };
        await Assert.That(DeployToTarget.Check(Target("orders-api/Test"), hotfixOnly).Reason).IsEqualTo("No deploy mode of the profile deploys to Test.");
        var noDeploy = profile with { Deployments = profile.Deployments! with { Deploy = null, Redeploy = null } };
        await Assert.That(DeployToTarget.Check(Target("orders-api/Test"), noDeploy).Reason)
            .IsEqualTo("The profile has no deployments.deploy section, so the app does not know what to queue.");

        // Redeploy: no section, not its pipeline, nothing in the history.
        await Assert.That(RedeployTarget.Check(Target("orders-api/Prod"), profile).CanRun).IsTrue();
        await Assert.That(RedeployTarget.Check(Target("orders-api/Prod"), noDeploy).Reason)
            .IsEqualTo("The profile has no deployments.redeploy section, so the app does not know what to queue.");
        await Assert.That(RedeployTarget.Check(Target("orders-api docs/Test"), profile).Reason)
            .IsEqualTo("The profile's redeploy pipeline (53) is not one of orders-api docs · Test's pipelines (51), so Redeploy does not deploy it.");
        var empty = Target("orders-api/Demo") with { History = [], Now = new NoSuccessRead() };
        await Assert.That(RedeployTarget.Check(empty, profile).Reason)
            .IsEqualTo("No deployment to orders-api · Demo in the runs read succeeded, so there is none to deploy again.");

        // Roll back: the shared stage, the profile's rollback: false, nothing earlier.
        await Assert.That(RollBackTarget.Check(Target("orders-api/Test")).Reason)
            .IsEqualTo("orders-api · Test shares its stage deploy_test with orders-api docs · Test: a rollback would take them back too, and the profile does not allow it (rollback: true on the target would).");
        await Assert.That(RollBackTarget.Check(Target("orders-api docs/Test")).Reason).IsEqualTo("The profile says rollback: false for orders-api docs · Test.");
        await Assert.That(RollBackTarget.Check(Target("web/Demo")).Reason).IsEqualTo("No earlier successful deployment of web · Demo to go back to in the runs read.");
        await Assert.That(RollBackTarget.Check(Target("orders-api/Prod")).CanRun).IsTrue();

        // The pane says why each is off, and the buttons are off.
        await Assert.That(page.StartAction("select-target:web/Demo")).IsTrue();
        await Assert.That(page.Targets.Detail.DeployAction.CanRun).IsFalse();
        await Assert.That(page.Targets.Detail.DeployReasons.Count).IsEqualTo(3);
        await Assert.That(page.StartAction("deploy")).IsFalse();
    }

    [Test]
    public async Task Deploy_sends_the_mode_the_version_and_the_parts_only_after_a_dry_run_of_the_same_body()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Version.Options.Select(o => o.Label).Take(4)).IsEquivalentTo(["v2.8.0", "v2.7.2", "v2.7.1", "v2.7.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(form.Version.Options[2].Note).IsEqualTo("now on Test, Prod");
        await Assert.That(form.Mode.Selected!.Label).IsEqualTo("Release");
        await Assert.That(form.Environments.Select(e => e.Environment)).IsEquivalentTo(["Test", "Prod", "Demo"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        const string body = """{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Release","deployApi":"true","deployWeb":"true","includeDocs":"false"}}""";
        await Assert.That(pipeline.PendingDetails!).StartsWith($"POST {Runs51}\n{body}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api · v2.8.0 · Test, Prod, Demo");
        // What the mode sends beyond the parts and the pipeline's defaults is said in words.
        await Assert.That(form.Facts.Single(f => f.StartsWith("Parameters sent: ", StringComparison.Ordinal))).Contains("environment = Release");

        await Assert.That(form.Facts.Single(f => f.StartsWith("Approvals: ", StringComparison.Ordinal))).StartsWith("Approvals: Test and Prod ask for one now");

        // No dry run yet: the button is off, and nothing can be sent round it.
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Check (dry run) first: Deploy enables once Azure DevOps accepts exactly these choices.");
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures).Count).IsEqualTo(0);

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        await Assert.That(Sent(fixtures).Single().Body).IsEqualTo("{\"previewRun\":true," + body[1..]);

        // A change after the dry run: Confirm is off again until the new body passes.
        form.Parts.Single(p => p.Part.Parameter == "deployWeb").IsOn = false;
        await Assert.That(form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("The choices changed since the dry run: check again before Deploy enables.");
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();

        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        var sent = body.Replace("\"deployWeb\":\"true\"", "\"deployWeb\":\"false\"", StringComparison.Ordinal);
        await Assert.That(Sent(fixtures).Select(b => (b.Method, b.Uri, b.Body))).IsEquivalentTo(
            [("POST", Runs51, "{\"previewRun\":true," + body[1..]), ("POST", Runs51, "{\"previewRun\":true," + sent[1..]), ("POST", Runs51, sent)],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Started orders-api Deploy run 20261214.4 (run 9150): v2.8.0 to Test, Prod, Demo.");
        await Assert.That(pipeline.LastResult.FollowUp!.Label).IsEqualTo("Open run 9150 beside");
    }

    [Test]
    [Arguments("Release", "Release", "Parameters sent: 1 with the profile's default value")]
    [Arguments("Release", "release", "Parameters sent: environment = Release")]
    public async Task Parameters_equal_to_the_profiles_defaults_are_counted_and_the_comparison_is_exact(string sent, string standard, string expected)
    {
        using var fixtures = new DefaultFixtures(profile: p => p with
        {
            Deployments = p.Deployments! with
            {
                ParameterDefaults = new Dictionary<string, string>(p.Deployments.ParameterDefaults!) { ["environment"] = standard },
                PipelineParameterDefaults = null,
            },
        });
        using var test = fixtures.Services();
        // The fixtures' own connection, which has the changed profile; the saved one has the manifest's.
        using var page = new DeploymentsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");

        await Assert.That(form.Mode.Selected!.Label).IsEqualTo(sent);
        await Assert.That(form.Facts.Single(f => f.StartsWith("Parameters sent: ", StringComparison.Ordinal))).IsEqualTo(expected);
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
    }

    [Test]
    public async Task A_refused_dry_run_sends_nothing_else_and_says_why()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<DeployForm>(test, page, "orders-api/Prod", "deploy");
        await Assert.That(form.Fill("mode:Hotfix")).IsTrue();
        await Assert.That(form.Fill("version:v2.7.2")).IsTrue();
        await Assert.That(form.Fill("part:includeDocs=on")).IsTrue();
        await Assert.That(form.Environments.Select(e => e.Environment)).IsEquivalentTo(["Prod", "Demo"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Refused);
        await Assert.That(form.CheckMessage!).Contains("The 'includeDocs' parameter value 'True' is not a valid value.");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(Sent(fixtures).Count).IsEqualTo(1);

        // Unticked again, the dry run passes.
        form.Parts.Single(p => p.Part.Parameter == "includeDocs").IsOn = false;
        await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Cancel();
        await pipeline.LastRun;
        await Assert.That(Sent(fixtures).Count(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    public async Task On_production_enter_never_confirms_and_an_older_version_needs_the_name_typed_exactly()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        // The Release mode deploys Prod too: Enter never confirms. v2.8.0 is newer: no name.
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsNull();
        await Assert.That(pipeline.PendingIsDestructive).IsFalse();

        // v2.7.0 is older than what Prod (and Test) run: the danger style, a warning, and Prod typed exactly.
        await Assert.That(form.Fill("version:v2.7.0")).IsTrue();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(pipeline.PendingWarning!).Contains("v2.7.0 is older than what Prod runs now (v2.7.1): this takes Prod back.");
        await Assert.That(pipeline.PendingWarning!).Contains("v2.7.0 is not the newest patch of 2.7: v2.7.2 is.");
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        await Assert.That(pipeline.TypedNameLabel).IsEqualTo("Type Prod to confirm");
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Type the environment's name, Prod, exactly to enable Deploy.");
        foreach (var wrong in new[] { "prod", "PROD", "Pro", "Prod!", "P rod" })
        {
            pipeline.TypedName = wrong;
            await Assert.That(pipeline.CanConfirm).IsFalse();
        }

        pipeline.TypedName = "  Prod ";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Cancel();
        await pipeline.LastRun;

        // The rule itself: ordinal, ends trimmed.
        await Assert.That(ActionPipeline.IsTypedName("Prod", "Prod")).IsTrue();
        await Assert.That(ActionPipeline.IsTypedName("\tProd\n", "Prod")).IsTrue();
        await Assert.That(ActionPipeline.IsTypedName("prod", "Prod")).IsFalse();
        await Assert.That(ActionPipeline.IsTypedName(null, "Prod")).IsFalse();
    }

    [Test]
    public async Task A_docs_target_ticks_its_part_and_a_mode_parameter_wins_over_a_part_of_the_same_name()
    {
        var modes = new DeployMode("Docs", "refs/heads/main", new Dictionary<string, string> { ["environment"] = "Docs", ["includeDocs"] = "true" }, ["Test"]);
        var parts = new[] { new DeployPart("deployApi", "API"), new DeployPart("includeDocs", "Docs site", false) };
        var docs = new DeployTarget("orders-api docs", "Test", [51], "deploy_test", "Test", When: [new Dictionary<string, string> { ["includeDocs"] = "true" }]);

        await Assert.That(DeploymentActionRules.PartDefault(parts[1], docs)).IsTrue();
        await Assert.That(DeploymentActionRules.PartDefault(parts[1], null)).IsFalse();
        await Assert.That(DeploymentActionRules.PartDefault(parts[0], docs)).IsTrue();

        var run = DeploymentActionRules.DeployRun(modes, null, [(parts[0], false), (parts[1], false)]);
        await Assert.That(run.RefName).IsEqualTo("refs/heads/main");
        await Assert.That(run.Parameters.Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(
            ["environment=Docs", "includeDocs=true", "deployApi=false"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        var tagged = new DeployMode("Release", "tag", new Dictionary<string, string> { ["environment"] = "Release" });
        await Assert.That(DeploymentActionRules.DeployRun(tagged, null, []).Problem).IsEqualTo("Pick the version to deploy.");
        await Assert.That(DeploymentActionRules.DeployRun(tagged, new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0)), []).RefName).IsEqualTo("refs/tags/v2.8.0");
        await Assert.That(DeploymentActionRules.DeployRun(tagged with { Ref = "main" }, null, []).Problem)
            .IsEqualTo("The mode Release's ref 'main' is neither tag nor a full ref (refs/heads/…), so nothing can be queued.");
    }

    [Test]
    public async Task Redeploy_sends_the_environment_the_source_run_and_the_parts()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<RedeployForm>(test, page, "orders-api/Prod", "redeploy");
        await Assert.That(form.Source.Options.Select(o => o.Key!)).IsEquivalentTo(["9119", "9109", "9134", "9080"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(form.Source.Selected!.Key).IsEqualTo("9119");
        await Assert.That(form.Source.Selected.Note).IsEqualTo("now on Prod");
        const string body = """{"resources":{"repositories":{"self":{"refName":"refs/heads/main"}}},"templateParameters":{"environment":"Prod","redeployOf":"9119","deployApi":"true","deployWeb":"false"}}""";
        await Assert.That(pipeline.PendingDetails!).IsEqualTo($"POST {Runs53}\n{body}");
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsNull();

        // An older source on production: the danger style and the name.
        await Assert.That(form.Fill("source:9109")).IsTrue();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(pipeline.PendingWarning!).Contains(
            "v2.7.0 (run 9109) is not the newest run deployed to Prod: v2.7.1 (run 9119) is. The parts you tick go back to run 9109's.");
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");

        // No part ticked: refused before any dry run.
        form.Parts[0].IsOn = false;
        await Assert.That(form.Problem).IsEqualTo("Tick at least one part to deploy again.");
        await Assert.That(form.CheckCommand.CanExecute(null)).IsFalse();
        form.Parts[0].IsOn = true;

        await CheckAsync(form);
        pipeline.TypedName = "Prod";
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        var sent = body.Replace("9119", "9109", StringComparison.Ordinal);
        await Assert.That(Sent(fixtures).Select(b => b.Body)).IsEquivalentTo(
            ["{\"previewRun\":true," + sent[1..], sent], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Started orders-api Redeploy run 20261214.1 (run 9151): v2.7.0 to Prod again.");
    }

    [Test]
    public async Task Deploy_refuses_nothing_ticked_at_the_form_and_at_the_pipeline()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Problem).IsNull();
        foreach (var part in form.Parts)
        {
            part.IsOn = false;
        }

        // Nothing ticked: no dry run, no Confirm, nothing sent.
        await Assert.That(form.Problem).IsEqualTo(
            "Tick at least one part to deploy: with none, the run would deploy nothing but still tag itself and may write work item fields.");
        await Assert.That(form.CheckCommand.CanExecute(null)).IsFalse();
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures)).IsEmpty();

        // One part back on: the dry run can go.
        form.Parts[0].IsOn = true;
        await Assert.That(form.Problem).IsNull();
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Cancel();
        await pipeline.LastRun;
    }

    [Test]
    public async Task A_part_the_mode_sets_counts_by_the_modes_value_not_its_checkbox()
    {
        var parts = new[] { new DeployPart("deployApi", "API"), new DeployPart("deployWeb", "Web") };
        var plain = new DeployMode("Release", "tag");
        var apiOff = new DeployMode("Web only", "tag", new Dictionary<string, string> { ["deployApi"] = "false" });
        var apiOn = new DeployMode("API", "tag", new Dictionary<string, string> { ["deployApi"] = "true" });

        await Assert.That(DeploymentActionRules.DeploysNoPart(plain, [(parts[0], false), (parts[1], false)])).IsTrue();
        await Assert.That(DeploymentActionRules.DeploysNoPart(plain, [(parts[0], true), (parts[1], false)])).IsFalse();
        // The mode turns API off: its ticked checkbox does not count.
        await Assert.That(DeploymentActionRules.DeploysNoPart(apiOff, [(parts[0], true), (parts[1], false)])).IsTrue();
        await Assert.That(DeploymentActionRules.DeploysNoPart(apiOff, [(parts[0], true), (parts[1], true)])).IsFalse();
        // The mode turns API on: something deploys whatever the checkboxes say.
        await Assert.That(DeploymentActionRules.DeploysNoPart(apiOn, [(parts[0], false), (parts[1], false)])).IsFalse();
        // A profile without parts deploys what its pipeline does.
        await Assert.That(DeploymentActionRules.DeploysNoPart(plain, [])).IsFalse();
    }

    [Test]
    public async Task Redeploy_calls_any_source_but_the_newest_older_with_or_without_versions()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        // orders-api Test (not production): the newest source is plain; the same version from an older run (9115) and a
        // branch run (9123, no version) warn and take the danger style, with no name to type.
        var form = await StartAsync<RedeployForm>(test, page, "orders-api/Test", "redeploy");
        await Assert.That(pipeline.PendingIsDestructive).IsFalse();
        await Assert.That(form.Fill("source:9115")).IsTrue();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(form.Warning!).Contains("v2.7.1 (run 9115) is not the newest run deployed to Test: v2.7.1 (run 9119) is.");
        await Assert.That(pipeline.PendingRequiredName).IsNull();
        await Assert.That(form.Fill("source:9123")).IsTrue();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(form.Warning!).Contains("main @ 3c4d5e6 (run 9123) is not the newest run deployed to Test");
        pipeline.Cancel();
        await pipeline.LastRun;

        // On production, a branch source that is not the newest needs the name typed.
        var test2 = page.Targets.Lists!.Target("orders-api/Test")!;
        var prod = page.Targets.Lists!.Target("orders-api/Prod")! with { History = test2.History, Now = test2.Now };
        var onProd = new RedeployForm(fixtures.Connection, prod, _ => null, () => null);
        await Assert.That(onProd.RequiredName).IsNull();
        await Assert.That(onProd.Fill("source:9123")).IsTrue();
        await Assert.That(onProd.IsDestructive).IsTrue();
        await Assert.That(onProd.RequiredName).IsEqualTo("Prod");

        // The rule itself.
        await Assert.That(DeploymentActionRules.IsOlderSource(null, prod)).IsFalse();
        await Assert.That(DeploymentActionRules.IsOlderSource(DeploymentActionRules.Sources(prod)[0], prod)).IsFalse();
        await Assert.That(DeploymentActionRules.IsOlderSource(DeploymentActionRules.Sources(prod)[1], prod)).IsTrue();
    }

    [Test]
    public async Task Redeploy_refuses_a_part_the_source_run_left_off_and_warns_when_the_source_was_not_read()
    {
        var part = new DeployPart("deployWeb", "Web");
        var run = new DeployRunSnapshot(9126, 51, "orders-api Deploy", "20261210.2", DevOpsDeck.App.Features.Pipelines.RunState.Completed, "refs/tags/v2.7.1", null, null, null, null, ["Test"],
            new Dictionary<string, string> { ["deployWeb"] = "false" }, "Alex Example");
        await Assert.That(DeploymentActionRules.PartOffInSource(part, run, null))
            .IsEqualTo("Web was off in run 9126 (deployWeb: false), so it built nothing to deploy again. Untick it.");
        await Assert.That(DeploymentActionRules.PartOffInSource(part, null, null)).IsNull();
        var defaulted = run with { Parameters = new Dictionary<string, string>() };
        await Assert.That(DeploymentActionRules.PartOffInSource(part, defaulted, new Dictionary<string, string> { ["deployWeb"] = "false" })).IsNotNull();
        await Assert.That(DeploymentActionRules.PartOffInSource(part, defaulted, null)).IsNull();

        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        // Test's history holds a redeploy of 9071 (resolved to 9071, which no list read): its parts are not known.
        var form = await StartAsync<RedeployForm>(test, page, "orders-api/Test", "redeploy");
        await Assert.That(form.Source.Options.Select(o => o.Key!)).IsEquivalentTo(
            ["9119", "9115", "9123", "9109", "9071", "9080"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(form.Fill("source:9071")).IsTrue();
        await Assert.That(form.Warning!).Contains("Run 9071's parameters were not read");
        await Assert.That(test.Services.Actions.PendingConfirmsOnEnter).IsTrue();
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;
    }

    [Test]
    public async Task Roll_back_has_no_default_no_dry_run_and_on_production_needs_the_name()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<RollBackForm>(test, page, "orders-api/Prod", "roll-back");
        await Assert.That(form.Run.Selected).IsNull();
        await Assert.That(form.Run.Options.Select(o => o.Key!)).IsEquivalentTo(["9109", "9134", "9080"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(form.HasDryRun).IsFalse();
        await Assert.That(form.NoDryRunNote).IsNotNull();
        await Assert.That(pipeline.PendingIsDestructive).IsTrue();
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        await Assert.That(pipeline.PendingReadyText).IsEqualTo("Pick the run to go back to: Roll back has no default.");

        await Assert.That(form.Fill("run:9109")).IsTrue();
        await Assert.That(pipeline.PendingDetails!).StartsWith(
            "PATCH https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/build/builds/9109/stages/deploy_prod?api-version=7.1\n"
            + """{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""");
        // The line under the title names the stage the request names.
        await Assert.That(pipeline.PendingSubject).EndsWith("(run 9109) · deploy_prod");
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.TypedName = "Prod";
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Sent(fixtures).Select(b => (b.Method, b.Body))).IsEquivalentTo(
            [("PATCH", """{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""")]);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Rolling back orders-api · Prod to v2.7.0: deploy_prod of run 9109 runs again with all its jobs.");
    }

    [Test]
    public async Task Roll_back_refuses_a_run_that_has_not_finished_and_reports_a_refused_retry()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        // web Test is not production: Enter confirms there and no name is asked for until the run picked has a stage after
        // it that deploys to production (the next test); the run is still a danger action.
        var form = await StartAsync<RollBackForm>(test, page, "web/Test", "roll-back");
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsTrue();
        await Assert.That(pipeline.PendingRequiredName).IsNull();
        await Assert.That(form.Fill("run:9130")).IsTrue();
        await Assert.That(form.Problem).IsEqualTo("Run 9130 has not finished; a stage of it can be retried once it has.");
        await Assert.That(pipeline.CanConfirm).IsFalse();

        await Assert.That(form.Fill("run:9105")).IsTrue();
        await Assert.That(pipeline.PendingRequiredName).IsEqualTo("Prod");
        pipeline.TypedName = "Prod";
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).Contains("the build's retention policy no longer keeps its artifacts");
    }

    [Test]
    public async Task A_send_refreshes_the_targets_and_the_toast_opens_the_new_run_beside()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var navigator = new RecordingNavigator();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services, new DevOpsDeck.App.Shared.Panes.PaneFocus { Opener = navigator });
        page.OnShown();
        await page.WhenLoadedAsync();
        var pipeline = test.Services.Actions;

        var form = await StartAsync<RollBackForm>(test, page, "orders-api/Demo", "roll-back");
        await Assert.That(form.Fill("run:9080")).IsTrue();
        var parked = await page.Targets.Lists!.Source.ParkedAsync(0);
        var refreshed = page.Targets.Lists.Source.ParkedAsync(parked.Number);
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await refreshed;

        pipeline.RunFollowUp();
        await Assert.That(navigator.OpenedBeside).IsEquivalentTo([DevOpsDeck.App.Features.Pipelines.PipelineRunItemTab.RefOf(9080, fixtures.Connection.ProjectId)]);
        await Assert.That(pipeline.LastResult).IsNull();
    }

    /// <summary>Every action that starts a deployment, with what must be filled in, and every way its answer can fail to come.</summary>
    public static IEnumerable<(string Key, string Action, string? Fill, string Failure)> LostAnswers()
    {
        foreach (var (key, action, fill) in new[]
        {
            ("orders-api/Test", "deploy", null),
            ("search-indexer/Test", "deploy", null),
            ("orders-api/Prod", "redeploy", null),
            ("orders-api/Prod", "roll-back", (string?)"run:9109"),
        })
        {
            foreach (var failure in new[] { "no answer", "500", "403", "203" })
            {
                yield return (key, action, fill, failure);
            }
        }
    }

    [Test]
    [MethodDataSource(nameof(LostAnswers))]
    public async Task A_send_without_an_answer_says_it_may_have_started_and_a_refusal_says_nothing_was(string key, string action, string? fill, string failure)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;
        var form = await StartAsync<DeploymentForm>(test, page, key, action);
        await Assert.That(fill is null || form.Fill(fill)).IsTrue();
        if (form.HasDryRun)
        {
            await CheckAsync(form);
        }

        pipeline.TypedName = pipeline.PendingRequiredName ?? string.Empty;
        await Assert.That(pipeline.CanConfirm).IsTrue();
        if (failure == "no answer")
        {
            fixtures.Capture.NoAnswer = (method, uri) => IsSend(method, uri);
        }
        else
        {
            var status = (System.Net.HttpStatusCode)int.Parse(failure, System.Globalization.CultureInfo.InvariantCulture);
            fixtures.Capture.Status = (method, uri) => IsSend(method, uri) ? status : null;
        }

        // Production's targets are read just before the send; what matters here is a read after it.
        var before = fixtures.Capture.Sent.Count;
        bool IsReadAfterTheSend() => fixtures.Capture.Sent.Skip(before).SkipWhile(r => !IsSend(r.Method, r.Uri))
            .Any(r => r.Uri.Contains("tagFilters=", StringComparison.Ordinal));
        var (isSent, readAgain) = (false, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        fixtures.Capture.Hold = uri =>
        {
            isSent |= IsSend("POST", uri) || IsSend("PATCH", uri);
            if (isSent && uri.Contains("tagFilters=", StringComparison.Ordinal))
            {
                readAgain.TrySetResult();
            }

            return Task.CompletedTask;
        };
        pipeline.Confirm();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        var message = pipeline.LastResult!.Message;
        if (failure is "403" or "203")
        {
            await Assert.That(message).StartsWith("Nothing was started. ");
            await Assert.That(message).DoesNotContain("may have started");
            await Assert.That(IsReadAfterTheSend()).IsFalse();
        }
        else
        {
            await Assert.That(message).StartsWith("It is not known whether ").And.Contains("It may have started.").And.Contains("before sending it again");
            await Assert.That(message).Contains(failure == "500" ? "(HTTP 500)" : "no answer came back");
            await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked);
            await Assert.That(form.HasDryRun && form.IsReady).IsFalse();

            // The list is read again at once.
            await readAgain.Task.WaitAsync(TimeSpan.FromMinutes(1));
        }

        // Nothing is known, or nothing was started: no target says a run is queued, and the toast offers none.
        await Assert.That(StartedRuns.For(test.Services.Connection.Primary!).Sent).IsEmpty();
        await Assert.That(pipeline.LastResult.FollowUp).IsNull();

        static bool IsSend(string method, string uri) => method == "POST" && uri.Contains("/_apis/pipelines/", StringComparison.Ordinal)
            || method == "PATCH" && uri.Contains("/stages/", StringComparison.Ordinal);
    }

    [Test]
    public async Task An_answer_that_names_no_run_says_it_may_have_started()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await CheckAsync(form);
        fixtures.Capture.MapBody = (uri, text) => uri == Runs51 ? text.Replace("\"id\": 9150", "\"id\": 0", StringComparison.Ordinal) : text;
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(test.Services.Actions.LastResult!.Message)
            .StartsWith("It is not known whether orders-api Deploy started a run: Azure DevOps accepted it but named no run.");
        await Assert.That(StartedRuns.For(test.Services.Connection.Primary!).Sent).IsEmpty();
    }

    internal static async Task CheckAsync(ActionForm form)
    {
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
    }

    /// <summary>
    /// What the actions sent: the bodies to the pipelines' runs and to a stage. The version list's tag dates (a commits
    /// batch, posted while the dialog opens) are left out.
    /// </summary>
    internal static List<(string Method, string Uri, string Body)> Sent(DefaultFixtures fixtures) =>
        [.. fixtures.Bodies.Where(b => b.Uri.Contains("/_apis/pipelines/", StringComparison.Ordinal) || b.Uri.Contains("/stages/", StringComparison.Ordinal))];

    internal static async Task<TForm> StartAsync<TForm>(TestServices test, DeploymentsViewModel page, string key, string action)
        where TForm : ActionForm
    {
        await Assert.That(page.StartAction($"select-target:{key}")).IsTrue();
        await Assert.That(page.StartAction(action)).IsTrue();
        await page.WhenLoadedAsync();
        var request = await test.Services.Actions.WhenConfirmingAsync();
        return (TForm)request.Form!;
    }

    internal static async Task<DeploymentsViewModel> OpenAsync(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }
}
