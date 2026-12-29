using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;
using static DevOpsDeck.App.Tests.Features.Deployments.DeploymentActionsTests;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The profile's newer deploy settings on the default fixtures: an app deployed with its own pipeline
/// (<c>deployments.appDeploys</c>: search-indexer, pipeline 54) queued as it is, with the same dry-run gate and production
/// rules, and a deploy mode with its own parts (Docs).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class AppDeployActionsTests
{
    private const string Runs54 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/54/runs?api-version=7.1";

    [Test]
    public async Task An_app_with_its_own_pipeline_queues_it_as_it_is_only_after_a_dry_run_of_the_same_body()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<AppDeployForm>(test, page, "search-indexer/Test", "deploy");
        await Assert.That(form.Pipeline).IsEqualTo(54);
        await Assert.That(form.PipelineText).IsEqualTo("search-indexer Deploy");

        // The confirm dialog draws it (a form without a registered view shows its type name).
        var builder = new DevOpsDeck.App.Shell.ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        await Assert.That(builder.Views.Match(form)).IsTrue();
        await Assert.That(form.Environments.Select(e => e.Environment)).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        await Assert.That(pipeline.PendingDetails!).StartsWith($"POST {Runs54}\n{{}}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("search-indexer · search-indexer Deploy as it is · Test, Prod");
        await Assert.That(form.Facts[0]).StartsWith("Queues search-indexer Deploy as it is: no ref");
        await Assert.That(form.Facts[2]).IsEqualTo("Prod (production): main @ 2e3f4a5 (run 9160) → what the pipeline's default branch has now");

        // The version tags are not read: there is no version to choose.
        await Assert.That(fixtures.Requests.Any(r => r.Contains("/refs?filter=tags", StringComparison.Ordinal))).IsFalse();

        // No dry run yet: Confirm is off and nothing can be sent round it.
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures)).IsEmpty();

        // Prod is production: Enter never confirms; nothing to type (no version is older or newer).
        await Assert.That(pipeline.PendingConfirmsOnEnter).IsFalse();
        await Assert.That(pipeline.PendingRequiredName).IsNull();

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(Sent(fixtures).Select(b => (b.Method, b.Uri, b.Body))).IsEquivalentTo(
            [("POST", Runs54, "{\"previewRun\":true}"), ("POST", Runs54, "{}")], CollectionOrdering.Matching);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Started search-indexer Deploy run 20261214.3 (run 9162): search-indexer to Test, Prod.");
        await Assert.That(pipeline.LastResult.FollowUp!.Label).IsEqualTo("Open run 9162 beside");
    }

    [Test]
    public async Task An_entry_for_test_only_confirms_on_enter_and_its_other_environments_use_the_deploy_section()
    {
        using var fixtures = new DefaultFixtures();
        var profile = fixtures.Connection.Profile;
        var testOnly = profile with
        {
            Deployments = profile.Deployments! with { AppDeploys = [new AppDeploySettings("search-indexer", 54, ["Test"])] },
        };
        var connection = new ActiveConnection(fixtures.Connection.Http, fixtures.Connection.Project, fixtures.Connection.ProjectId, fixtures.Connection.Team, fixtures.Connection.TeamId, profile: testOnly);
        var list = await LoadDeployments.RunAsync(connection, null, CancellationToken.None);
        var targets = DeploymentRules.StateOfAll(list, testOnly);
        var indexerTest = targets.Single(t => t.Key == "search-indexer/Test");
        var indexerProd = targets.Single(t => t.Key == "search-indexer/Prod");

        var form = new AppDeployForm(connection, indexerTest, testOnly.Deployments!.AppDeploys![0], targets, () => null);
        await Assert.That(form.Environments.Select(e => e.Environment)).IsEquivalentTo(["Test"]);
        await Assert.That(form.ConfirmsOnEnter).IsTrue();

        // Prod has no entry: Deploy falls back to deployments.deploy, whose pipeline (51) is not search-indexer's.
        await Assert.That(DeployToTarget.QueuesOwnPipeline(indexerProd, testOnly)).IsFalse();
        await Assert.That(DeployToTarget.Check(indexerProd, testOnly).Reason)
            .IsEqualTo("The profile's deploy pipeline (51) is not one of search-indexer · Prod's pipelines (54), so Deploy does not deploy it.");

        // An entry whose pipeline is not the target's: off, and why.
        var elsewhere = testOnly with { Deployments = testOnly.Deployments with { AppDeploys = [new AppDeploySettings("search-indexer", 60)] } };
        await Assert.That(DeployToTarget.Check(indexerTest, elsewhere).Reason!).StartsWith("The profile deploys search-indexer with its own pipeline (60, deployments.appDeploys), which is not one of search-indexer · Test's pipelines");
    }

    [Test]
    public async Task Redeploy_needs_the_apps_own_redeploy_and_roll_back_works_as_for_any_target()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var profile = fixtures.Connection.Profile;
        TargetDeployments Target(string key) => page.Targets.Lists!.Target(key)!;

        await Assert.That(DeployToTarget.Check(Target("search-indexer/Prod"), profile).CanRun).IsTrue();
        await Assert.That(RedeployTarget.Check(Target("search-indexer/Prod"), profile).Reason)
            .IsEqualTo("The profile deploys search-indexer with its own pipeline and gives it no redeploy (its deployments.appDeploys entry has none), so the app does not know what to queue.");

        // With its own redeploy, Redeploy reads that one, never the root's (53, not one of its pipelines).
        var withRedeploy = profile with
        {
            Deployments = profile.Deployments! with
            {
                AppDeploys = [new AppDeploySettings("search-indexer", 54, Redeploy: new RedeploySettings(54, "environment", "redeployOf"))],
            },
        };
        await Assert.That(DeploymentActionRules.RedeployOf(Target("search-indexer/Prod").Target, withRedeploy)!.Pipeline).IsEqualTo(54);
        await Assert.That(RedeployTarget.Check(Target("search-indexer/Test"), withRedeploy).CanRun).IsTrue();

        // Roll back: Test has an earlier success (9160) to go back to; Prod has only its current one.
        await Assert.That(RollBackTarget.Check(Target("search-indexer/Test")).CanRun).IsTrue();
        await Assert.That(RollBackTarget.Check(Target("search-indexer/Prod")).Reason)
            .IsEqualTo("No earlier successful deployment of search-indexer · Prod to go back to in the runs read.");
    }

    [Test]
    public async Task A_mode_with_its_own_parts_shows_them_and_refuses_nothing_ticked()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartAsync<DeployForm>(test, page, "orders-api docs/Test", "deploy");
        await Assert.That(form.Parts.Select(p => p.Part.Label ?? p.Part.Parameter)).IsEquivalentTo(["API", "Web", "Docs site"], CollectionOrdering.Matching);
        form.Parts.Single(p => p.Part.Parameter == "deployWeb").IsOn = false;

        await Assert.That(form.Fill("mode:Docs")).IsTrue();
        await Assert.That(form.Parts.Select(p => p.Part.Label ?? p.Part.Parameter)).IsEquivalentTo(["API reference"]);
        await Assert.That(form.Environments.Select(e => e.Environment)).IsEquivalentTo(["Test"]);
        await Assert.That(pipeline.PendingDetails!).Contains("\"templateParameters\":{\"environment\":\"Docs\",\"deployApi\":\"false\",\"deployWeb\":\"false\",\"includeApiReference\":\"true\"}");

        // Its one part unticked: nothing deploys, so no dry run and no Confirm.
        form.Parts[0].IsOn = false;
        await Assert.That(form.Problem!).StartsWith("Choose at least one part to deploy");
        await Assert.That(form.CheckCommand.CanExecute(null)).IsFalse();

        // Back to Release: the shared parts, each as it was ticked before.
        await Assert.That(form.Fill("mode:Release")).IsTrue();
        await Assert.That(form.Parts.Select(p => (p.Part.Label ?? p.Part.Parameter, p.IsOn))).IsEquivalentTo(
            [("API", true), ("Web", false), ("Docs site", true)], CollectionOrdering.Matching);
        await Assert.That(form.Problem).IsNull();
        pipeline.Cancel();
        await pipeline.LastRun;
    }

    // The dialog says when the run as chosen would not count for its target.
    [Test]
    public async Task The_deploy_dialog_says_when_the_run_would_not_count_for_its_target()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        // orders-api docs counts runs with includeDocs true, or of the Docs environment: Release ticks Docs site, so it counts.
        var form = await StartAsync<DeployForm>(test, page, "orders-api docs/Test", "deploy");
        await Assert.That(form.NotCountedNote).IsNull();

        form.Parts.Single(p => p.Part.Parameter == "includeDocs").IsOn = false;
        await Assert.That(form.NotCountedNote!).StartsWith("This run would not count for orders-api docs on Test");
        await Assert.That(form.Facts[0]).IsEqualTo(form.NotCountedNote);

        // The Docs mode sends environment Docs: the other alternative, so it counts again.
        await Assert.That(form.Fill("mode:Docs")).IsTrue();
        await Assert.That(form.NotCountedNote).IsNull();
        pipeline.Cancel();
        await pipeline.LastRun;
    }

    // Only a tick the user set carries to another mode; an untouched part starts at the new mode's default.
    [Test]
    public async Task Only_the_ticks_the_user_set_carry_across_modes()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var current = test.Services.Connection.Primary!;
        var deploy = current.Profile.Deployments!.Deploy!;
        var modes = deploy.Modes!.Select(m => m.Name == "Docs"
            ? m with { Parts = [.. deploy.PartsOf(m), new DeployPart("smoke", "Smoke tests", false)] }
            : m).ToList();
        var profile = current.Profile with
        {
            Deployments = current.Profile.Deployments with
            {
                Deploy = deploy with { Modes = modes, Parts = [.. deploy.Parts!, new DeployPart("smoke", "Smoke tests", true)] },
            },
        };
        var connection = new ActiveConnection(current.Http, current.Project, current.ProjectId, current.Team, current.TeamId, current.UserId, profile);
        using var page = new DeploymentsViewModel(connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var pipeline = test.Services.Actions;

        var form = await StartAsync<DeployForm>(test, page, "orders-api docs/Test", "deploy");
        bool Smoke() => form.Parts.Single(p => p.Part.Parameter == "smoke").IsOn;
        await Assert.That(Smoke()).IsTrue();

        // Untouched: Docs shows its own default (off), not Release's tick.
        await Assert.That(form.Fill("mode:Docs")).IsTrue();
        await Assert.That(Smoke()).IsFalse();
        await Assert.That(pipeline.PendingDetails!).Contains("\"smoke\":\"false\"");

        // Ticked by the user in Docs: that tick carries to Release and back.
        form.Parts.Single(p => p.Part.Parameter == "smoke").IsOn = true;
        await Assert.That(form.Fill("mode:Release")).IsTrue();
        await Assert.That(Smoke()).IsTrue();
        await Assert.That(form.Fill("mode:Docs")).IsTrue();
        await Assert.That(Smoke()).IsTrue();
        pipeline.Cancel();
        await pipeline.LastRun;
    }
}
