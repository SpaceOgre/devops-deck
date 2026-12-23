using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// The Deployments form's newer properties: a target's <c>when</c> as alternatives (or), parameter defaults per pipeline,
/// a deploy mode's own parts, and apps deployed with their own pipeline (<c>deployments.appDeploys</c>): each shows,
/// writes what the reader reads, goes back to the older form when it can, follows renames, and keeps what the form does
/// not know.
/// </summary>
public class DeploymentsFormAlternativesTests
{
    /// <summary>Every newer property, with one the form does not know in each new entry.</summary>
    internal const string Full = """
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "environments": [ { "name": "Test" }, { "name": "Prod", "production": true } ],
          "deployments": {
            "targets": [
              { "app": "orders-api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test", "when": [ { "deployApi": "true" }, { "mode": "docs" } ] },
              { "app": "orders-api", "environment": "Prod", "pipelines": [51, 53], "stage": "deploy_prod", "when": { "deployApi": "true" } },
              { "app": "indexer", "environment": "Test", "pipelines": [54], "stage": "deploy_test" },
              { "app": "indexer", "environment": "Prod", "pipelines": [54], "stage": "deploy_prod" }
            ],
            "parameterDefaults": { "deployApi": "true", "deployWeb": "true" },
            "pipelineParameterDefaults": [ { "pipeline": 53, "parameters": { "deployWeb": "false" }, "note": "kept" } ],
            "deploy": {
              "pipeline": 51,
              "modes": [
                { "name": "Release", "ref": "tag", "environments": ["Test", "Prod"] },
                { "name": "Docs", "ref": "tag", "parameters": { "mode": "docs" }, "environments": ["Test"], "parts": [ { "parameter": "apiReference", "label": "API reference" } ] }
              ],
              "parts": [ { "parameter": "deployApi", "label": "API" }, { "parameter": "deployWeb", "label": "Web" } ]
            },
            "appDeploys": [
              { "app": "indexer", "pipeline": 54, "environments": ["Test", "Prod"], "note": "kept",
                "redeploy": { "pipeline": 55, "environmentParameter": "environment", "sourceRunParameter": "redeployOf" } }
            ]
          }
        }
        """;

    [Test]
    public async Task Every_newer_property_shows_in_the_form()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        await Assert.That(draft.Problems).IsEmpty();
        var when = form.Slots[0].Target!.When;
        await Assert.That(when.HasAlternatives).IsTrue();
        await Assert.That(when.Groups.Select(g => string.Join(",", g.Parameters.Rows.Select(r => $"{r.Name}={r.Value}"))))
            .IsEquivalentTo(["deployApi=true", "mode=docs"], CollectionOrdering.Matching);
        await Assert.That(when.Groups.All(g => g.CanRemove)).IsTrue();
        var prod = form.Slots[1].Target!.When;
        await Assert.That(prod.HasAlternatives).IsFalse();
        await Assert.That(prod.Groups.Single().CanRemove).IsFalse();

        await Assert.That(form.PipelineDefaults.Single().Pipeline.Text).IsEqualTo("53");
        await Assert.That(form.PipelineDefaults[0].Parameters.Rows.Select(r => $"{r.Name}={r.Value}")).IsEquivalentTo(["deployWeb=false"]);

        await Assert.That(form.Deploy.Modes[0].HasOwnParts).IsFalse();
        await Assert.That(form.Deploy.Modes[1].HasOwnParts).IsTrue();
        await Assert.That(form.Deploy.Modes[1].Parts.Rows.Select(r => r.Parameter)).IsEquivalentTo(["apiReference"]);

        var entry = form.AppDeploys.Entries.Single();
        await Assert.That((entry.App, entry.Pipeline.Text, entry.EveryEnvironment)).IsEqualTo(("indexer", "54", false));
        await Assert.That(entry.Environments.Where(e => e.IsIncluded).Select(e => e.Name)).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        await Assert.That(entry.Redeploy.IsOn).IsTrue();
        await Assert.That(entry.Redeploy.EnvironmentParameter).IsEqualTo("environment");
        await Assert.That(entry.KeptNote).IsNotNull();

        // Each app shows how it is deployed on its own Targets page; the Deploy tab has none of it.
        await Assert.That(form.SelectedDeploy!.HasEntry).IsFalse();
        await Assert.That(form.SelectedDeploy.Method.Own).IsFalse();
        form.SelectApp("indexer");
        await Assert.That(form.SelectedDeploy!.Entry).IsSameReferenceAs(entry);
        await Assert.That(form.SelectedDeploy.Method.Own).IsTrue();
        await Assert.That(form.SelectedDeploy.MoreNote).IsNull();
        await Assert.That(form.AppDeploys.UnshownNote).IsNull();
    }

    [Test]
    public async Task A_target_without_conditions_shows_one_line_until_a_condition_is_added()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        form.SelectApp("indexer");

        var when = form.Slots[0].Target!.When;
        await Assert.That(when.HasNoConditions).IsTrue();
        when.AddCondition();
        await Assert.That(when.HasConditions).IsTrue();
        await Assert.That(when.Groups[0].Title).IsEqualTo("Counts a run when");
        when.Groups[0].Parameters.Rows[0].Name = "deployApi";
        when.Groups[0].Parameters.Rows[0].Value = "true";
        await Assert.That(draft.Profile!.Deployments!.Targets![2].When!.Single()["deployApi"]).IsEqualTo("true");

        form.Slots[0].Target!.When.AddAlternative();
        await Assert.That(form.Slots[0].Target!.When.Groups[1].Title).IsEqualTo("or when");
    }

    [Test]
    public async Task The_deploy_tab_opens_one_mode_and_keeps_it_through_edits_moves_and_additions()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        var deploy = form.Deploy;

        await Assert.That(deploy.SelectedMode).IsSameReferenceAs(deploy.Modes[0]);
        await Assert.That(deploy.Modes.Select(m => m.Summary))
            .IsEquivalentTo(["version → Test, Prod", "version → Test · own parts"], CollectionOrdering.Matching);

        deploy.Modes[1].Select();
        await Assert.That(deploy.SelectedMode!.Name).IsEqualTo("Docs");
        await Assert.That(deploy.Modes[0].IsSelected).IsFalse();

        // A structural change reads the draft again: the same place stays open.
        deploy.SelectedMode.UseSharedParts();
        await Assert.That(form.Deploy.SelectedMode!.Name).IsEqualTo("Docs");

        // Moved up, it stays open at its new place; an added mode opens.
        form.Deploy.SelectedMode.MoveUp();
        await Assert.That(form.Deploy.SelectedMode!.Name).IsEqualTo("Docs");
        await Assert.That(form.Deploy.SelectedMode.Index).IsEqualTo(0);
        form.Deploy.AddMode();
        await Assert.That(form.Deploy.SelectedMode!.Name).IsEqualTo("New mode");

        // A problem in a closed mode marks its row.
        await Assert.That(form.Deploy.SelectMode("Release")).IsTrue();
        form.Deploy.Modes[2].Name = string.Empty;
        await Assert.That(form.Deploy.Modes[2].HasProblem).IsTrue();
    }

    [Test]
    public async Task An_alternative_writes_a_list_and_removing_it_writes_the_one_map_again()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.Slots[1].Target!.When.AddAlternative();
        var when = form.Slots[1].Target!.When;
        await Assert.That(when.Groups.Count).IsEqualTo(2);
        when.Groups[1].Parameters.Add();
        when = form.Slots[1].Target!.When;
        when.Groups[1].Parameters.Rows[0].Name = "deployWeb";
        when.Groups[1].Parameters.Rows[0].Value = "true";

        var prod = draft.Profile!.Deployments!.Targets![1];
        await Assert.That(prod.When!.Select(g => string.Join(",", g.Select(p => $"{p.Key}={p.Value}"))))
            .IsEquivalentTo(["deployApi=true", "deployWeb=true"], CollectionOrdering.Matching);
        await Assert.That(draft.Root!["deployments"]!["targets"]![1]!["when"]).IsTypeOf<System.Text.Json.Nodes.JsonArray>();

        // Removing the second group writes the map form, as the profile had it.
        form.Slots[1].Target!.When.Groups[1].Remove();
        await Assert.That(form.Slots[1].Target!.When.HasAlternatives).IsFalse();
        await Assert.That(ProfileDocument.SameContent(draft.Text, Full)).IsTrue();

        // The first of two groups removed: the other stays, as one map.
        form.Slots[0].Target!.When.Groups[0].Remove();
        await Assert.That(draft.Profile!.Deployments!.Targets![0].When!.Single().Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["mode=docs"]);
        await Assert.That(draft.Root!["deployments"]!["targets"]![0]!["when"]).IsTypeOf<System.Text.Json.Nodes.JsonObject>();
    }

    [Test]
    public async Task Pipeline_defaults_are_added_written_and_removed_keeping_what_the_form_does_not_know()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.PipelineDefaults[0].Parameters.Add();
        form.PipelineDefaults[0].Parameters.Rows[1].Name = "includeDocs";
        form.PipelineDefaults[0].Parameters.Rows[1].Value = "false";
        form.AddPipelineDefaults();
        form.PipelineDefaults[1].Pipeline.Text = "51";
        form.PipelineDefaults[1].Parameters.Add();
        form.PipelineDefaults[1].Parameters.Rows[0].Name = "deployWeb";
        form.PipelineDefaults[1].Parameters.Rows[0].Value = "true";

        var settings = draft.Profile!.Deployments!;
        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(settings.PipelineParameterDefaults!.Select(d => d.Pipeline)).IsEquivalentTo([53, 51], CollectionOrdering.Matching);
        await Assert.That(settings.DefaultsFor(53)!.Select(p => $"{p.Key}={p.Value}"))
            .IsEquivalentTo(["deployApi=true", "deployWeb=false", "includeDocs=false"], CollectionOrdering.Any);
        await Assert.That(settings.DefaultsFor(99)!.Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["deployApi=true", "deployWeb=true"], CollectionOrdering.Any);
        await Assert.That(draft.Text).Contains("\"note\": \"kept\"");

        // A pipeline named twice is a problem beside the field.
        form.PipelineDefaults[1].Pipeline.Text = "53";
        await Assert.That(form.PipelineDefaults[1].PipelineError).IsNotNull();

        form.PipelineDefaults[1].Remove();
        form.PipelineDefaults[0].Remove();
        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Profile!.Deployments!.PipelineParameterDefaults).IsNull();
        await Assert.That(draft.Root!["deployments"]!.AsObject().ContainsKey("pipelineParameterDefaults")).IsFalse();
    }

    [Test]
    public async Task A_mode_takes_its_own_parts_from_the_shared_ones_and_goes_back_to_them()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.Deploy.Modes[0].UseOwnParts();
        var release = draft.Profile!.Deployments!.Deploy!.Modes![0];
        await Assert.That(release.Parts!.Select(p => p.Parameter)).IsEquivalentTo(["deployApi", "deployWeb"], CollectionOrdering.Matching);
        await Assert.That(form.Deploy.Modes[0].HasOwnParts).IsTrue();

        // Its own list changes without the shared one.
        form.Deploy.Modes[0].Parts.Rows[1].Remove();
        var deploy = draft.Profile!.Deployments!.Deploy!;
        await Assert.That(deploy.PartsOf(deploy.Modes![0]).Select(p => p.Parameter)).IsEquivalentTo(["deployApi"]);
        await Assert.That(deploy.Parts!.Select(p => p.Parameter)).IsEquivalentTo(["deployApi", "deployWeb"], CollectionOrdering.Matching);

        // Emptied, it stays its own (no parts), never the shared list by accident.
        form.Deploy.Modes[0].Parts.Rows[0].Remove();
        deploy = draft.Profile!.Deployments!.Deploy!;
        await Assert.That(deploy.Modes![0].Parts).IsNotNull();
        await Assert.That(deploy.PartsOf(deploy.Modes[0])).IsEmpty();

        form.Deploy.Modes[0].UseSharedParts();
        await Assert.That(form.Deploy.Modes[0].HasOwnParts).IsFalse();
        await Assert.That(ProfileDocument.SameContent(draft.Text, Full)).IsTrue();
    }

    [Test]
    public async Task An_app_deploy_is_added_and_written_and_its_problems_stand_beside_its_fields()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        // The app's "Deployed with" back to the Deploy tab's pipeline takes its entry away.
        form.SelectApp("indexer");
        form.SelectedDeploy!.Method = DeployMethod.All[0];
        await Assert.That(form.AppDeploys.IsEmpty).IsTrue();
        await Assert.That(form.SelectedDeploy!.HasEntry).IsFalse();
        await Assert.That(draft.Root!["deployments"]!.AsObject().ContainsKey("appDeploys")).IsFalse();

        // Its own pipeline again: an entry for that app, everywhere it has a target, the pipeline still to pick.
        form.SelectedDeploy.Method = DeployMethod.All[1];
        var entry = form.SelectedDeploy!.Entry!;
        await Assert.That(entry.App).IsEqualTo("indexer");
        await Assert.That(entry.EveryEnvironment).IsTrue();
        await Assert.That(entry.Environments.Select(e => e.Name)).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        await Assert.That(entry.PipelineError).IsNotNull();
        await Assert.That(form.SelectedApp!.HasProblem).IsTrue();
        entry.Pipeline.Text = "54";
        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys!.Single()).IsEqualTo(new AppDeploySettings("indexer", 54));

        // Only some: the list starts with every one ticked, then Test alone is written; Everywhere drops it again.
        entry.OnlySome();
        entry.Environments.Single(e => e.Name == "Prod").IsIncluded = false;
        await Assert.That(draft.Profile!.Deployments!.AppDeploys![0].Environments).IsEquivalentTo(["Test"]);
        entry.Everywhere();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys![0].Environments).IsNull();

        // Redeploy on starts with what the reader needs.
        entry.Redeploy.IsOn = true;
        await Assert.That(draft.Profile!.Deployments!.AppDeploys![0].Redeploy).IsNotNull();
        await Assert.That(form.SelectedDeploy!.Entry!.Redeploy.PipelineError).IsNotNull();

        // An entry for an app with no targets is not shown with any app, and the Targets page says so.
        form.AppDeploys.Entries[0].Redeploy.IsOn = false;
        form.AppDeploys.Entries[0].App = "nowhere";
        await Assert.That(form.AppDeploys.Entries[0].AppError).IsNotNull();
        draft.Root!["deployments"]!["appDeploys"]![0]!["app"] = "nowhere";
        using var again = new DeploymentsForm(draft);
        await Assert.That(again.AppDeploys.UnshownNote!).Contains("nowhere");
    }

    [Test]
    public async Task Renaming_an_app_reaches_its_own_pipeline_entry_and_removing_it_asks_and_takes_it()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);

        form.SelectApp("indexer");
        foreach (var typed in new[] { "i", "in", "index", "search-indexer" })
        {
            form.SelectedApp!.Name = typed;
        }

        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys!.Single().App).IsEqualTo("search-indexer");

        form.SelectedApp!.RemoveCommand.Execute(null);
        await Assert.That(form.RemovalQuestion).IsEqualTo("Remove search-indexer, its 2 targets and its own-pipeline Deploy?");
        form.ConfirmRemoveApp();
        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Root!["deployments"]!.AsObject().ContainsKey("appDeploys")).IsFalse();
    }

    [Test]
    public async Task An_environment_rename_reaches_the_app_deploys_and_the_bar_counts_them()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new EnvironmentsForm(draft);

        form.Rows[0].Name = "Staging";

        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys![0].Environments).IsEquivalentTo(["Staging", "Prod"], CollectionOrdering.Matching);
        await Assert.That(draft.Profile.Deployments.Deploy!.Modes![1].Environments).IsEquivalentTo(["Staging"]);
        await Assert.That(form.Rows[0].RenameNote).IsEqualTo("Renamed in 2 targets, 2 deploy modes and 1 app deploy too.");
        await Assert.That(ProfileChanges.Describe(Full, draft.Text, draft.Renames.Pairs))
            .IsEquivalentTo(["Test renamed to Staging in 2 targets, 2 deploy modes and 1 app deploy"]);
    }

    [Test]
    public async Task Removing_an_environment_an_app_deploy_lists_alone_asks_and_says_so()
    {
        const string json = """
            {
              "organizationUrl": "https://dev.azure.com/sample-org",
              "environments": [ { "name": "Test" }, { "name": "Prod" } ],
              "deployments": {
                "targets": [ { "app": "indexer", "environment": "Prod", "pipelines": [54], "stage": "deploy_prod" } ],
                "appDeploys": [ { "app": "indexer", "pipeline": 54, "environments": ["Test"] } ]
              }
            }
            """;
        var draft = ProfileSamples.Draft(json);
        using var form = new EnvironmentsForm(draft);

        form.Rows[0].RemoveCommand.Execute(null);

        await Assert.That(form.RemovalQuestion!).Contains("indexer's own pipeline deploys only to Test");
        form.ConfirmRemoval();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys![0].Environments).IsEmpty();
    }

    // A rename typed since the form read the draft counts when "Deployed with" changes.
    [Test]
    public async Task Deployed_with_after_a_rename_writes_and_removes_under_the_new_name()
    {
        var draft = ProfileSamples.Draft(Full);
        using var form = new DeploymentsForm(draft);
        form.SelectApp("indexer");
        var choice = form.SelectedDeploy!;

        form.SelectedApp!.Name = "search-indexer";
        choice.Method = DeployMethod.All[0];
        await Assert.That(draft.Profile!.Deployments!.AppDeploys).IsNull();

        form.SelectedDeploy!.Method = DeployMethod.All[1];
        await Assert.That(draft.Profile!.Deployments!.AppDeploys!.Single().App).IsEqualTo("search-indexer");
        await Assert.That(draft.Problems.Where(p => p.Path.StartsWith("deployments.appDeploys[0].app", StringComparison.Ordinal))).IsEmpty();
    }

    // Removing the environment of an app's last target takes its own-pipeline Deploy with it, and says so.
    [Test]
    public async Task Removing_the_environment_of_an_apps_last_target_takes_its_app_deploy_and_says_so()
    {
        const string json = """
            {
              "organizationUrl": "https://dev.azure.com/sample-org",
              "environments": [ { "name": "Test" }, { "name": "Prod" } ],
              "deployments": {
                "targets": [
                  { "app": "tool", "environment": "Test", "pipelines": [54], "stage": "deploy_test" },
                  { "app": "web", "environment": "Prod", "pipelines": [50], "stage": "deploy_prod" }
                ],
                "appDeploys": [ { "app": "tool", "pipeline": 54 } ]
              }
            }
            """;
        var draft = ProfileSamples.Draft(json);
        using var form = new EnvironmentsForm(draft);

        form.Rows[0].RemoveCommand.Execute(null);
        await Assert.That(form.RemovalQuestion!).Contains("tool has no other target: its own-pipeline Deploy goes too.");
        form.ConfirmRemoval();

        await Assert.That(draft.Problems).IsEmpty();
        await Assert.That(draft.Profile!.Deployments!.AppDeploys).IsNull();
        await Assert.That(ProfileChanges.Describe(json, draft.Text)).Contains("tool's own-pipeline Deploy removed");
    }

    // An app with two entries says both go before "Deployed with" removes them, and the bar counts them.
    [Test]
    public async Task Deployed_with_back_to_the_deploy_tab_names_every_entry_it_removes()
    {
        var json = Full.Replace(
            "\"environments\": [\"Test\", \"Prod\"], \"note\": \"kept\",",
            "\"environments\": [\"Test\"], \"note\": \"kept\",",
            StringComparison.Ordinal).Replace(
            "\"appDeploys\": [",
            "\"appDeploys\": [ { \"app\": \"indexer\", \"pipeline\": 54, \"environments\": [\"Prod\"] },",
            StringComparison.Ordinal);
        var draft = ProfileSamples.Draft(json);
        await Assert.That(draft.Problems).IsEmpty();
        using var form = new DeploymentsForm(draft);
        form.SelectApp("indexer");

        await Assert.That(form.SelectedDeploy!.Count).IsEqualTo(2);
        await Assert.That(form.SelectedDeploy.MoreNote!).Contains("Choosing the Deploy tab's pipeline removes all 2.");
        form.SelectedDeploy.Method = DeployMethod.All[0];

        await Assert.That(draft.Profile!.Deployments!.AppDeploys).IsNull();
        await Assert.That(ProfileChanges.Describe(json, draft.Text)).Contains("2 own-pipeline Deploys of indexer removed");
    }

    // "When": [] is refused, and the problem shows although no condition does.
    [Test]
    public async Task An_empty_when_list_shows_its_problem_with_no_condition_shown()
    {
        var draft = ProfileSamples.Draft(Full.Replace("\"when\": { \"deployApi\": \"true\" }", "\"when\": []", StringComparison.Ordinal));
        using var form = new DeploymentsForm(draft);

        var when = form.Slots[1].Target!.When;
        await Assert.That(when.HasNoConditions).IsTrue();
        await Assert.That(when.Error!).Contains("is an empty list");

        // Adding a condition writes the one map, and the problem goes.
        when.AddCondition();
        when.Groups[0].Parameters.Rows[0].Name = "deployApi";
        when.Groups[0].Parameters.Rows[0].Value = "true";
        await Assert.That(draft.Problems).IsEmpty();
    }
}
