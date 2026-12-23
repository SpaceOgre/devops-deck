using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// The Deployments form over one draft: every <c>deployments</c> property shows and writes, apps are added, renamed,
/// moved and removed, a target starts empty, as a copy of another environment's or as another app's, and whatever the
/// form does not know stays.
/// </summary>
public class DeploymentsFormTests
{
    /// <summary>Every property of <c>deployments</c>, and one the form does not know in a target and in deploy.</summary>
    internal const string Full = """
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "environments": [ { "name": "Test" }, { "name": "Prod", "production": true }, { "name": "Demo" } ],
          "release": { "productionEnvironment": "Prod" },
          "deployments": {
            "targets": [
              { "app": "orders-api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test", "runTag": "Test", "when": { "deployApi": "true" }, "runs": 15, "note": "kept" },
              { "app": "orders-api", "environment": "Prod", "pipelines": [51, 53], "stage": "deploy_prod", "runTag": "Prod", "rollback": false },
              { "app": "web", "environment": "Test", "pipelines": [50], "stage": "deploy_test", "source": "branch" },
              { "app": "web", "environment": "Demo", "pipelines": [50], "stage": "deploy_demo", "rollback": true }
            ],
            "parameterDefaults": { "deployApi": "true", "includeDocs": "false" },
            "deploy": {
              "pipeline": 51,
              "modes": [
                { "name": "Release", "ref": "tag", "parameters": { "mode": "release" }, "environments": ["Test", "Prod"] },
                { "name": "Hotfix", "ref": "refs/heads/main", "environments": ["Prod"] }
              ],
              "parts": [ { "parameter": "deployApi", "label": "API" }, { "parameter": "includeDocs", "label": "Docs", "default": false } ],
              "future": 1
            },
            "redeploy": { "pipeline": 53, "environmentParameter": "environment", "sourceRunParameter": "redeployOf", "parts": [ { "parameter": "deployApi" } ] }
          }
        }
        """;

    [Test]
    public async Task A_deploy_property_in_other_capitals_is_not_listed_as_unknown()
    {
        using var form = new DeploymentsForm(ProfileSamples.Draft(Full.Replace("\"pipeline\": 51,", "\"Pipeline\": 51,", StringComparison.Ordinal)));

        await Assert.That(form.Deploy.Pipeline.Text).IsEqualTo("51");
        await Assert.That(form.Deploy.KeptNote).IsEqualTo("Also has future: kept as it is.");
    }

    [Test]
    public async Task Every_property_of_deployments_shows_in_the_form()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(form.IsOn).IsTrue();
        await Assert.That(form.Apps.Select(a => a.Name)).IsEquivalentTo(["orders-api", "web"], CollectionOrdering.Matching);
        await Assert.That(form.Apps[0].Summary).IsEqualTo("2 targets: Test, Prod");
        await Assert.That(form.SelectedApp).IsEqualTo(form.Apps[0]);
        await Assert.That(form.Slots.Select(s => s.Environment)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);

        var test = form.Slots[0].Target!;
        await Assert.That(test.Pipelines.Select(p => p.Field.Text)).IsEquivalentTo(["51", "53"], CollectionOrdering.Matching);
        await Assert.That(test.Stage.Text).IsEqualTo("deploy_test");
        await Assert.That(test.RunTag).IsEqualTo("Test");
        await Assert.That(test.Source.Value).IsNull();
        await Assert.That(test.When.Groups[0].Parameters.Rows.Select(r => $"{r.Name}={r.Value}")).IsEquivalentTo(["deployApi=true"]);
        await Assert.That(test.Runs).IsEqualTo("15");
        await Assert.That(test.Rollback.Value).IsNull();
        await Assert.That(test.KeptNote).IsEqualTo("Also has note: kept as it is; Edit as JSON changes it.");
        await Assert.That(form.Slots[1].Target!.Rollback.Value).IsNotNull().And.IsFalse();
        await Assert.That(form.Slots[2].IsEmpty).IsTrue();

        await Assert.That(form.SelectApp("WEB")).IsTrue();
        await Assert.That(form.Slots[0].Target!.Source.Value).IsEqualTo("branch");
        await Assert.That(form.Slots[2].Target!.Rollback.Value).IsNotNull().And.IsTrue();
        await Assert.That(form.SelectApp("nowhere")).IsFalse();

        await Assert.That(form.ParameterDefaults.Rows.Select(r => $"{r.Name}={r.Value}")).IsEquivalentTo(["deployApi=true", "includeDocs=false"], CollectionOrdering.Matching);

        var deploy = form.Deploy;
        await Assert.That(deploy.IsOn).IsTrue();
        await Assert.That(deploy.Pipeline.Text).IsEqualTo("51");
        await Assert.That(deploy.Modes.Select(m => m.Name)).IsEquivalentTo(["Release", "Hotfix"], CollectionOrdering.Matching);
        await Assert.That(deploy.Modes[0].From).IsEqualTo(DeployFrom.Version);
        await Assert.That(deploy.Modes[0].Parameters.Rows.Select(r => $"{r.Name}={r.Value}")).IsEquivalentTo(["mode=release"]);
        await Assert.That(deploy.Modes[0].Environments.Select(e => $"{e.Name}:{e.IsIncluded}")).IsEquivalentTo(["Test:True", "Prod:True", "Demo:False"], CollectionOrdering.Matching);
        await Assert.That(deploy.Modes[1].UsesRef).IsTrue();
        await Assert.That(deploy.Modes[1].Ref).IsEqualTo("refs/heads/main");
        await Assert.That(deploy.Parts.Rows.Select(p => $"{p.Parameter}:{p.Label}:{p.StartsTicked}")).IsEquivalentTo(["deployApi:API:True", "includeDocs:Docs:False"], CollectionOrdering.Matching);
        await Assert.That(deploy.KeptNote).IsEqualTo("Also has future: kept as it is.");

        var redeploy = form.Redeploy;
        await Assert.That(redeploy.IsOn).IsTrue();
        await Assert.That(redeploy.Pipeline.Text).IsEqualTo("53");
        await Assert.That(redeploy.EnvironmentParameter).IsEqualTo("environment");
        await Assert.That(redeploy.SourceRunParameter).IsEqualTo("redeployOf");
        await Assert.That(redeploy.Parts.Rows.Select(p => p.Parameter)).IsEquivalentTo(["deployApi"]);
    }

    [Test]
    public async Task Every_field_writes_its_property_and_the_reader_reads_it_back()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        var test = form.Slots[0].Target!;
        test.Pipelines[1].Field.Text = "54";
        test.AddPipeline();
        test.Pipelines[2].Field.Text = "55";
        test.Stage.Text = " deploy_test_eu ";
        test.RunTag = "Test-EU";
        test.Source = DeployTargetEditor.SourceOptions[1];
        test.When.Groups[0].Parameters.Rows[0].Value = "false";
        test.When.Groups[0].Parameters.Add();
        test.When.Groups[0].Parameters.Rows[1].Name = "region";
        test.When.Groups[0].Parameters.Rows[1].Value = "eu";
        test.Runs = "30";
        test.Rollback = DeployTargetEditor.RollbackOptions[1];
        form.ParameterDefaults.Rows[1].Value = "true";

        form.Deploy.Pipeline.Text = "52";
        form.Deploy.Modes[0].Name = "Release EU";
        form.Deploy.Modes[0].Parameters.Rows[0].Value = "release-eu";
        form.Deploy.Modes[0].Environments.Single(e => e.Name == "Demo").IsIncluded = true;
        form.Deploy.Modes[1].Ref = "refs/heads/hotfix";
        form.Deploy.Parts.Rows[0].Label = "The API";
        form.Deploy.Parts.Rows[0].StartsTicked = false;
        form.Deploy.Parts.Rows[1].StartsTicked = true;
        form.Redeploy.Pipeline.Text = "56";
        form.Redeploy.EnvironmentParameter = "env";
        form.Redeploy.SourceRunParameter = "runId";
        form.Redeploy.Parts.Rows[0].Label = "API";

        await Assert.That(draft.Problems).IsEmpty();
        var deployments = draft.Profile!.Deployments!;
        var target = deployments.Targets![0];
        await Assert.That(target.Pipelines).IsEquivalentTo([51, 54, 55], CollectionOrdering.Matching);
        await Assert.That(target.Stage).IsEqualTo("deploy_test_eu");
        await Assert.That(target.RunTag).IsEqualTo("Test-EU");
        await Assert.That(target.Source).IsEqualTo(DeploySource.Branch);
        await Assert.That(target.When!.Single().Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["deployApi=false", "region=eu"], CollectionOrdering.Matching);
        await Assert.That(target.Runs).IsEqualTo(30);
        await Assert.That(target.Rollback).IsNotNull().And.IsTrue();
        await Assert.That(deployments.ParameterDefaults!["includeDocs"]).IsEqualTo("true");
        await Assert.That(deployments.Deploy!.Pipeline).IsEqualTo(52);
        await Assert.That(deployments.Deploy.Modes![0].Name).IsEqualTo("Release EU");
        await Assert.That(deployments.Deploy.Modes[0].Ref).IsEqualTo(DeployMode.TagRef);
        await Assert.That(deployments.Deploy.Modes[0].Parameters!["mode"]).IsEqualTo("release-eu");
        await Assert.That(deployments.Deploy.Modes[0].Environments!).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);
        await Assert.That(deployments.Deploy.Modes[1].Ref).IsEqualTo("refs/heads/hotfix");
        await Assert.That(deployments.Deploy.Parts![0]).IsEqualTo(new DeployPart("deployApi", "The API", false));
        await Assert.That(deployments.Deploy.Parts[1]).IsEqualTo(new DeployPart("includeDocs", "Docs", true));
        await Assert.That(deployments.Redeploy).IsEqualTo(new RedeploySettings(56, "env", "runId", deployments.Redeploy!.Parts));
        await Assert.That(deployments.Redeploy.Parts![0]).IsEqualTo(new DeployPart("deployApi", "API"));

        // What the form does not know stays, and the other targets are as they were.
        await Assert.That(draft.Text).Contains("\"note\": \"kept\"");
        await Assert.That(draft.Text).Contains("\"future\": 1");
        var before = ProfileDocument.TryParse(Full)!;
        foreach (var untouched in new[] { "deployments.targets[1]", "deployments.targets[2]", "deployments.targets[3]", "environments", "release" })
        {
            await Assert.That(System.Text.Json.Nodes.JsonNode.DeepEquals(ProfileNodes.At(draft.Root!, untouched), ProfileNodes.At(before, untouched))).IsTrue();
        }

        // Written to text and read by a new form, the edits come back field by field.
        using var again = new DeploymentsForm(ProfileSamples.Draft(draft.Text));
        var shown = again.Slots[0].Target!;
        await Assert.That(shown.Pipelines.Select(p => p.Field.Text)).IsEquivalentTo(["51", "54", "55"], CollectionOrdering.Matching);
        await Assert.That((shown.Stage.Text, shown.RunTag, shown.Runs, shown.Source.Value, shown.Rollback.Value)).IsEqualTo(("deploy_test_eu", "Test-EU", "30", "branch", (bool?)true));
        await Assert.That(shown.When.Groups[0].Parameters.Rows.Select(r => $"{r.Name}={r.Value}")).IsEquivalentTo(["deployApi=false", "region=eu"], CollectionOrdering.Matching);
        await Assert.That(shown.KeptNote).IsEqualTo("Also has note: kept as it is; Edit as JSON changes it.");
        await Assert.That(again.Deploy.Modes[0].Environments.Where(e => e.IsIncluded).Select(e => e.Name)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);
        await Assert.That((again.Deploy.Pipeline.Text, again.Redeploy.Pipeline.Text, again.Redeploy.EnvironmentParameter)).IsEqualTo(("52", "56", "env"));
    }

    [Test]
    public async Task Clearing_a_field_back_to_its_default_leaves_the_property_out()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        var test = form.Slots[0].Target!;
        test.RunTag = "";
        test.Runs = "";
        test.When.Groups[0].Parameters.Rows[0].RemoveCommand.Execute(null);
        form.Slots[1].Target!.Rollback = DeployTargetEditor.RollbackOptions[0];
        form.ParameterDefaults.Rows[1].RemoveCommand.Execute(null);
        form.ParameterDefaults.Rows[0].RemoveCommand.Execute(null);

        var targets = draft.Root!["deployments"]!["targets"]!;
        await Assert.That(targets[0]!.AsObject().ContainsKey("runTag")).IsFalse();
        await Assert.That(targets[0]!.AsObject().ContainsKey("runs")).IsFalse();
        await Assert.That(targets[0]!.AsObject().ContainsKey("when")).IsFalse();
        await Assert.That(targets[1]!.AsObject().ContainsKey("rollback")).IsFalse();
        await Assert.That(draft.Root["deployments"]!.AsObject().ContainsKey("parameterDefaults")).IsFalse();
    }

    [Test]
    public async Task A_typed_value_the_reader_refuses_stands_as_typed_with_its_problem_beside_it()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        var test = form.Slots[0].Target!;
        test.Stage.Text = "";
        form.Deploy.Pipeline.Text = "";

        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(test.StageError).IsNotNull();
        await Assert.That(form.Deploy.PipelineError).IsNotNull();
        await Assert.That(form.Apps[0].HasProblem).IsTrue();
        await Assert.That(form.Apps[1].HasProblem).IsFalse();

        // Text where a number belongs stops the whole file reading: said beside the field too, and kept as typed.
        test.Stage.Text = "deploy_test";
        form.Deploy.Pipeline.Text = "51";
        test.Runs = "many";
        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(test.RunsError).IsEqualTo("Runs is a whole number (how many runs to read).");
        await Assert.That(draft.Text).Contains("\"runs\": \"many\"");
    }

    [Test]
    public async Task An_app_is_added_renamed_in_each_of_its_targets_moved_and_removed_after_asking()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.AddApp();
        await Assert.That(form.Apps.Select(a => a.Name)).IsEquivalentTo(["orders-api", "web", "new-app"], CollectionOrdering.Matching);
        await Assert.That(form.SelectedApp!.Name).IsEqualTo("new-app");
        await Assert.That(form.Slots[0].HasTarget).IsTrue();
        form.AddApp();
        await Assert.That(form.Apps[3].Name).IsEqualTo("new-app-2");

        form.SelectApp("orders-api");
        form.SelectedApp!.Name = "orders";
        await Assert.That(draft.Profile!.Deployments!.Targets!.Where(t => t.App == "orders").Select(t => t.Environment)).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        await Assert.That(draft.Profile.Deployments.Targets!.Any(t => t.App == "orders-api")).IsFalse();

        form.Reload();
        await Assert.That(form.SelectedApp!.Name).IsEqualTo("orders");
        form.SelectedApp.MoveDownCommand.Execute(null);
        await Assert.That(form.Apps.Select(a => a.Name)).IsEquivalentTo(["web", "orders", "new-app", "new-app-2"], CollectionOrdering.Matching);
        await Assert.That(draft.Profile!.Deployments!.Targets!.Select(t => t.App)).IsEquivalentTo(["web", "web", "orders", "orders", "new-app", "new-app-2"], CollectionOrdering.Matching);
        await Assert.That(form.SelectedApp!.Name).IsEqualTo("orders");

        form.SelectedApp.RemoveCommand.Execute(null);
        await Assert.That(form.RemovalQuestion).IsEqualTo("Remove orders and its 2 targets?");
        form.CancelRemoveApp();
        await Assert.That(form.Apps).Count().IsEqualTo(4);
        form.SelectedApp.RemoveCommand.Execute(null);
        form.ConfirmRemoveApp();
        await Assert.That(form.RemovalQuestion).IsNull();
        await Assert.That(form.Apps.Select(a => a.Name)).IsEquivalentTo(["web", "new-app", "new-app-2"], CollectionOrdering.Matching);
        await Assert.That(draft.Text).DoesNotContain("\"orders\"");
    }

    [Test]
    public async Task An_empty_environment_takes_an_empty_target_a_copy_or_another_apps_target()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        var demo = form.Slots[2];
        await Assert.That(demo.Sources.Select(s => s.Label)).IsEquivalentTo(["An empty target", "Copy from Test", "Copy from Prod", "Same as web"], CollectionOrdering.Matching);
        await Assert.That(demo.SelectedSource!.Label).IsEqualTo("Copy from Test");
        demo.AddTargetCommand.Execute(null);

        var copied = draft.Profile!.Deployments!.Targets!.Single(t => t is { App: "orders-api", Environment: "Demo" });
        await Assert.That(copied.Stage).IsEqualTo("deploy_demo");
        await Assert.That(copied.RunTag).IsEqualTo("Demo");
        await Assert.That(copied.Pipelines).IsEquivalentTo([51, 53], CollectionOrdering.Matching);
        await Assert.That(copied.When![0]["deployApi"]).IsEqualTo("true");
        await Assert.That(draft.Profile.Deployments.Targets!.Select(t => t.App)).IsEquivalentTo(["orders-api", "orders-api", "orders-api", "web", "web"], CollectionOrdering.Matching);
        await Assert.That(form.Slots[2].HasTarget).IsTrue();

        form.Slots[2].Target!.RemoveCommand.Execute(null);
        form.Slots[2].SelectedSource = form.Slots[2].Sources.Single(s => s.Label == "Same as web");
        form.Slots[2].AddTargetCommand.Execute(null);
        var same = draft.Profile!.Deployments!.Targets!.Single(t => t is { App: "orders-api", Environment: "Demo" });
        await Assert.That(Shown(same with { App = "web" })).IsEqualTo(Shown(draft.Profile.Deployments.Targets!.Single(t => t is { App: "web", Environment: "Demo" })));

        form.Slots[2].Target!.RemoveCommand.Execute(null);
        form.Slots[2].SelectedSource = form.Slots[2].Sources[0];
        form.Slots[2].AddTargetCommand.Execute(null);
        await Assert.That(ProfileNodes.At(draft.Root!, "deployments.targets[2]")!.ToJsonString()).IsEqualTo("""{"app":"orders-api","environment":"Demo","pipelines":[],"stage":""}""");
    }

    [Test]
    public async Task Copy_to_the_environments_without_a_target_fills_each_with_its_own_names()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        form.SelectApp("web");

        await Assert.That(form.Slots[1].IsEmpty).IsTrue();
        var test = form.Slots[0].Target!;
        await Assert.That(test.CanCopyToEmpty).IsTrue();
        test.CopyToEmptyCommand.Execute(null);

        var prod = draft.Profile!.Deployments!.Targets!.Single(t => t is { App: "web", Environment: "Prod" });
        await Assert.That(prod.Stage).IsEqualTo("deploy_prod");
        await Assert.That(prod.Source).IsEqualTo(DeploySource.Branch);
        await Assert.That(form.Slots.All(s => s.HasTarget)).IsTrue();
        await Assert.That(form.Slots[0].Target!.CanCopyToEmpty).IsFalse();
    }

    [Test]
    public async Task Copies_to_several_empty_environments_follow_the_environments_order()
    {
        // Point 6: with two empty environments the copies came out in reverse order (each put before the one before it).
        var draft = ProfileSamples.Draft(Full.Replace("{ \"name\": \"Demo\" } ]", "{ \"name\": \"Demo\" }, { \"name\": \"Dev\" } ]", StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);

        form.Slots[0].Target!.CopyToEmptyCommand.Execute(null);

        await Assert.That(draft.Profile!.Deployments!.Targets!.Select(t => $"{t.App}/{t.Environment}/{t.Stage}")).IsEquivalentTo(
            ["orders-api/Test/deploy_test", "orders-api/Prod/deploy_prod", "orders-api/Demo/deploy_demo", "orders-api/Dev/deploy_dev", "web/Test/deploy_test", "web/Demo/deploy_demo"],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task An_app_is_never_renamed_to_another_apps_name_also_typed_through_or_across_a_reload()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        var app = form.Apps[0];

        foreach (var typed in new[] { "w", "we", "web" })
        {
            app.Name = typed;
        }

        // "web" is the other app's: not written, and said; the draft keeps "we".
        await Assert.That(Apps(draft)).IsEquivalentTo(["we", "we", "web", "web"], CollectionOrdering.Matching);
        await Assert.That(app.NameError).IsEqualTo("web is another app's name: its targets and this app's would become one app. Type another name; the profile keeps we until then.");

        // A reload keeps the two apps apart; typing on renames only the first app's targets.
        draft.Edit(sender: null, root => root["name"] = "Reloaded");
        await Assert.That(form.Apps.Select(a => a.Name)).IsEquivalentTo(["we", "web"], CollectionOrdering.Matching);
        form.Apps[0].Name = "webshop";
        await Assert.That(Apps(draft)).IsEquivalentTo(["webshop", "webshop", "web", "web"], CollectionOrdering.Matching);
        await Assert.That(form.Apps[0].NameError).IsNull();

        // Different case is the same app to the reader: refused too.
        form.Apps[0].Name = "WEB";
        await Assert.That(Apps(draft)).IsEquivalentTo(["webshop", "webshop", "web", "web"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_parameter_edit_keeps_the_other_values_kinds_and_names_that_differ_only_in_case()
    {
        var draft = ProfileSamples.Draft(Full.Replace(
            "\"parameterDefaults\": { \"deployApi\": \"true\", \"includeDocs\": \"false\" }",
            "\"parameterDefaults\": { \"deployApi\": true, \"includeDocs\": \"false\", \"retries\": 3, \"extra\": { \"a\": 1 }, \"DeployApi\": \"x\" }",
            StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);
        var rows = form.ParameterDefaults.Rows;
        await Assert.That(rows.Select(r => r.Name)).IsEquivalentTo(["deployApi", "includeDocs", "retries", "extra", "DeployApi"], CollectionOrdering.Matching);
        await Assert.That(rows[4].Problem).StartsWith("Differs from deployApi only in case: both are saved");

        rows[1].Value = "true";

        await Assert.That(ProfileNodes.At(draft.Root!, "deployments.parameterDefaults")!.ToJsonString())
            .IsEqualTo("""{"deployApi":true,"includeDocs":"true","retries":3,"extra":{"a":1},"DeployApi":"x"}""");

        // The row edited is text from then on; an exact repeat is still written once.
        rows[2].Value = "4";
        rows[4].Name = "deployApi";
        await Assert.That(rows[4].Problem).IsEqualTo("Repeats deployApi: only the first is saved.");
        await Assert.That(ProfileNodes.At(draft.Root!, "deployments.parameterDefaults")!.ToJsonString())
            .IsEqualTo("""{"deployApi":true,"includeDocs":"true","retries":"4","extra":{"a":1}}""");
    }

    private static List<string> Apps(ProfileDraft draft) =>
        [.. draft.Root!["deployments"]!["targets"]!.AsArray().Select(t => (string)t!["app"]!)];

    [Test]
    public async Task A_target_on_an_environment_the_profile_does_not_list_shows_last_and_named_so()
    {
        var draft = ProfileSamples.Draft(Full.Replace("\"environment\": \"Prod\", \"pipelines\": [51, 53]", "\"environment\": \"Staging\", \"pipelines\": [51, 53]", StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);

        await Assert.That(form.Slots.Select(s => s.Title)).IsEquivalentTo(["Test", "Prod", "Demo", "Staging (not in environments)"], CollectionOrdering.Matching);
        await Assert.That(form.Slots[3].Target!.RowError).IsNotNull();
    }

    [Test]
    public async Task Turning_deployments_deploy_or_redeploy_off_and_on_again_brings_back_what_was_there()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.Deploy.IsOn = false;
        await Assert.That(draft.Profile!.Deployments!.Deploy).IsNull();
        form.Deploy.IsOn = true;
        await Assert.That(draft.Profile!.Deployments!.Deploy!.Pipeline).IsEqualTo(51);

        form.Redeploy.IsOn = false;
        form.Redeploy.IsOn = true;
        await Assert.That(draft.Profile!.Deployments!.Redeploy!.Pipeline).IsEqualTo(53);

        form.IsOn = false;
        await Assert.That(draft.Root!.ContainsKey("deployments")).IsFalse();
        form.IsOn = true;
        await Assert.That(ProfileDocument.SameContent(draft.Text, Full)).IsTrue();
    }

    [Test]
    public async Task Deploy_and_redeploy_start_with_what_the_reader_needs_and_say_what_is_missing()
    {
        var draft = ProfileSamples.Draft();
        using var form = new DeploymentsForm(draft);

        await Assert.That(form.IsOn).IsFalse();
        form.IsOn = true;
        await Assert.That(form.SectionError).IsNotNull();
        form.Deploy.IsOn = true;
        form.Redeploy.IsOn = true;
        await Assert.That(form.Deploy.Modes.Select(m => m.Name)).IsEquivalentTo(["Release"]);
        await Assert.That(form.Deploy.PipelineError).IsNotNull();
        await Assert.That(form.Redeploy.EnvironmentParameter).IsEqualTo("environment");
        await Assert.That(form.Redeploy.SourceRunParameter).IsEqualTo("redeployOf");

        form.Deploy.AddMode();
        form.Deploy.AddMode();
        await Assert.That(form.Deploy.Modes.Select(m => m.Name)).IsEquivalentTo(["Release", "New mode", "New mode 2"], CollectionOrdering.Matching);
        form.Deploy.Modes[2].MoveUpCommand.Execute(null);
        await Assert.That(form.Deploy.Modes.Select(m => m.Name)).IsEquivalentTo(["Release", "New mode 2", "New mode"], CollectionOrdering.Matching);
        form.Deploy.Modes[1].RemoveCommand.Execute(null);
        form.Deploy.Modes[0].From = DeployFrom.Always;
        form.Deploy.Modes[0].Ref = "refs/heads/main";
        await Assert.That(draft.Root!["deployments"]!["deploy"]!["modes"]!.ToJsonString())
            .IsEqualTo("""[{"name":"Release","ref":"refs/heads/main"},{"name":"New mode","ref":"tag"}]""");

        form.Deploy.Parts.Add();
        form.Deploy.Parts.Add();
        form.Deploy.Parts.Rows[0].Parameter = "deployApi";
        form.Deploy.Parts.Rows[1].Parameter = "deployWeb";
        form.Deploy.Parts.Rows[1].MoveUpCommand.Execute(null);
        await Assert.That(form.Deploy.Parts.Rows.Select(r => r.Parameter)).IsEquivalentTo(["deployWeb", "deployApi"], CollectionOrdering.Matching);
        form.Deploy.Parts.Rows[0].RemoveCommand.Execute(null);
        await Assert.That(draft.Root!["deployments"]!["deploy"]!["parts"]!.ToJsonString()).IsEqualTo("""[{"parameter":"deployApi"}]""");
    }

    [Test]
    public async Task A_mode_that_names_an_environment_the_profile_does_not_list_keeps_it()
    {
        var draft = ProfileSamples.Draft(Full.Replace("\"environments\": [\"Prod\"]", "\"environments\": [\"Prod\", \"Staging\"]", StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);

        var hotfix = form.Deploy.Modes[1];
        await Assert.That(hotfix.Environments.Select(e => e.Text)).IsEquivalentTo(["Test", "Prod", "Demo", "Staging (not in environments)"], CollectionOrdering.Matching);
        hotfix.Environments[0].IsIncluded = true;
        await Assert.That(draft.Profile!.Deployments!.Deploy!.Modes![1].Environments!).IsEquivalentTo(["Test", "Prod", "Staging"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task An_edit_in_the_json_shows_in_the_form_and_the_chosen_app_stays()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        form.SelectApp("web");

        draft.SetText(draft.Text.Replace("deploy_demo", "deploy_demo_2", StringComparison.Ordinal));

        await Assert.That(form.SelectedApp!.Name).IsEqualTo("web");
        await Assert.That(form.Slots[2].Target!.Stage.Text).IsEqualTo("deploy_demo_2");
    }

    [Test]
    public async Task Unticking_a_modes_last_environment_writes_none_and_says_so_never_every_environment()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        var hotfix = form.Deploy.Modes[1];
        await Assert.That(hotfix.EveryEnvironment).IsFalse();

        hotfix.Environments.Single(e => e.Name == "Prod").IsIncluded = false;

        await Assert.That(draft.Root!["deployments"]!["deploy"]!["modes"]![1]!["environments"]!.ToJsonString()).IsEqualTo("[]");
        await Assert.That(draft.Profile!.Deployments!.Deploy!.Modes![1].Environments!).IsEmpty();
        await Assert.That(hotfix.EnvironmentsError).IsEqualTo("Deploys to no environment: Deploy offers this mode nowhere. Tick one, or Every environment.");
        await Assert.That(DevOpsDeck.App.Features.Deployments.DeploymentActionRules.Modes(draft.Profile.Deployments!.Deploy!, "Prod").Select(m => m.Name))
            .DoesNotContain("Hotfix");
    }

    [Test]
    public async Task Every_environment_is_its_own_state_and_leaving_it_lists_every_environment()
    {
        var draft = ProfileSamples.Draft(Full.Replace("""{ "name": "Hotfix", "ref": "refs/heads/main", "environments": ["Prod"] }""", """{ "name": "Hotfix", "ref": "refs/heads/main" }""", StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);
        var hotfix = form.Deploy.Modes[1];

        // Left out: every environment, shown as such, not as nothing ticked.
        await Assert.That(hotfix.EveryEnvironment).IsTrue();
        await Assert.That(hotfix.ListsEnvironments).IsFalse();
        await Assert.That(hotfix.EnvironmentsError).IsNull();

        hotfix.EveryEnvironment = false;
        await Assert.That(draft.Root!["deployments"]!["deploy"]!["modes"]![1]!["environments"]!.ToJsonString()).IsEqualTo("""["Test","Prod","Demo"]""");
        await Assert.That(hotfix.Environments.All(e => e.IsIncluded)).IsTrue();

        hotfix.EveryEnvironment = true;
        await Assert.That(draft.Root!["deployments"]!["deploy"]!["modes"]![1]!.AsObject().ContainsKey("environments")).IsFalse();
    }

    // A target with its lists and maps written out, to compare two by value.
    private static string Shown(DeployTarget target) =>
        $"{target with { Pipelines = [], When = null }} pipelines {string.Join(",", target.Pipelines)} when {string.Join(" | ", (target.When ?? []).Select(g => string.Join(",", g)))}";

    [Test]
    [Arguments("Test", "Prod", "deploy_test", "deploy_prod")]
    [Arguments("Test", "Staging", "Test-deploy TEST", "Staging-deploy STAGING")]
    [Arguments("Test", "Prod", "build", "build")]
    [Arguments("", "Prod", "deploy_test", "deploy_test")]
    [Arguments("Prod", "Preprod", "deploy_Prod", "deploy_Preprod")]
    [Arguments("Prod", "Preprod", "deploy_prod PROD", "deploy_preprod PREPROD")]
    [Arguments("Dev", "Prod", "deploy_develop", "deploy_develop")]
    [Arguments("Dev", "Prod", "deploy_dev develop dev-api", "deploy_prod develop prod-api")]
    [Arguments("Test", "Latest", "latest test_latest", "latest latest_latest")]
    [Arguments("Demo", "Demonstration", "deploy_demo", "deploy_demonstration")]
    [Arguments("Prod", "Test", "Prod-Test", "Test-Test")]
    public async Task A_copy_puts_the_new_environment_in_the_names_that_held_the_old(string from, string to, string text, string expected)
    {
        await Assert.That(DeploymentsForm.ReplaceEnvironment(text, from, to)).IsEqualTo(expected);
    }
}
