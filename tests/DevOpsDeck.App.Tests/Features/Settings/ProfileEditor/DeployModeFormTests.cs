using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>A deploy mode in the form: a plain branch name under "Queued at", and modes that send the same run.</summary>
public class DeployModeFormTests
{
    private static string Profile(string modes, string parts = "") => $$"""
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "project": "Sample Project",
          "team": "Sample Project Team",
          "environments": [ { "name": "Test" }, { "name": "Prod", "production": true } ],
          "deployments": {
            "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "deploy_test" } ],
            "deploy": { "pipeline": 51, "modes": [ {{modes}} ]{{parts}} }
          }
        }
        """;

    [Test]
    public async Task A_plain_branch_name_is_that_branch_and_shows_as_its_ref_once_left()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Main", "ref": "tag" }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];

        mode.From = DeployFrom.Always;
        mode.Ref = "main";

        // Apply is never held by a name that only waits to be left.
        await Assert.That(mode.RefError).IsNull();
        await Assert.That(draft.Profile!.Deployments!.Deploy!.Modes![0].Ref).IsEqualTo("refs/heads/main");
        await Assert.That(mode.Ref).IsEqualTo("main");

        mode.CommitRef();
        await Assert.That(mode.Ref).IsEqualTo("refs/heads/main");
    }

    [Test]
    [Arguments("release/2.1", "refs/heads/release/2.1")]
    [Arguments(" refs/tags/v1.0.0 ", "refs/tags/v1.0.0")]
    [Arguments("refs/heads/main", "refs/heads/main")]
    public async Task What_the_field_holds_once_left(string typed, string held)
    {
        using var form = new DeploymentsForm(ProfileSamples.Draft(Profile("""{ "name": "Main", "ref": "tag" }""")));
        var mode = form.Deploy.Modes[0];
        mode.From = DeployFrom.Always;
        mode.Ref = typed;
        mode.CommitRef();

        await Assert.That(mode.Ref).IsEqualTo(held);
    }

    [Test]
    public async Task An_empty_field_says_what_to_write_and_the_json_keeps_its_rule()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Main", "ref": "tag" }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];
        mode.From = DeployFrom.Always;

        await Assert.That(mode.RefError).IsEqualTo("Write a branch, such as main, or choose a version above.");
        await Assert.That(draft.CanApply).IsFalse();

        // Edit as JSON: a plain name is not a ref there.
        var json = ProfileSamples.Draft(Profile("""{ "name": "Main", "ref": "main" }"""));
        await Assert.That(json.FirstProblem!.Message).Contains("\"ref\": \"tag\" (the version chosen), \"branch\" (a branch chosen), \"any\" (either) or a full ref");
    }

    [Test]
    public async Task Each_choice_writes_its_ref_and_only_a_mode_with_branches_has_them()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "tag", "environments": ["Test"], "note": "kept" }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];
        DeployMode Written() => draft.Profile!.Deployments!.Deploy!.Modes![0];
        await Assert.That(mode.From).IsEqualTo(DeployFrom.Version);
        await Assert.That(mode.OffersBranches).IsFalse();

        // The first time: the main branch, suggested first.
        mode.From = DeployFrom.Branch;
        await Assert.That(Written().Ref).IsEqualTo("branch");
        await Assert.That(Written().Branches!).IsEquivalentTo(["main"]);
        await Assert.That(Written().DefaultBranch).IsEqualTo("main");
        await Assert.That(mode.Summary).IsEqualTo("a branch → Test");
        await Assert.That(mode.AddMatches.Select(m => m.Value)).IsEquivalentTo(["release/*", "feature/*", "hotfix/*", "*"], CollectionOrdering.Matching);

        mode.AddText = " refs/heads/feature/* ";
        mode.AddBranch();
        await Assert.That(mode.AddText).IsEmpty();
        await Assert.That(Written().Branches!).IsEquivalentTo(["main", "feature/*"], CollectionOrdering.Matching);
        mode.AddText = "main";
        mode.AddBranch();
        await Assert.That(mode.AllowedBranches.Count).IsEqualTo(2);
        await Assert.That(mode.DefaultMatches.Select(m => m.Value)).IsEquivalentTo(["main"]);

        mode.From = DeployFrom.Either;
        await Assert.That(Written().Ref).IsEqualTo("any");
        await Assert.That(Written().Branches!.Count).IsEqualTo(2);
        await Assert.That(mode.Summary).IsEqualTo("version or branch → Test");

        // Back to versions: the branches go from the file, and come back with the choice.
        mode.From = DeployFrom.Version;
        await Assert.That(draft.Text).DoesNotContain("ranch");
        await Assert.That(draft.Text).Contains("\"note\": \"kept\"");
        await Assert.That(ProfileDocument.SameContent(draft.Text, draft.AppliedText)).IsTrue();
        mode.From = DeployFrom.Branch;
        await Assert.That(Written().Branches!).IsEquivalentTo(["main", "feature/*"], CollectionOrdering.Matching);
        await Assert.That(draft.Problems).IsEmpty();
    }

    [Test]
    public async Task A_mode_that_always_deployed_one_branch_starts_by_allowing_it()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Try", "ref": "refs/heads/develop", "environments": ["Test"] }"""));
        using var form = new DeploymentsForm(draft);

        form.Deploy.Modes[0].From = DeployFrom.Branch;

        await Assert.That(draft.Profile!.Deployments!.Deploy!.Modes![0].Branches!).IsEquivalentTo(["develop"]);
        await Assert.That(form.Deploy.Modes[0].DefaultBranch).IsEqualTo("develop");
    }

    [Test]
    public async Task What_is_wrong_with_the_branches_is_said_at_the_field()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "branch", "branches": ["main"], "defaultBranch": "main", "environments": ["Test"] }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];
        await Assert.That(mode.From).IsEqualTo(DeployFrom.Branch);
        await Assert.That(draft.IsDirty).IsFalse();

        mode.AddText = "my branch";
        mode.AddBranch();
        await Assert.That(mode.AddError!).StartsWith("my branch cannot be a branch's name");
        await Assert.That(mode.AllowedBranches.Count).IsEqualTo(1);
        mode.AddText = "feature/*";
        await Assert.That(mode.AddError).IsNull();
        mode.AddBranch();

        mode.AllowedBranches[0].Remove.Execute(null);
        await Assert.That(mode.DefaultBranchError).IsEqualTo("main is not one of the allowed branches: allow it above, or suggest another.");
        await Assert.That(mode.HasProblem).IsTrue();
        await Assert.That(draft.CanApply).IsFalse();
        mode.DefaultBranch = "refs/heads/feature/a";
        await Assert.That(mode.DefaultBranchError).IsNull();
        await Assert.That(draft.Profile!.Deployments!.Deploy!.Modes![0].DefaultBranch).IsEqualTo("feature/a");
        mode.DefaultBranch = string.Empty;
        await Assert.That(draft.Text).DoesNotContain("defaultBranch");

        mode.AllowedBranches[0].Remove.Execute(null);
        await Assert.That(mode.BranchesError).IsEqualTo("Add at least one branch this mode allows, such as main or feature/*.");

        using var bad = new DeploymentsForm(ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "any", "branches": ["refs/heads/x"] }""")));
        await Assert.That(bad.Deploy.Modes[0].BranchesError!).StartsWith("\"refs/heads/x\" is a full ref");
    }

    [Test]
    public async Task A_mode_whose_branches_can_reach_production_warns_and_apply_stays_on()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "tag", "environments": ["Test", "Prod"] }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];
        await Assert.That(mode.ProductionWarning).IsNull();

        mode.From = DeployFrom.Either;
        await Assert.That(mode.ProductionWarning).IsEqualTo(
            "A branch can reach Prod, which is production. The dialog asks you to type the environment's name before a branch goes there.");
        await Assert.That(mode.HasProblem).IsFalse();
        await Assert.That(draft.CanApply).IsTrue();

        mode.Environments.Single(e => e.Name == "Prod").IsIncluded = false;
        await Assert.That(mode.ProductionWarning).IsNull();
        mode.EveryEnvironment = true;
        await Assert.That(mode.ProductionWarning!).StartsWith("This mode lists no environments, which means every one, production included.");
        await Assert.That(draft.CanApply).IsTrue();
        mode.From = DeployFrom.Version;
        await Assert.That(mode.ProductionWarning).IsNull();
    }

    [Test]
    public async Task A_mode_that_allows_every_branch_warns_and_apply_stays_on()
    {
        var draft = ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "branch", "branches": ["main", "feature/*"], "environments": ["Test"] }"""));
        using var form = new DeploymentsForm(draft);
        var mode = form.Deploy.Modes[0];
        await Assert.That(mode.EveryBranchWarning).IsNull();

        mode.AddText = "*";
        mode.AddBranch();
        await Assert.That(mode.EveryBranchWarning).IsEqualTo(
            "* allows every branch, unfinished work and other people's included. Allow only those you deploy from, such as main or release/*.");
        await Assert.That(mode.HasProblem).IsFalse();
        await Assert.That(draft.CanApply).IsTrue();

        mode.AllowedBranches.Single(b => b.Text == "*").Remove.Execute(null);
        await Assert.That(mode.EveryBranchWarning).IsNull();

        // As it was read from a file, too; not in a mode that offers no branch.
        using var read = new DeploymentsForm(ProfileSamples.Draft(Profile("""{ "name": "Trial", "ref": "any", "branches": ["**"], "environments": ["Test"] }""")));
        await Assert.That(read.Deploy.Modes[0].EveryBranchWarning!).StartsWith("** allows every branch");
        read.Deploy.Modes[0].From = DeployFrom.Version;
        await Assert.That(read.Deploy.Modes[0].EveryBranchWarning).IsNull();
    }

    [Test]
    public async Task Modes_that_send_the_same_parameters_warn_on_the_one_that_lists_fewer_environments()
    {
        var draft = ProfileSamples.Draft(Profile("""
            { "name": "Release", "ref": "tag", "parameters": { "environment": "Release", "mode": "all" }, "environments": ["Test", "Prod"] },
            { "name": "Try", "ref": "tag", "parameters": { "mode": "all", "environment": "Release" }, "environments": ["Test"] }
            """));
        using var form = new DeploymentsForm(draft);

        await Assert.That(form.Deploy.Modes.Select(m => m.SameParametersWarning)).IsEquivalentTo(
            [null, "Sends the same parameters as Release, which deploys to Test and Prod. The pipeline may deploy there too."],
            CollectionOrdering.Matching);
        await Assert.That(draft.Problems).IsEmpty();

        // A value of its own ends it, as it is typed.
        form.Deploy.Modes[1].Parameters.Rows.Single(r => r.Name == "environment").Value = "Test";
        await Assert.That(form.Deploy.Modes[1].SameParametersWarning).IsNull();
    }

    [Test]
    [Arguments("""{ "environment": "Release" }""", """{ "environment": "Hotfix" }""")]
    [Arguments("""{ "environment": "Release" }""", """{ "Environment": "Release" }""")]
    [Arguments("""{ "environment": "Release" }""", "{}")]
    public async Task Modes_that_send_different_parameters_do_not_warn(string first, string second)
    {
        using var form = new DeploymentsForm(ProfileSamples.Draft(Profile($$"""
            { "name": "One", "ref": "tag", "parameters": {{first}}, "environments": ["Test", "Prod"] },
            { "name": "Two", "ref": "tag", "parameters": {{second}}, "environments": ["Test"] }
            """)));

        await Assert.That(form.Deploy.Modes.Where(m => m.SameParametersWarning is not null)).IsEmpty();
    }

    [Test]
    public async Task Modes_without_parameters_warn_only_when_queued_at_the_same_ref()
    {
        using var form = new DeploymentsForm(ProfileSamples.Draft(Profile("""
            { "name": "Release", "ref": "tag" },
            { "name": "Try", "ref": "tag", "environments": ["Test"] },
            { "name": "Main", "ref": "refs/heads/main", "environments": ["Test"] },
            { "name": "Trial", "ref": "branch", "branches": ["feature/*"], "environments": ["Test"] }
            """)));

        await Assert.That(form.Deploy.Modes.Select(m => m.SameParametersWarning)).IsEquivalentTo(
            [null, "Sends no parameters, like Release, which deploys to every environment. The pipeline may deploy there too.", null, null],
            CollectionOrdering.Matching);

        // Main may be queued at the branch Either allows; Release at no branch.
        using var either = new DeploymentsForm(ProfileSamples.Draft(Profile("""
            { "name": "Either", "ref": "any", "branches": ["main"], "environments": ["Test", "Prod"] },
            { "name": "Main", "ref": "refs/heads/main", "environments": ["Test"] },
            { "name": "Other", "ref": "refs/heads/other", "environments": ["Test"] },
            { "name": "Release", "ref": "tag", "environments": ["Test"] }
            """)));
        await Assert.That(either.Deploy.Modes.Select(m => m.SameParametersWarning is not null)).IsEquivalentTo([false, true, false, true], CollectionOrdering.Matching);
    }
}
