using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// The draft the profile editor's forms and JSON view share: checked as an import checks a file (every problem, by its
/// property and line), plus what Apply needs of this connection (its organisation, project and team, never the token).
/// </summary>
public class ProfileDraftTests
{
    [Test]
    public async Task An_applied_profile_is_clean_and_a_change_makes_it_dirty_and_ready_to_apply()
    {
        var draft = ProfileSamples.Draft();

        await Assert.That(draft.IsDirty).IsFalse();
        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(draft.Problems).IsEmpty();

        var changes = new List<ProfileDraftOrigin>();
        draft.Changed += (_, e) => changes.Add(e.Origin);
        draft.SetText(ProfileSamples.Small.Replace("\"Sample team\"", "\"Sample team, renamed\"", StringComparison.Ordinal));

        await Assert.That(draft.IsDirty).IsTrue();
        await Assert.That(draft.CanApply).IsTrue();
        await Assert.That(changes).IsEquivalentTo([ProfileDraftOrigin.Text]);
        await Assert.That(draft.Profile!.Name).IsEqualTo("Sample team, renamed");
    }

    [Test]
    public async Task Spacing_and_comments_alone_are_not_a_change()
    {
        var draft = ProfileSamples.Draft();

        draft.SetText(ProfileSamples.Small.Replace("// Kept while", "// Another comment, kept while", StringComparison.Ordinal).Replace("\n", "\n\n", StringComparison.Ordinal));

        await Assert.That(draft.IsDirty).IsFalse();
    }

    [Test]
    public async Task Every_problem_is_listed_by_its_property_and_line_and_a_field_finds_its_own()
    {
        var draft = ProfileSamples.Draft();

        draft.SetText("""
            {
              "organizationUrl": "https://dev.azure.com/sample-org",
              "environments": [
                { "name": "Test", "colour": "orange" },
                { "name": "" }
              ],
              "mergeQueue": { "priorityLabel": "first" },
              "versioning": { "repository": "orders-api", "tag": "v{major}" }
            }
            """);

        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(draft.Problems.Select(p => p.Path)).IsEquivalentTo(
            ["environments[0].colour", "environments[1].name", "mergeQueue.statusContext", "versioning.tag"], CollectionOrdering.Matching);
        await Assert.That(draft.Problems.Select(p => p.Line ?? 0)).IsEquivalentTo([4, 5, 7, 8], CollectionOrdering.Matching);
        await Assert.That(draft.ErrorFor("environments[0].colour")).IsEqualTo(
            "Profile, line 4: \"environments[0].colour\" (Test) must look like \"#E07B39\", not \"orange\".");
        await Assert.That(draft.ErrorFor("environments[1].name")).IsEqualTo("Profile, line 5: \"environments[1]\" has no \"name\".");
        await Assert.That(draft.ErrorFor("environments[0].name")).IsNull();
        await Assert.That(draft.FirstUnder("versioning")!.Message).Contains("cannot be read: it has no {minor} or {patch}");
        await Assert.That(draft.FirstProblem!.Path).IsEqualTo("environments[0].colour");
    }

    [Test]
    public async Task A_text_that_does_not_read_names_its_line_and_keeps_no_tree()
    {
        var draft = ProfileSamples.Draft();

        draft.SetText("{\n  \"name\": \"Sample team\",\n  \"environments\": [\n}\n");

        await Assert.That(draft.IsUnreadable).IsTrue();
        await Assert.That(draft.Root).IsNull();
        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(draft.FirstProblem!.Line).IsEqualTo(4);
        await Assert.That(draft.FirstProblem!.Message).IsEqualTo("Profile is not valid JSON (line 4).");

        draft.SetText("[1, 2]");
        await Assert.That(draft.FirstProblem!.Message).IsEqualTo("Profile is not a JSON object: a profile starts with { and ends with }.");
    }

    [Test]
    public async Task Another_organisation_project_or_team_and_the_token_are_refused()
    {
        var draft = ProfileSamples.Draft();

        draft.SetText(ProfileSamples.Small.Replace("sample-org", "other-org", StringComparison.Ordinal));
        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(draft.FirstProblem!.Path).IsEqualTo(ProfileDocument.OrganizationUrlKey);
        await Assert.That(draft.FirstProblem!.Message).IsEqualTo("Profile, line 4: \"organizationUrl\" names other-org, but this connection is to sample-org: a profile for another organisation is imported with Import, which then connects to it.");

        draft.SetText(ProfileSamples.Small.Replace("\"Sample Project\"", "\"Other Project\"", StringComparison.Ordinal));
        await Assert.That(draft.FirstProblem!.Path).IsEqualTo(ProfileDocument.ProjectKey);
        await Assert.That(draft.FirstProblem!.Message).Contains("switch projects in Settings › Connection");

        draft.SetText(ProfileSamples.Small.Replace("\"Sample Project Team\"", "\"Other Team\"", StringComparison.Ordinal));
        await Assert.That(draft.FirstProblem!.Path).IsEqualTo(ProfileDocument.TeamKey);

        draft.SetText(ProfileSamples.Small.Replace("\"Sample team\"", "\"sample-token-0123456789\"", StringComparison.Ordinal));
        await Assert.That(draft.CanApply).IsFalse();
        await Assert.That(draft.FirstProblem!.Message).Contains("holds your token");
        await Assert.That(draft.FirstProblem!.Message).DoesNotContain("sample-token-0123456789");
    }

    [Test]
    public async Task An_edit_writes_the_text_again_keeping_the_order_and_what_no_form_knows_and_dropping_comments()
    {
        var draft = ProfileSamples.Draft();

        await Assert.That(draft.Edit(null, root => ProfileNodes.SetPath(root, "environments[1].colour", "#3FA34D"))).IsTrue();

        var keys = draft.Root!.Select(p => p.Key).ToList();
        await Assert.That(keys).IsEquivalentTo(
            ["name", "organizationUrl", "project", "team", "futureSection", "environments", "mergeQueue"], CollectionOrdering.Matching);
        await Assert.That(draft.Text).Contains("\"futureSection\": {\n    \"keep\": [\n      1,\n      2\n    ],\n    \"note\": \"a later version reads this\"\n  }");
        await Assert.That(draft.Text).Contains("\"runTag\": \"deployed-test\"");
        await Assert.That(draft.Text).DoesNotContain("// Kept");
        await Assert.That(draft.Text).Contains("{\n      \"name\": \"Prod\",\n      \"production\": true,\n      \"colour\": \"#3FA34D\"\n    }");
        await Assert.That(draft.Text).EndsWith("}\n");
        await Assert.That(draft.Profile!.Environments![1].Colour).IsEqualTo("#3FA34D");
    }

    [Test]
    public async Task An_edit_on_a_text_that_does_not_read_is_refused()
    {
        var draft = ProfileSamples.Draft();
        draft.SetText("{ \"name\": ");

        await Assert.That(draft.Edit(null, root => ProfileNodes.SetPath(root, "name", "x"))).IsFalse();
        await Assert.That(draft.Text).IsEqualTo("{ \"name\": ");
    }

    [Test]
    public async Task Reset_makes_the_text_the_applied_one()
    {
        var draft = ProfileSamples.Draft(isApplied: false);
        await Assert.That(draft.IsDirty).IsTrue();
        await Assert.That(draft.IsApplied).IsFalse();

        draft.Reset(draft.Text);

        await Assert.That(draft.IsApplied).IsTrue();
        await Assert.That(draft.IsDirty).IsFalse();
        await Assert.That(draft.AppliedText).IsEqualTo(ProfileSamples.Small);
    }

    [Test]
    public async Task The_changes_are_said_in_plain_words()
    {
        var applied = ProfileSamples.Small;
        static string Edit(string text, Action<System.Text.Json.Nodes.JsonObject> change)
        {
            var root = ProfileDocument.TryParse(text)!;
            change(root);
            return ProfileDocument.Write(root);
        }

        await Assert.That(ProfileChanges.Describe(applied, applied)).IsEmpty();
        await Assert.That(ProfileChanges.Describe(null, applied)).Contains("A new profile for this connection");

        var renamed = Edit(applied, r => ProfileNodes.SetPath(r, "environments[1].name", "Production"));
        // A name changed outside the form's rename is no rename: one environment goes, another comes.
        await Assert.That(ProfileChanges.Describe(applied, renamed)).IsEquivalentTo(["1 environment added", "1 environment removed"], CollectionOrdering.Matching);
        await Assert.That(ProfileChanges.Describe(applied, renamed, [("Prod", "Production")])).IsEquivalentTo(["Prod renamed to Production"]);
        // A rename the form did that no longer holds (the old name is back) is not said.
        await Assert.That(ProfileChanges.Describe(applied, applied, [("Prod", "Production")])).IsEmpty();

        var both = Edit(applied, r =>
        {
            ProfileNodes.SetPath(r, "environments[0].colour", "#2BA39A");
            ProfileNodes.SetPath(r, "environments[1].workItemField", "Custom.OnProd");
        });
        await Assert.That(ProfileChanges.Describe(applied, both)).IsEquivalentTo(["2 environments changed"]);

        var reordered = Edit(applied, r => ProfileNodes.Move(ProfileNodes.Array(r, "environments")!, 0, 1));
        await Assert.That(ProfileChanges.Describe(applied, reordered)).IsEquivalentTo(["Environments reordered"]);

        var added = Edit(applied, r => ProfileNodes.Array(r, "environments")!.Add((System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["name"] = "Demo" }));
        await Assert.That(ProfileChanges.Describe(applied, added)).IsEquivalentTo(["1 environment added"]);

        var releases = Edit(applied, r => ProfileNodes.SetPath(r, "versioning.repository", "orders-api"));
        await Assert.That(ProfileChanges.Describe(applied, releases)).Contains("Releases page appears");

        var noQueue = Edit(applied, r => ProfileNodes.Remove(r, "mergeQueue"));
        await Assert.That(ProfileChanges.Describe(applied, noQueue)).IsEquivalentTo(["Merge queue removed"]);

        var other = Edit(applied, r => ProfileNodes.SetPath(r, "futureSection.note", "changed"));
        await Assert.That(ProfileChanges.Describe(applied, other)).IsEquivalentTo(["Other settings changed: futureSection"]);
    }
}
