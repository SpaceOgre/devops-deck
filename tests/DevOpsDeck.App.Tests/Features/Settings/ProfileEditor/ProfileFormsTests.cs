using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// The section forms over one draft: what a form changes is in the JSON, what the JSON changes is in the form, the
/// draft's problems stand by their fields, and nothing a form does not show is lost.
/// </summary>
public class ProfileFormsTests
{
    [Test]
    public async Task The_environments_form_shows_each_row_with_its_colour_and_what_it_keeps()
    {
        var draft = ProfileSamples.Draft();
        using var form = new EnvironmentsForm(draft);

        await Assert.That(form.Rows.Select(r => r.Name)).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        var test = form.Rows[0];
        await Assert.That(test.SelectedColour!.Hex).IsEqualTo("#E07B39");
        await Assert.That(test.WorkItemField).IsEqualTo("Custom.OnTest");
        await Assert.That(test.Production).IsFalse();
        await Assert.That(test.KeptNote).IsEqualTo("Also has runTag (the older form): kept as it is; Edit as JSON changes them.");
        await Assert.That(test.CanMoveUp).IsFalse();
        await Assert.That(test.CanMoveDown).IsTrue();
        var prod = form.Rows[1];
        await Assert.That(prod.SelectedColour!.IsNone).IsTrue();
        await Assert.That(prod.Production).IsTrue();
        await Assert.That(prod.CanMoveDown).IsFalse();
    }

    [Test]
    public async Task A_form_change_is_in_the_json_and_a_json_change_is_in_the_form()
    {
        var draft = ProfileSamples.Draft();
        using var form = new EnvironmentsForm(draft);

        form.Rows[1].SelectedColour = form.Rows[1].Colours.Single(c => c.Hex == "#3FA34D");
        form.Rows[1].WorkItemField = " Custom.OnProd ";
        form.Rows[0].Production = true;
        form.Rows[0].Production = false;

        await Assert.That(draft.Profile!.Environments![1].Colour).IsEqualTo("#3FA34D");
        await Assert.That(draft.Profile.Environments[1].WorkItemField).IsEqualTo("Custom.OnProd");
        await Assert.That(draft.Text).Contains("\"name\": \"Test\",\n      \"colour\": \"#E07B39\",\n      \"workItemField\": \"Custom.OnTest\",\n      \"runTag\": \"deployed-test\",\n      \"production\": false");

        draft.SetText(draft.Text.Replace("\"Prod\"", "\"Production\"", StringComparison.Ordinal).Replace("#3FA34D", "#123456", StringComparison.Ordinal));

        await Assert.That(form.Rows[1].Name).IsEqualTo("Production");
        await Assert.That(form.Rows[1].SelectedColour!.Hex).IsEqualTo("#123456");
        await Assert.That(form.Rows[1].Colours.Select(c => c.Hex)).Contains("#123456");
        await Assert.That(draft.Text).Contains("\"futureSection\"");
    }

    [Test]
    public async Task Add_remove_and_move_rows_keep_each_entry_whole()
    {
        var draft = ProfileSamples.Draft();
        using var form = new EnvironmentsForm(draft);

        form.Add();
        form.Add();
        await Assert.That(form.Rows.Select(r => r.Name)).IsEquivalentTo(["Test", "Prod", "New environment", "New environment 2"], CollectionOrdering.Matching);

        form.Rows[0].MoveDown();
        await Assert.That(form.Rows.Select(r => r.Name)).IsEquivalentTo(["Prod", "Test", "New environment", "New environment 2"], CollectionOrdering.Matching);
        await Assert.That(form.Rows[1].KeptNote).IsNotNull();
        await Assert.That(draft.Profile!.Environments![1].RunTag).IsEqualTo("deployed-test");

        form.Rows[3].Remove();
        form.Rows[2].MoveUp();
        await Assert.That(form.Rows.Select(r => r.Name)).IsEquivalentTo(["Prod", "New environment", "Test"], CollectionOrdering.Matching);
        await Assert.That(ProfileChanges.Describe(draft.AppliedText, draft.Text)).IsEquivalentTo(["1 environment added", "Environments reordered"]);

        foreach (var row in form.Rows.ToList())
        {
            form.Rows[0].Remove();
        }

        await Assert.That(form.IsEmpty).IsTrue();
        await Assert.That(ProfileNodes.Has(draft.Root, "environments")).IsFalse();
    }

    [Test]
    public async Task A_problem_stands_by_its_field_as_it_is_typed()
    {
        var draft = ProfileSamples.Draft();
        using var form = new EnvironmentsForm(draft);

        form.Rows[1].Name = "test";

        // The form wrote the profile again (the comment dropped, futureSection over several lines), so Prod is lower now.
        await Assert.That(form.Rows[1].NameError).IsEqualTo("Profile, line 20: \"environments[1]\" (test) repeats \"environments[0]\": each environment is listed once.");
        await Assert.That(form.Rows[0].NameError).IsNull();
        await Assert.That(draft.CanApply).IsFalse();

        form.Rows[1].Name = "Prod";
        await Assert.That(form.Rows[1].NameError).IsNull();
        await Assert.That(draft.IsDirty).IsFalse();
    }

    [Test]
    public async Task Versioning_turns_on_and_off_and_remembers_what_it_had()
    {
        var draft = ProfileSamples.Draft();
        using var form = new VersioningForm(draft);
        await Assert.That(form.IsOn).IsFalse();

        form.IsOn = true;
        await Assert.That(form.Tag).IsEqualTo("v{major}.{minor}.{patch}");
        await Assert.That(form.RepositoryError).IsEqualTo("Profile, line 28: \"versioning\" has no \"repository\": the repository whose tags are the versions.");
        await Assert.That(ProfileChanges.Describe(draft.AppliedText, draft.Text)).Contains("Releases page appears");

        form.Repository = "orders-api";
        form.ReleaseBranch = "release/{major}.{minor}";
        form.PerSprint = true;
        form.Tag = "v{major}";
        await Assert.That(form.RepositoryError).IsNull();
        await Assert.That(form.TagError).Contains("cannot be read");
        form.Tag = "v{major}.{minor}.{patch}";
        await Assert.That(draft.CanApply).IsTrue();
        await Assert.That(draft.Profile!.Versioning).IsEqualTo(new VersioningSettings("orders-api", "v{major}.{minor}.{patch}", null, "release/{major}.{minor}", true));

        form.IsOn = false;
        await Assert.That(draft.Profile!.Versioning).IsNull();
        form.IsOn = true;
        await Assert.That(form.Repository).IsEqualTo("orders-api");
        await Assert.That(form.ReleaseBranch).IsEqualTo("release/{major}.{minor}");
    }

    [Test]
    public async Task The_merge_queue_and_pull_request_forms_write_their_sections()
    {
        var draft = ProfileSamples.Draft();
        using var queue = new MergeQueueForm(draft);
        using var pullRequests = new PullRequestsForm(draft);

        await Assert.That(queue.IsOn).IsTrue();
        await Assert.That(queue.StatusContext).IsEqualTo("release-train/position");
        queue.StatusContext = "";
        await Assert.That(queue.StatusContextError).IsEqualTo("Profile, line 25: \"mergeQueue\" has no \"statusContext\", such as \"release-train/position\".");
        queue.StatusContext = "queue/ok";
        queue.PriorityLabel = "urgent";
        await Assert.That(draft.Profile!.MergeQueue).IsEqualTo(new MergeQueueSettings("queue/ok", "urgent"));

        await Assert.That(pullRequests.Strategy!.Value).IsNull();
        pullRequests.Strategy = PullRequestsForm.Options.Single(o => o.Value == PullRequestMergeStrategy.Rebase);
        await Assert.That(draft.Profile!.PullRequests).IsEqualTo(new PullRequestSettings(PullRequestMergeStrategy.Rebase));
        await Assert.That(draft.Text).Contains("\"pullRequests\": {\n    \"defaultMergeStrategy\": \"rebase\"\n  }");

        queue.IsOn = false;
        await Assert.That(draft.Profile!.MergeQueue).IsNull();
        await Assert.That(ProfileChanges.Describe(draft.AppliedText, draft.Text)).IsEquivalentTo(["Merge queue removed", "Pull request defaults added"]);
    }

    [Test]
    public async Task The_merge_queue_form_keeps_and_names_what_it_does_not_show()
    {
        var draft = ProfileSamples.Draft();
        using var queue = new MergeQueueForm(draft);
        await Assert.That(queue.KeptNote).StartsWith("What the queue's texts mean is not described yet");

        // No entries are none; what else it has is named beside it.
        var before = draft.Text;
        draft.SetText(before.Replace(
            "\"statusContext\": \"release-train/position\"",
            "\"statusContext\": \"release-train/position\", \"runTag\": \"train-run\", \"joinNote\": \"Last car.\", \"statuses\": []",
            StringComparison.Ordinal));
        await Assert.That(queue.KeptNote).StartsWith("What the queue's texts mean is not described yet");
        await Assert.That(queue.KeptNote).EndsWith("Also has runTag and joinNote: kept as it is; Edit as JSON changes it.");

        draft.SetText(before.Replace(
            "\"statusContext\": \"release-train/position\"",
            "\"statusContext\": \"release-train/position\", \"joinedBy\": \"autoComplete\", \"statuses\": [ { \"means\": \"left\", \"text\": \"^No\" } ]",
            StringComparison.Ordinal));
        await Assert.That(queue.KeptNote).IsEqualTo("Also has joinedBy and statuses: kept as it is; Edit as JSON changes it.");
        await Assert.That(queue.OtherError).IsNull();

        queue.PriorityLabel = "express";
        var written = draft.Profile!.MergeQueue!;
        await Assert.That((written.PriorityLabel, written.IsJoinedByAutoComplete, written.Statuses!.Single())).IsEqualTo(("express", true, new MergeQueueStatusEntry("left", "^No")));

        draft.SetText(draft.Text.Replace("\"^No\"", "\"^(No\"", StringComparison.Ordinal));
        await Assert.That(queue.OtherError).Contains("\"mergeQueue.statuses[0].text\": it cannot be read");
    }

    [Test]
    public async Task A_form_over_a_text_that_does_not_read_says_why_and_comes_back_when_it_reads()
    {
        var draft = ProfileSamples.Draft();
        using var form = new EnvironmentsForm(draft);

        draft.SetText("{ \"environments\": [ ");
        await Assert.That(form.IsAvailable).IsFalse();
        await Assert.That(form.UnavailableReason).IsEqualTo("The JSON does not read (Profile is not valid JSON (line 1).). Fix it in Edit as JSON to use this form.");
        await Assert.That(form.Rows).IsEmpty();

        draft.SetText(ProfileSamples.Small);
        await Assert.That(form.IsAvailable).IsTrue();
        await Assert.That(form.Rows).Count().IsEqualTo(2);
    }
}
