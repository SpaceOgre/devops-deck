using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// An environment renamed in the form is renamed in every target, deploy mode and the release's production environment
/// that named it, as one change the unsaved bar describes; one removed that deploy settings use asks first. The JSON view
/// stays literal.
/// </summary>
public class EnvironmentRenameTests
{
    [Test]
    public async Task A_rename_carries_to_every_place_that_named_the_environment_and_the_bar_says_where()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        // Typed a letter at a time, through another environment's name on the way.
        foreach (var typed in new[] { "P", "Pr", "Pro", "Prod", "Prodx", "Staging" })
        {
            form.Rows[0].Name = typed;
        }

        await Assert.That(draft.Problems).IsEmpty();
        var deployments = draft.Profile!.Deployments!;
        await Assert.That(deployments.Targets!.Select(t => $"{t.App}/{t.Environment}"))
            .IsEquivalentTo(["orders-api/Staging", "orders-api/Prod", "web/Staging", "web/Demo"], CollectionOrdering.Matching);
        await Assert.That(deployments.Deploy!.Modes![0].Environments!).IsEquivalentTo(["Staging", "Prod"], CollectionOrdering.Matching);
        await Assert.That(deployments.Deploy.Modes[1].Environments!).IsEquivalentTo(["Prod"]);
        await Assert.That(form.Rows[0].RenameNote).IsEqualTo("Renamed in 2 targets and 1 deploy mode too.");
        await Assert.That(ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs))
            .IsEquivalentTo(["Test renamed to Staging in 2 targets and 1 deploy mode"]);

        // Back to its own name: nothing changed.
        form.Rows[0].Name = "Test";
        await Assert.That(ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs)).IsEmpty();
        await Assert.That(form.Rows[0].RenameNote).IsNull();
    }

    [Test]
    public async Task A_rename_onto_another_environments_name_carries_nothing_and_a_reload_does_not_lose_whose_targets_are_whose()
    {
        // Case A: Test is renamed to Prod (another environment's name), another form's change reloads this one, then the
        // real Prod is renamed to Production. Each keeps its own targets, modes and production setting.
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);
        foreach (var typed in new[] { "P", "Pr", "Pro", "Prod" })
        {
            form.Rows[0].Name = typed;
        }

        await Assert.That(form.Rows[0].RenameNote).IsEqualTo("2 targets and 1 deploy mode still name Pro: Prod is another environment's name or used elsewhere. They take the name once it is unique.");
        draft.Edit(sender: null, root => root["name"] = "Changed elsewhere");
        await Assert.That(form.Rows[0].Name).IsEqualTo("Prod");

        foreach (var typed in new[] { "Produ", "Product", "Production" })
        {
            form.Rows[1].Name = typed;
        }

        var root = draft.Root!;
        await Assert.That(Targets(root)).IsEquivalentTo(["orders-api/Prod", "orders-api/Production", "web/Prod", "web/Demo"], CollectionOrdering.Matching);
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![0]!["environments"]!.ToJsonString()).IsEqualTo("""["Prod","Production"]""");
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![1]!["environments"]!.ToJsonString()).IsEqualTo("""["Production"]""");
        await Assert.That((string)root["release"]!["productionEnvironment"]!).IsEqualTo("Production");
        await Assert.That(form.Rows[0].RenameNote).IsEqualTo("Renamed in 2 targets and 1 deploy mode too.");
        await Assert.That(form.Rows[1].RenameNote).IsEqualTo("Renamed in 1 target, 2 deploy modes and the release's production environment too.");
    }

    [Test]
    public async Task Two_environments_swap_names_and_each_keeps_its_own_targets()
    {
        // Case B, no reload: Test to Prod, then Prod to Test, each set at once.
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        form.Rows[0].Name = "Prod";
        await Assert.That(Targets(draft.Root!)).IsEquivalentTo(["orders-api/Test", "orders-api/Prod", "web/Test", "web/Demo"], CollectionOrdering.Matching);
        form.Rows[1].Name = "Test";

        var root = draft.Root!;
        await Assert.That(Targets(root)).IsEquivalentTo(["orders-api/Prod", "orders-api/Test", "web/Prod", "web/Demo"], CollectionOrdering.Matching);
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![0]!["environments"]!.ToJsonString()).IsEqualTo("""["Prod","Test"]""");
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![1]!["environments"]!.ToJsonString()).IsEqualTo("""["Test"]""");
        await Assert.That((string)root["release"]!["productionEnvironment"]!).IsEqualTo("Test");
    }

    [Test]
    public async Task A_swap_typed_a_letter_at_a_time_across_a_reload_keeps_each_environments_targets()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);
        foreach (var typed in new[] { "P", "Pr", "Pro", "Prod" })
        {
            form.Rows[0].Name = typed;
        }

        draft.Edit(sender: null, root => root["name"] = "Reloaded");
        foreach (var typed in new[] { "T", "Te", "Tes", "Test" })
        {
            form.Rows[1].Name = typed;
        }

        await Assert.That(Targets(draft.Root!)).IsEquivalentTo(["orders-api/Prod", "orders-api/Test", "web/Prod", "web/Demo"], CollectionOrdering.Matching);
        await Assert.That((string)draft.Root!["release"]!["productionEnvironment"]!).IsEqualTo("Test");
        await Assert.That(form.Rows.Select(r => r.RenameNote)).IsEquivalentTo(
            ["Renamed in 2 targets and 1 deploy mode too.", "Renamed in 1 target, 2 deploy modes and the release's production environment too.", null],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task Removing_one_of_two_environments_of_the_same_name_takes_none_of_the_targets()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full.Replace("{ \"name\": \"Demo\" }", "{ \"name\": \"Prod\" }", StringComparison.Ordinal));
        using var form = new EnvironmentsForm(draft);

        form.Rows[2].RemoveCommand.Execute(null);

        await Assert.That(form.RemovalQuestion).IsNull();
        await Assert.That(Targets(draft.Root!)).Contains("orders-api/Prod");
    }

    [Test]
    public async Task The_bar_says_a_rename_only_for_what_the_rename_did()
    {
        // Point 10: removing Demo and adding another environment in its place is no rename: the removed targets are said.
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);
        form.Rows[2].RemoveCommand.Execute(null);
        form.ConfirmRemoval();
        form.Add();

        var changes = ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs);

        await Assert.That(changes).DoesNotContain(c => c.Contains("renamed", StringComparison.Ordinal));
        await Assert.That(changes).Contains("1 environment added");
        await Assert.That(changes).Contains("1 environment removed");
        await Assert.That(changes).Contains("Deployments changed");
    }

    private static List<string> Targets(System.Text.Json.Nodes.JsonObject root) =>
        [.. root["deployments"]!["targets"]!.AsArray().Select(t => $"{(string)t!["app"]!}/{(string)t["environment"]!}")];

    [Test]
    public async Task The_production_environment_follows_a_rename_too()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        form.Rows[1].Name = "Production";

        await Assert.That(draft.Profile!.Release!.ProductionEnvironment).IsEqualTo("Production");
        await Assert.That(ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs))
            .IsEquivalentTo(["Prod renamed to Production in 1 target, 2 deploy modes and the release's production environment"]);
    }

    [Test]
    public async Task A_rename_and_another_change_to_the_same_environment_are_both_said()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        form.Rows[2].Name = "Training";
        form.Rows[2].Production = true;

        await Assert.That(ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs))
            .IsEquivalentTo(["1 environment changed", "Demo renamed to Training in 1 target"], CollectionOrdering.Any);
    }

    [Test]
    public async Task In_the_json_a_rename_is_literal_and_the_targets_keep_the_old_name()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        draft.SetText(draft.Text.Replace("{ \"name\": \"Demo\" }", "{ \"name\": \"Training\" }", StringComparison.Ordinal));

        await Assert.That(form.Rows[2].Name).IsEqualTo("Training");
        await Assert.That(draft.Text).Contains("\"environment\": \"Demo\"");
        await Assert.That(draft.CanApply).IsFalse();
    }

    [Test]
    public async Task Removing_an_environment_that_targets_use_asks_and_cancel_keeps_everything()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        form.Rows[1].RemoveCommand.Execute(null);

        await Assert.That(form.RemovalQuestion).StartsWith("Prod is used by 1 target, 2 deploy modes and the release's production environment.");
        await Assert.That(form.RemovalQuestion).EndsWith("The Hotfix mode deploys only to Prod: it is then kept with no environment, and Deploy offers it nowhere until one is ticked.");
        await Assert.That(form.RemovalConfirmText).IsEqualTo("Remove Prod and 1 target, 2 deploy modes and the release's production environment");
        await Assert.That(draft.IsDirty).IsFalse();

        form.CancelRemoval();
        await Assert.That(form.RemovalQuestion).IsNull();
        await Assert.That(form.Rows).Count().IsEqualTo(3);
        await Assert.That(draft.IsDirty).IsFalse();
    }

    [Test]
    public async Task Confirming_removes_the_environment_its_targets_and_its_mentions_in_one_change()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);
        var changes = 0;
        draft.Changed += (_, _) => changes++;

        form.Rows[1].RemoveCommand.Execute(null);
        form.ConfirmRemoval();

        await Assert.That(changes).IsEqualTo(1);
        await Assert.That(form.Rows.Select(r => r.Name)).IsEquivalentTo(["Test", "Demo"], CollectionOrdering.Matching);
        var root = draft.Root!;
        await Assert.That(root["deployments"]!["targets"]!.AsArray().Select(t => (string)t!["environment"]!)).IsEquivalentTo(["Test", "Test", "Demo"], CollectionOrdering.Matching);
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![0]!["environments"]!.ToJsonString()).IsEqualTo("""["Test"]""");
        // Hotfix deployed only to Prod: it keeps an empty list (nowhere), as the question said, never every environment.
        await Assert.That(root["deployments"]!["deploy"]!["modes"]![1]!["environments"]!.ToJsonString()).IsEqualTo("[]");
        await Assert.That(root["release"]!.AsObject().ContainsKey("productionEnvironment")).IsFalse();
        await Assert.That(ProfileChanges.Describe(DeploymentsFormTests.Full, draft.Text, draft.Renames.Pairs)).Contains("1 environment removed");
    }

    [Test]
    public async Task An_environment_nothing_names_is_removed_without_asking()
    {
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new EnvironmentsForm(draft);

        form.Add();
        form.Rows[3].RemoveCommand.Execute(null);

        await Assert.That(form.RemovalQuestion).IsNull();
        await Assert.That(form.Rows).Count().IsEqualTo(3);
    }

    [Test]
    public async Task The_places_are_found_ignoring_case_and_described_in_words()
    {
        var root = ProfileDocument.TryParse(DeploymentsFormTests.Full)!;

        var test = EnvironmentReferences.Find(root, " test ");
        await Assert.That(test.Select(r => r.Kind)).IsEquivalentTo(
            [EnvironmentReferenceKind.Target, EnvironmentReferenceKind.Target, EnvironmentReferenceKind.DeployMode], CollectionOrdering.Any);
        await Assert.That(EnvironmentReferences.Describe(test)).IsEqualTo("2 targets and 1 deploy mode");
        await Assert.That(EnvironmentReferences.Describe(EnvironmentReferences.Find(root, "Nowhere"))).IsEmpty();
        await Assert.That(EnvironmentReferences.Find(root, "")).IsEmpty();
    }
}
