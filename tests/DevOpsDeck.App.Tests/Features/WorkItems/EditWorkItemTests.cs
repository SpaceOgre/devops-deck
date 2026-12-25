using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// Edit on a work item over the default fixtures: the exact PATCH per field, what is never sent, someone else's change found
/// at the check and at the save, what is kept when the form closes, and what is read. Story 4101 (revision 9) has Markdown
/// texts and two tags, story 4110 HTML texts, task 4102 (revision 6) the parent 4101.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public partial class EditWorkItemTests
{
    private const string Rev9 = """{"op":"test","path":"/rev","value":9}""";
    private const string Description = "System.Description";
    private const string Acceptance = "Microsoft.VSTS.Common.AcceptanceCriteria";

    [Test]
    public async Task The_form_shows_the_item_as_it_is_now_with_nothing_changed()
    {
        await using var edit = await Edit.OpenAsync(4101);
        var form = edit.Form;

        await Assert.That(edit.Actions.Pending!.Title).IsEqualTo("Edit User Story 4101");
        await Assert.That(form.TitleText).IsEqualTo("Export invoices as CSV");
        await Assert.That(form.ItemState!.Name).IsEqualTo("Ready to verify");
        await Assert.That(form.States.Select(s => s.Name)).IsEquivalentTo(edit.Row.States.Select(s => s.Name), CollectionOrdering.Matching);
        await Assert.That(form.Assignee!.Name).IsEqualTo("Me");
        await Assert.That(form.Parent!.Id).IsEqualTo(0);
        await Assert.That(form.Parents.All.Select(p => p.Id)).Contains(4090);
        await Assert.That(form.Tags.Chips.Select(c => c.Name)).IsEquivalentTo(["Billing", "Export"], CollectionOrdering.Matching);
        await Assert.That(form.Texts.Select(t => (t.Name, t.CanType))).IsEquivalentTo([("Description", true), ("Acceptance Criteria", true)], CollectionOrdering.Matching);
        await Assert.That(form.Changes.Count).IsEqualTo(0);
        await Assert.That(form.Problem).IsEqualTo("Nothing is changed yet.");
        await Assert.That(edit.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        await Assert.That(edit.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    [Arguments("title: Export to Excel ", """{"op":"add","path":"/fields/System.Title","value":"Export to Excel"}""")]
    [Arguments("state:Closed", """{"op":"add","path":"/fields/System.State","value":"Closed"}""")]
    [Arguments("assignee:Nobody", """{"op":"add","path":"/fields/System.AssignedTo","value":""}""")]
    [Arguments("add-tag:Urgent", """{"op":"add","path":"/fields/System.Tags","value":"Billing; Export; Urgent"}""")]
    [Arguments("remove-tag:billing", """{"op":"add","path":"/fields/System.Tags","value":"Export"}""")]
    [Arguments("remove-tag:Billing,remove-tag:Export", """{"op":"remove","path":"/fields/System.Tags"}""")]
    [Arguments("parent:4090", """{"op":"add","path":"/relations/-","value":{"rel":"System.LinkTypes.Hierarchy-Reverse","url":"https://dev.azure.com/fabrikam-sample/_apis/wit/workItems/4090"}}""")]
    [Arguments("description:One\\nTwo", """{"op":"add","path":"/fields/System.Description","value":"One\nTwo"},{"op":"add","path":"/multilineFieldsFormat/System.Description","value":"Markdown"}""")]
    [Arguments("acceptance:", """{"op":"remove","path":"/fields/Microsoft.VSTS.Common.AcceptanceCriteria"}""")]
    public async Task One_changed_field_is_checked_and_sent_alone_behind_the_revision(string change, string operations)
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill(change);

        await Assert.That(edit.Form.Changes.Count).IsEqualTo(1);
        await edit.ReviewAsync();
        await edit.SaveAsync();

        var sent = edit.Patches;
        await Assert.That(sent.Select(p => p.Uri)).IsEquivalentTo(
        [
            "https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101?validateOnly=true&$expand=all&api-version=7.2-preview.3",
            "https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101?$expand=all&api-version=7.2-preview.3",
        ], CollectionOrdering.Matching);
        await Assert.That(sent[0].Body).IsEqualTo($"[{Rev9},{operations}]");
        await Assert.That(sent[1].Body).IsEqualTo(sent[0].Body);
        await Assert.That(edit.Actions.LastResult!.Message).IsEqualTo("Saved User Story 4101.");
        await Assert.That(edit.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Another_parent_takes_the_old_links_place_and_none_only_removes_it()
    {
        await using var edit = await Edit.OpenAsync(4102);
        await Assert.That(edit.Form.Parent!.Id).IsEqualTo(4101);

        edit.Fill("parent:0");
        await edit.ReviewAsync();
        await Assert.That(edit.Patches[^1].Body).IsEqualTo("""[{"op":"test","path":"/rev","value":6},{"op":"remove","path":"/relations/0"}]""");

        edit.Form.Back();
        var other = edit.Form.Parents.All.First(p => p.Id is not 0 and not 4101).Id;
        edit.Fill($"parent:{other}");
        await edit.ReviewAsync();
        await Assert.That(edit.Patches[^1].Body).StartsWith(
            """[{"op":"test","path":"/rev","value":6},{"op":"remove","path":"/relations/0"},{"op":"add","path":"/relations/-",""");
        await Assert.That(edit.Patches[^1].Body).Contains($"/workItems/{other}\"");
    }

    [Test]
    [Arguments(4110, "older formatting (HTML)")]
    [Arguments(4120, "does not say how this text is formatted")]
    public async Task A_text_that_is_not_Markdown_is_only_shown_and_never_sent(int id, string why)
    {
        await using var edit = await Edit.OpenAsync(id);
        var text = edit.Form.Texts[0];

        await Assert.That(text.CanType).IsFalse();
        await Assert.That(text.Note).Contains(why);
        await Assert.That(text.ReadOnly).IsNotNull();
        await Assert.That(edit.Form.Fill("description:New text")).IsFalse();
        await edit.Form.OpenInBrowserCommand.ExecuteAsync(null);
        await Assert.That(edit.Services.Launcher.Opened.Single().AbsoluteUri).EndsWith($"/_workitems/edit/{id}");

        edit.Fill("title:Another title");
        await edit.ReviewAsync();
        await edit.SaveAsync();
        await Assert.That(edit.Patches.All(p => !p.Body.Contains(Description, StringComparison.Ordinal) && !p.Body.Contains("multiline", StringComparison.Ordinal))).IsTrue();
    }

    // A text only its older formatting keeps from being edited, in the way Azure DevOps writes it.
    private const string OldText = "<div>Finds an order by its <b>reference</b>.</div><ul><li>exact match first</li><li>then <i>a prefix</i></li></ul>";

    private const string OldAsMarkdown = "Finds an order by its **reference**.\n\n- exact match first\n- then _a prefix_";

    private static async Task<Edit> OpenOldAsync(string html = OldText) =>
        await Edit.OpenAsync(4110, f => Edit.Change(f, 4110, item =>
        {
            item["rev"] = 9;
            item["fields"]![Description] = html;
        }));

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task An_HTML_text_becomes_Markdown_only_when_asked_and_the_review_says_it(bool typesOn)
    {
        await using var edit = await OpenOldAsync();
        var text = edit.Form.Texts[0];
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
        await Assert.That(text.CanConvert).IsTrue();
        await Assert.That(text.Warning).IsNull();

        edit.Fill("convert");
        await Assert.That(text.Text).IsEqualTo(OldAsMarkdown);
        await Assert.That(text.Warning).IsEqualTo("This description uses the older formatting. Saving turns it into Markdown for good. Check the preview first.");
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(1);
        text.KeepHtmlCommand.Execute(null);
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
        await Assert.That(text.ReadOnly!.Format).IsEqualTo(WorkItemTextFormat.Html);
        await Assert.That(text.CanType).IsFalse();

        edit.Fill("convert");
        if (typesOn)
        {
            text.Text += "\n- no match says so";
        }

        await edit.ReviewAsync();
        var row = edit.Form.ReviewRows.Single();
        await Assert.That(row.Change).IsEqualTo(typesOn ? "1 line added" : "Only its format changes");
        await Assert.That(row.Note).IsEqualTo("It uses the older formatting (HTML). Saving turns it into Markdown for good.");
        await edit.SaveAsync();
        var sent = OldAsMarkdown.Replace("\n", "\\n", StringComparison.Ordinal) + (typesOn ? "\\n- no match says so" : string.Empty);
        await Assert.That(edit.Patches[^1].Body).IsEqualTo(
            $$"""[{"op":"test","path":"/rev","value":9},{"op":"add","path":"/fields/System.Description","value":"{{sent}}"},{"op":"add","path":"/multilineFieldsFormat/System.Description","value":"Markdown"}]""");
    }

    [Test]
    public async Task An_HTML_text_that_would_lose_something_says_what_and_the_other_fields_can_be_saved()
    {
        await using var edit = await OpenOldAsync("<div><span style=\"color:red\">Now</span></div><table><tbody><tr><td colspan=\"2\">a</td></tr></tbody></table>");
        edit.Fill("convert");
        var text = edit.Form.Texts[0];

        await Assert.That(text.Refusal).IsEqualTo(
            "This description cannot become Markdown here without a loss. What stands in the way: coloured text, a table without a heading row and a table with merged cells. "
            + "Change it in the browser. Saving your other changes leaves it as it is.");
        await Assert.That(text.CanType).IsFalse();
        await Assert.That(text.CanConvert).IsFalse();
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
        edit.Fill("title:Another title");
        await edit.ReviewAsync();
        await edit.SaveAsync();
        await Assert.That(edit.Patches[^1].Body).DoesNotContain("Description");
    }

    [Test]
    public async Task Another_field_goes_by_its_own_name_in_the_warning()
    {
        await using var edit = await Edit.OpenAsync(4110);
        edit.Fill("convert", "convert");

        await Assert.That(edit.Form.Texts[0].Refusal).Contains("HTML with mistakes in it");
        await Assert.That(edit.Form.Texts[1].Warning).StartsWith("Acceptance Criteria uses the older formatting.");
    }

    [Test]
    public async Task A_kept_text_remembers_that_it_was_converted()
    {
        await using var edit = await OpenOldAsync();
        edit.Fill("convert", "description:Typed on");
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        await edit.ReopenAsync();

        await Assert.That(edit.Form.Texts[0].Text).IsEqualTo("Typed on");
        await Assert.That(edit.Form.Texts[0].Warning).IsNotNull();
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Note).Contains("for good");
        await Assert.That(edit.Patches[^1].Body).Contains("Markdown");
    }

    [Test]
    [Arguments("title", false, "typed")]
    [Arguments("html", false, "gone")]
    [Arguments("html", true, "stranded")]
    [Arguments("markdown", false, "gone")]
    [Arguments("markdown", true, "typed")]
    public async Task A_converted_text_only_takes_the_place_of_the_HTML_it_was_made_from(string theirs, bool typed, string mine)
    {
        await using var edit = await OpenOldAsync();
        edit.Fill("convert");
        if (typed || theirs == "title")
        {
            edit.Fill("description:Typed on");
        }

        edit.TheyChange(item =>
        {
            item["rev"] = 10;
            item["fields"]![Description] = theirs switch { "title" => OldText, "html" => "<div>Their text</div>", _ => "Their text" };
            item["fields"]!["System.Title"] = "Their title";
            if (theirs == "markdown")
            {
                item["multilineFieldsFormat"]![Description] = "markdown";
            }
        });
        await edit.ReviewAsync();
        edit.Form.ToggleTheirsCommand.Execute(null);
        var note = edit.Form.TheirChanges.SingleOrDefault(r => r.Field == Description)?.Note;
        await Assert.That(note).IsEqualTo(theirs switch
        {
            "title" => null,
            _ when !typed => "You only turned it into Markdown: that is dropped, and theirs will be used.",
            "html" => "You changed it too, but theirs uses the older formatting: yours stays here to copy and cannot replace it.",
            _ => "You changed it too: saving yours replaces theirs.",
        });
        edit.Fill("keep-mine");
        var text = edit.Form.Texts[0];

        await Assert.That(text.IsStranded).IsEqualTo(mine == "stranded");
        await Assert.That(text.ConvertedFrom is not null).IsEqualTo(theirs == "title");
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(mine == "gone" ? 0 : 1);
        if (mine != "gone")
        {
            await Assert.That(text.Text).IsEqualTo("Typed on");
        }
    }

    [Test]
    public async Task Typing_during_a_conflict_goes_on_from_the_one_conversion()
    {
        await using var edit = await OpenOldAsync();
        edit.Fill("convert");
        var first = edit.Form.Texts[0].ConvertedFrom;
        edit.TheyChange(item =>
        {
            item["rev"] = 10;
            item["fields"]![Description] = "<div>Their text</div>";
        });
        await edit.ReviewAsync();
        edit.Fill("show-theirs", "title:One", "title:Two", "description:Typed on");

        await Assert.That(edit.Form.Changes.ConvertedFrom[Description]).IsSameReferenceAs(first);
        await Assert.That(edit.Form.TheirChanges.Single(r => r.Field == Description).Note).Contains("stays here to copy");
    }

    [Test]
    public async Task Theirs_brings_a_converted_text_back_as_HTML_to_read()
    {
        await using var edit = await OpenOldAsync();
        edit.Fill("convert", "description:Typed on");
        edit.TheyChange(item =>
        {
            item["rev"] = 10;
            item["fields"]![Description] = "<div>Their text</div>";
        });
        await edit.ReviewAsync();
        edit.Fill("show-theirs", "use-theirs");
        var text = edit.Form.Texts[0];

        await Assert.That(text.CanType).IsFalse();
        await Assert.That(text.IsStranded).IsFalse();
        await Assert.That(text.ReadOnly!.PlainText).IsEqualTo("Their text");
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
        await Assert.That(text.CanConvert).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_404_on_the_save_names_the_item_only_when_the_item_itself_is_gone(bool isGone)
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        await edit.ReviewAsync();
        edit.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.NotFound : null;
        if (isGone)
        {
            // The check of its project still finds it; the read after the refusal does not.
            edit.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal) && edit.Patches.Count > 1 ? """{"count":0,"value":[]}""" : body;
        }

        await edit.SaveAsync();
        var said = edit.Actions.LastResult!.Message;
        await Assert.That(said.Contains("User Story 4101 was deleted", StringComparison.Ordinal)).IsEqualTo(isGone);
        await Assert.That(said).StartsWith("Nothing was saved");
    }

    [Test]
    public async Task An_empty_text_takes_Markdown_and_a_type_without_one_does_not_show_it()
    {
        await using var task = await Edit.OpenAsync(4102);
        await Assert.That(task.Form.Texts.Select(t => t.Name)).IsEquivalentTo(["Description"]);
        await Assert.That(task.Form.Texts[0].Note).IsEqualTo("What you type is saved as Markdown.");
        task.Fill("description:   ");
        await Assert.That(task.Form.Changes.Count).IsEqualTo(0);

        await using var without = await Edit.OpenAsync(4102, f => f.Capture.MapBody = (uri, body) =>
            uri.Contains("/workitemtypes/Task/fields", StringComparison.Ordinal) ? """{"count":1,"value":[{"referenceName":"System.Title","name":"Title"}]}""" : body);
        await Assert.That(without.Form.Texts).IsEmpty();
    }

    [Test]
    public async Task A_value_put_back_is_not_a_change()
    {
        await using var edit = await Edit.OpenAsync(4101);
        var description = edit.Form.Texts[0].Mine!;
        edit.Fill("title:X", "state:Closed", "assignee:Nobody", "parent:4090", "remove-tag:Export", "description:X");
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(6);
        await Assert.That(edit.Form.ReadyText).IsEqualTo("6 fields changed");

        edit.Fill("title:Export invoices as CSV", "state:Ready to verify", "assignee:Me", "parent:0", "add-tag:export");
        edit.Form.Texts[0].Text = description.Replace("\n", "\r\n", StringComparison.Ordinal);

        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
    }

    [Test]
    public async Task The_review_names_every_change_and_what_a_state_and_a_new_tag_mean()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:Export to Excel", "state:Closed", "assignee:Nobody", "remove-tag:Export", "acceptance:1. A month with **no invoices** gives a file with the header row only.\\nNew");
        await edit.ReviewAsync();
        var rows = edit.Form.ReviewRows;

        await Assert.That(edit.Actions.Pending!.Form!.ReviewTitle).IsEqualTo("Save User Story 4101?");
        await Assert.That(rows.Select(r => $"{r.Name}: {r.Change}")).IsEquivalentTo(
        [
            "Title: Export invoices as CSV → Export to Excel",
            "Assigned to: Alex Example → Nobody",
            "State: Ready to verify → Closed",
            "Tags: Billing, Export → Billing",
            "Acceptance Criteria: 1 line added, 2 removed",
        ], CollectionOrdering.Matching);
        await Assert.That(rows[2].Note).Contains("completed state");
        rows[4].ToggleCommand.Execute(null);
        await Assert.That(rows[4].ShownLines.Count(l => l.IsAdded)).IsEqualTo(1);
        await Assert.That(edit.Form.ReviewConsequence).Contains("cannot be undone");
    }

    [Test]
    public async Task A_change_found_at_the_check_saves_nothing_and_mine_goes_on_top_only_once_theirs_was_shown()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title", "add-tag:Urgent");
        edit.TheyChange(item =>
        {
            item["fields"]!["System.Title"] = "Their title";
            item["fields"]!["System.Tags"] = "Billing; Finance";
            item["fields"]!["Microsoft.VSTS.Common.Priority"] = 4;
        });
        await edit.ReviewAsync();
        var form = edit.Form;

        await Assert.That(form.IsReviewing).IsFalse();
        await Assert.That(form.HasConflict).IsTrue();
        await Assert.That(form.ConflictTitle).Contains("Your text is kept");
        await Assert.That(form.TitleText).IsEqualTo("My title");
        await Assert.That(form.CanKeepMine).IsFalse();
        await Assert.That(edit.Actions.ConfirmCommand.CanExecute(null)).IsFalse();
        form.KeepMineCommand.Execute(null);
        await Assert.That(form.HasConflict).IsTrue();

        form.ToggleTheirsCommand.Execute(null);
        await Assert.That(form.TheirChanges.Select(c => c.Name)).IsEquivalentTo(["Priority", "Tags", "Title"], CollectionOrdering.Matching);
        await Assert.That(form.TheirChanges.Select(c => c.IsBoth)).IsEquivalentTo([false, true, true], CollectionOrdering.Matching);
        await Assert.That(form.TheirChanges[2].Change).IsEqualTo("Export invoices as CSV → Their title");
        form.KeepMineCommand.Execute(null);

        await Assert.That(form.HasConflict).IsFalse();
        edit.TheyAccept();
        await edit.ReviewAsync();
        await edit.SaveAsync();
        await Assert.That(edit.Patches[^1].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.Title","value":"My title"},{"op":"add","path":"/fields/System.Tags","value":"Billing; Finance; Urgent"}]""");
    }

    [Test]
    public async Task A_change_found_at_the_save_opens_the_form_again_with_my_text()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("description:My text");
        await edit.ReviewAsync();
        edit.TheyChange(item => item["fields"]![Description] = "Their text");
        var form = edit.Form;
        edit.Actions.ConfirmCommand.Execute(null);
        await Wait.UntilAsync(() => form.HasConflict && ReferenceEquals(edit.Actions.PendingForm, form), "the form open again");

        await Assert.That(form.IsReviewing).IsFalse();
        await Assert.That(form.Texts[0].Text).IsEqualTo("My text");
        form.ToggleTheirsCommand.Execute(null);
        var row = form.TheirChanges.Single();
        await Assert.That(row.Name).IsEqualTo("Description");
        await Assert.That(row.HasLines).IsTrue();

        // Theirs instead: my text goes, and there is nothing left to save.
        row.UseTheirs!.Execute(null);
        form.KeepMineCommand.Execute(null);
        await Assert.That(form.Texts[0].Text).IsEqualTo("Their text");
        await Assert.That(form.Changes.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Theirs_shows_their_value_and_what_is_typed_after_is_an_edit_of_theirs()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title", "description:My text", "parent:4090", "add-tag:Urgent", "state:Closed", "assignee:Nobody");
        edit.TheyChange(item =>
        {
            var fields = item["fields"]!;
            fields["System.Title"] = "Their title";
            fields[Description] = "Their one\nTheir two";
            fields["System.Tags"] = "Billing; Finance";
            fields["System.State"] = "Active";
            fields["System.Parent"] = 4310;
            fields["System.AssignedTo"] = JsonNode.Parse("""{"displayName":"Robin Sample","uniqueName":"robin@example.test"}""");
            item["relations"] = JsonNode.Parse("""[{"rel":"System.LinkTypes.Hierarchy-Reverse","url":"https://dev.azure.com/fabrikam-sample/_apis/wit/workItems/4310"}]""");
        });
        await edit.ReviewAsync();
        var form = edit.Form;
        form.ToggleTheirsCommand.Execute(null);
        await Assert.That(form.TheirChanges.Count(r => r.IsBoth)).IsEqualTo(6);
        while (form.TheirChanges.FirstOrDefault(r => r.IsBoth) is { } row)
        {
            row.UseTheirs!.Execute(null);
            await Assert.That(row.Note).IsEqualTo("The form has theirs now.");
        }

        // Each field shows theirs, and none counts as mine.
        await Assert.That(form.TitleText).IsEqualTo("Their title");
        await Assert.That(form.Texts[0].Text).IsEqualTo("Their one\nTheir two");
        await Assert.That(form.Parent!.Id).IsEqualTo(4310);
        await Assert.That(form.ItemState!.Name).IsEqualTo("Active");
        await Assert.That(form.Assignee!.Name).IsEqualTo("Robin Sample");
        await Assert.That(form.Tags.Chips.Select(c => c.Name)).IsEquivalentTo(["Billing", "Finance"], CollectionOrdering.Matching);
        await Assert.That(form.Changes.Count).IsEqualTo(0);

        // Typed on from theirs: mine again, with its button back.
        form.TitleText += ", edited";
        form.Texts[0].Text += "\nMine";
        edit.Fill("parent:4090", "add-tag:Urgent");
        await Assert.That(form.TheirChanges.Where(r => r.IsBoth).Select(r => r.Field))
            .IsEquivalentTo(["System.Title", Description, "System.Parent", "System.Tags"]);
        form.KeepMineCommand.Execute(null);
        edit.TheyAccept();
        await edit.ReviewAsync();

        await Assert.That(form.ReviewRows.Select(r => $"{r.Name}: {r.Change}").Where(r => !r.StartsWith("Parent", StringComparison.Ordinal))).IsEquivalentTo(
        [
            "Title: Their title → Their title, edited",
            "Tags: Billing, Finance → Billing, Finance, Urgent",
            "Description: 1 line added",
        ], CollectionOrdering.Matching);
        var parent = form.ReviewRows.Single(r => r.Name == "Parent");
        await Assert.That(parent.Before).Contains("4310");
        await Assert.That(parent.After).Contains("4090");
        await edit.SaveAsync();
        await Assert.That(edit.Patches[^1].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.Title","value":"Their title, edited"},"""
            + """{"op":"add","path":"/fields/System.Tags","value":"Billing; Finance; Urgent"},"""
            + """{"op":"add","path":"/fields/System.Description","value":"Their one\nTheir two\nMine"},{"op":"add","path":"/multilineFieldsFormat/System.Description","value":"Markdown"},"""
            + """{"op":"remove","path":"/relations/0"},{"op":"add","path":"/relations/-","value":{"rel":"System.LinkTypes.Hierarchy-Reverse","url":"https://dev.azure.com/fabrikam-sample/_apis/wit/workItems/4090"}}]""");
    }

    [Test]
    public async Task A_field_first_touched_during_the_conflict_is_marked_and_put_back_is_not()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("state:Closed");
        edit.TheyChange(item =>
        {
            item["fields"]!["System.Title"] = "Their title";
            item["fields"]![Description] = "Their text";
        });
        await edit.ReviewAsync();
        var form = edit.Form;
        form.ToggleTheirsCommand.Execute(null);
        var title = form.TheirChanges.Single(r => r.Name == "Title");
        var text = form.TheirChanges.Single(r => r.Name == "Description");
        text.ToggleCommand.Execute(null);
        await Assert.That(form.TheirChanges.Any(r => r.IsBoth || r.Note is not null)).IsFalse();

        edit.Fill("title:Typed now");
        await Assert.That(title.IsBoth).IsTrue();
        await Assert.That(title.Note).StartsWith("You changed it too");
        await Assert.That(text.IsOpen).IsTrue();
        edit.Fill("title:Export invoices as CSV");
        await Assert.That(title.IsBoth).IsFalse();
        await Assert.That(title.Note).IsEqualTo("You put it back as it was: theirs will be used.");
        await Assert.That(text.Note).IsNull();
    }

    [Test]
    public async Task Theirs_taken_stays_taken_when_the_form_is_closed_and_opened_again()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        edit.TheyChange(item => item["fields"]!["System.Title"] = "Their title");
        await edit.ReviewAsync();
        edit.Form.ToggleTheirsCommand.Execute(null);
        edit.Fill("use-theirs");
        edit.Fill("title:Their title, edited");
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        await edit.ReopenAsync();

        await Assert.That(edit.Form.TitleText).IsEqualTo("Their title, edited");
        edit.Fill("keep-mine");
        edit.TheyAccept();
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Change).IsEqualTo("Their title → Their title, edited");
    }

    [Test]
    public async Task A_check_without_an_answer_and_an_item_deleted_meanwhile_are_not_called_a_refusal()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        edit.Fixtures.Capture.NoAnswer = (method, _) => method == "PATCH";
        await edit.ReviewAsync();
        await Assert.That(edit.Form.CheckMessage).StartsWith("Azure DevOps did not answer the check; nothing was saved.");
        await Assert.That(edit.Form.ReadyText).DoesNotContain("refused");

        // The check passes, then the item is deleted before Save.
        edit.Fixtures.Capture.NoAnswer = null;
        await edit.Form.CheckCommand.ExecuteAsync(null);
        await Assert.That(edit.Form.CheckPassed).IsTrue();
        edit.Fixtures.Capture.MapBody = (uri, body) => uri.Contains("workitemsbatch", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : body;
        await edit.SaveAsync();
        await Assert.That(edit.Actions.LastResult!.Message).StartsWith("Nothing was saved: User Story 4101 was deleted, or the token cannot read it.");
        await Assert.That(WorkItemEditStore.For(edit.Services.Services).Unsent).IsNotNull();
    }

    [Test]
    public async Task The_same_item_open_in_another_pane_is_never_saved_on_its_old_revision()
    {
        await using var edit = await Edit.OpenAsync(4101);
        using var other = new WorkItemItemTab(4101, edit.Fixtures.Connection, edit.Services.Services);
        other.OnShown();
        await other.WhenIdleAsync();
        edit.Fill("title:My title");
        await edit.ReviewAsync();
        edit.Answers(item => item["fields"]!["System.Title"] = "My title");
        await edit.SaveAsync();
        await Assert.That(other.Detail.Selected!.Snapshot!.Rev).IsEqualTo(9);

        var run = other.Detail.Editing.RunAsync(other.Detail.Selected!);
        await other.Detail.Editing.Prepared;
        await Assert.That(edit.Form.TitleText).IsEqualTo("My title");
        await Assert.That(edit.Form.HasConflict).IsFalse();
        await Assert.That(edit.Form.Requests.Single().Body).Contains("\"value\":10");
        edit.Actions.CancelCommand.Execute(null);
        await run;

        // Its own next read brings the save.
        other.ReloadItem();
        await other.WhenIdleAsync();
        await Assert.That(other.Detail.Selected!.Snapshot!.Rev).IsEqualTo(10);
    }

    [Test]
    public async Task What_one_person_typed_is_not_shown_to_the_next()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        var kept = edit.Form.Kept;
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        var mine = edit.Fixtures.Connection;
        var store = WorkItemEditStore.For(edit.Services.Services);
        var next = new ActiveConnection(mine.Http, mine.Project, mine.ProjectId, mine.Team, mine.TeamId, Guid.NewGuid());

        store.Keep(mine, 4101, kept);
        await Assert.That(store.Find(mine, 4101)).IsNotNull();
        await Assert.That(store.Find(next, 4101)).IsNull();
        await Assert.That(((IUnsentDraft)store).IsPersonal).IsTrue();
    }

    [Test]
    public async Task A_text_that_became_HTML_meanwhile_leaves_mine_to_copy_and_is_not_written_over()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("description:My text", "title:My title");
        edit.TheyChange(item =>
        {
            item["fields"]![Description] = "<p>Their text</p>";
            item["multilineFieldsFormat"]![Description] = "html";
        });
        await edit.ReviewAsync();
        var form = edit.Form;
        form.ToggleTheirsCommand.Execute(null);
        form.KeepMineCommand.Execute(null);

        await Assert.That(form.Texts[0].IsStranded).IsTrue();
        await Assert.That(form.Texts[0].Text).IsEqualTo("My text");
        await Assert.That(form.Problem).Contains("copy it, then drop it");
        form.Texts[0].DropCommand.Execute(null);
        edit.TheyAccept();
        await edit.ReviewAsync();
        await Assert.That(edit.Patches[^1].Body).IsEqualTo(
            """[{"op":"test","path":"/rev","value":10},{"op":"add","path":"/fields/System.Title","value":"My title"}]""");
    }

    [Test]
    public async Task A_refusal_that_is_no_one_elses_change_says_what_Azure_DevOps_said_at_its_field()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:Refused");
        await edit.ReviewAsync();

        await Assert.That(edit.Form.HasConflict).IsFalse();
        await Assert.That(edit.Form.IsReviewing).IsFalse();
        await Assert.That(edit.Form.TitleError).Contains("Rule Error for field Title");
        edit.Fill("title:Allowed");
        await Assert.That(edit.Form.TitleError).IsNull();
    }

    [Test]
    public async Task What_was_typed_is_kept_for_its_own_item_until_it_is_discarded()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title", "description:My text");
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;

        var store = WorkItemEditStore.For(edit.Services.Services);
        await Assert.That(edit.Patches).IsEmpty();
        await Assert.That(edit.Actions.LastResult!.Message).Contains("not saved");
        await Assert.That(store.Unsent).IsEqualTo("Changes to User Story 4101, not saved");
        await Assert.That(edit.Services.Services.Drafts).Contains(store);

        // Someone changed it since: my text comes back on what I read, and their change is shown first.
        edit.TheyChange(item => item["fields"]!["System.Title"] = "Their title");
        await edit.ReopenAsync();
        await Assert.That(edit.Form.WasKept).IsTrue();
        await Assert.That(edit.Form.TitleText).IsEqualTo("My title");
        await Assert.That(edit.Form.Texts[0].Text).IsEqualTo("My text");
        await Assert.That(edit.Form.HasConflict).IsTrue();

        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        edit.Actions.RunFollowUp();
        await Assert.That(store.Unsent).IsNull();
    }

    [Test]
    public async Task Start_over_drops_what_was_kept_and_a_closed_form_without_changes_keeps_nothing()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        await edit.ReopenAsync();

        edit.Form.StartOverCommand.Execute(null);
        await Assert.That(edit.Form.TitleText).IsEqualTo("Export invoices as CSV");
        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;

        await Assert.That(WorkItemEditStore.For(edit.Services.Services).Unsent).IsNull();
    }

    [Test]
    public async Task No_answer_to_the_save_says_so_and_keeps_the_text()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:My title");
        await edit.ReviewAsync();
        edit.Fixtures.Capture.NoAnswer = (method, _) => method == "PATCH";
        await edit.SaveAsync();

        await Assert.That(edit.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(edit.Actions.LastResult.Message).StartsWith("It is not known whether User Story 4101 was saved.");
        await Assert.That(edit.Patches.Count(p => !p.Uri.Contains("validateOnly", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(WorkItemEditStore.For(edit.Services.Services).Unsent).IsNotNull();

        // It was saved after all: Edit reads the item, which has it, and there is nothing left to save.
        edit.Fixtures.Capture.NoAnswer = null;
        edit.TheyChange(item => item["fields"]!["System.Title"] = "My title");
        await edit.ReopenAsync();
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
        await Assert.That(edit.Form.HasConflict).IsFalse();
    }

    [Test]
    public async Task Another_choice_while_the_item_is_read_opens_nothing()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/workitemtypes/", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;

        var run = tab.Detail.Editing.RunAsync(tab.Detail.Selected!);
        await Assert.That(tab.Detail.Top.Reason).IsEqualTo("Reading User Story 4101…");
        tab.Detail.Editing.Stop();
        held.SetResult();
        await run;

        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(tab.Detail.Editing.Preparing).IsNull();
    }

    [Test]
    public async Task The_form_reads_the_item_again_and_never_what_the_pane_kept()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new WorkItemItemTab(4101, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        Edit.Change(fixtures, 4101, item => item["fields"]!["System.Title"] = "Newer title");

        var run = tab.Detail.Editing.RunAsync(tab.Detail.Selected!);
        await tab.Detail.Editing.Prepared;
        var form = (EditWorkItemForm)test.Services.Actions.PendingForm!;
        await Assert.That(form.TitleText).IsEqualTo("Newer title");
        await Assert.That(form.Requests.Single().Body).Contains("\"value\":10");
        test.Services.Actions.CancelCommand.Execute(null);
        await run;
    }

    [Test]
    public async Task After_a_save_the_pane_shows_the_answer_without_reading_the_item_again()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("description:My text");
        await edit.ReviewAsync();
        edit.Answers(item => item["fields"]![Description] = "My text");
        var before = DetailReads();
        await edit.SaveAsync();
        await edit.Tab.WhenIdleAsync();

        await Assert.That(edit.Tab.Detail.Description.Markdown).IsEqualTo("My text");
        await Assert.That(edit.Row.PaneData!.Rev).IsEqualTo(10);
        await Assert.That(edit.Tab.Detail.DiscussionCount).IsNotEmpty();
        await Assert.That(DetailReads()).IsEqualTo(before);

        int DetailReads() => edit.Fixtures.Capture.Bodies.Count(b => b.Body.Contains("\"$expand\":\"all\"", StringComparison.Ordinal));
    }

    [Test]
    public async Task The_log_holds_nothing_that_was_typed()
    {
        await using var edit = await Edit.OpenAsync(4101);
        var log = new MemoryLog();
        edit.Actions.Log = log;
        edit.Fill("title:Secret words", "description:Secret words");
        await edit.ReviewAsync();
        await edit.SaveAsync();

        await Assert.That(log.ToString()).Contains(EditWorkItem.RequestName);
        await Assert.That(log.ToString()).DoesNotContain("Secret");
    }

    [Test]
    public async Task The_items_of_another_teams_process_open_with_their_own_fields_and_states()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false, otherTeam: true);
        using var test = fixtures.Services();
        foreach (var id in new[] { 6005, 6002, 6010, 6011, 6020, 6021 })
        {
            using var tab = new WorkItemItemTab(id, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var run = tab.Detail.Editing.RunAsync(tab.Detail.Selected!);
            await tab.Detail.Editing.Prepared;
            var form = (EditWorkItemForm)test.Services.Actions.PendingForm!;
            await Assert.That(form.Changes.Count).IsEqualTo(0);
            await Assert.That(form.States.Count).IsGreaterThan(1);
            await Assert.That(form.Texts.Select(t => t.Name)).IsEquivalentTo(["Description"]);
            test.Services.Actions.CancelCommand.Execute(null);
            await run;
        }

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task Closing_the_app_asks_about_what_was_typed_and_keeping_it_exits_nothing()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start("sprints");
        await shell.WhenIdleAsync();
        foreach (var action in new[] { "view:sprints", "select-work-item:4101", "edit", "title:My title" })
        {
            shell.StartAction(action);
            await shell.WhenIdleAsync();
        }

        var actions = test.Services.Actions;
        var exits = 0;

        // The open form is in the way of the question: the close waits.
        await Assert.That(shell.AskBeforeExit(() => exits++)).IsTrue();
        await Assert.That(shell.ExitNotice).Contains("Finish the open dialog first");
        var form = actions.LastRun;
        actions.CancelCommand.Execute(null);
        await form;
        await shell.WhenIdleAsync();

        await Assert.That(shell.AskBeforeExit(() => exits++)).IsTrue();
        await Assert.That(actions.Pending!.Title).IsEqualTo("Exit without sending your work item edits?");
        await Assert.That(actions.Pending.Subject).Contains("Changes to User Story 4101, not saved");
        actions.CancelCommand.Execute(null);
        await actions.LastRun;
        await Assert.That(exits).IsEqualTo(0);

        shell.AskBeforeExit(() => exits++);
        actions.ConfirmCommand.Execute(null);
        await actions.LastRun;
        await Assert.That(exits).IsEqualTo(1);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    // One work item's pane beside, with Edit open on it.
    private sealed class Edit : IAsyncDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Services { get; init; }

        public required WorkItemItemTab Tab { get; init; }

        public Task Run { get; private set; } = Task.CompletedTask;

        public ActionPipeline Actions => Services.Services.Actions;

        public EditWorkItemForm Form => (EditWorkItemForm)Actions.PendingForm!;

        public WorkItemRowViewModel Row => Tab.Detail.Selected!;

        public IReadOnlyList<(string Method, string Uri, string Body)> Patches => [.. Fixtures.Bodies.Where(b => b.Method == "PATCH")];

        public static async Task<Edit> OpenAsync(int id, Action<DefaultFixtures>? before = null)
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            before?.Invoke(fixtures);
            var test = fixtures.Services();
            var tab = new WorkItemItemTab(id, fixtures.Connection, test.Services);
            tab.OnShown();
            await tab.WhenIdleAsync();
            var edit = new Edit { Fixtures = fixtures, Services = test, Tab = tab };
            await edit.ReopenAsync();
            return edit;
        }

        public async Task ReopenAsync()
        {
            Run = Tab.Detail.Editing.RunAsync(Row);
            await Tab.Detail.Editing.Prepared;
        }

        public void Fill(params string[] changes)
        {
            foreach (var change in changes.SelectMany(c => c.StartsWith("remove-tag", StringComparison.Ordinal) ? c.Split(',') : [c]))
            {
                if (!Form.Fill(change))
                {
                    throw new InvalidOperationException($"The form did not take {change}.");
                }
            }
        }

        public async Task ReviewAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Form.WhenCheckedAsync();
        }

        public async Task SaveAsync()
        {
            Actions.ConfirmCommand.Execute(null);
            await Run;
        }

        // Someone else saves the item: it has a new revision, and a PATCH that tests the old one is refused.
        public void TheyChange(Action<JsonNode> change)
        {
            Change(Fixtures, Tab.Id, change);
            Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Conflict : null;
        }

        public void TheyAccept() => Fixtures.Capture.Status = null;

        // The save answers the whole item with its next revision, and so does every read after it.
        public void Answers(Action<JsonNode> change)
        {
            var details = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "workitems", "details.json")))!;
            var item = details["value"]!.AsArray().Single(i => i!["id"]!.GetValue<int>() == Tab.Id)!;
            item["rev"] = item["rev"]!.GetValue<int>() + 1;
            change(item);
            Change(Fixtures, Tab.Id, change);
            var lists = Fixtures.Capture.MapBody!;
            Fixtures.Capture.MapBody = (uri, body) => uri.Contains($"/workitems/{Tab.Id}?", StringComparison.Ordinal) ? item.ToJsonString() : lists(uri, body);
        }

        public static void Change(DefaultFixtures fixtures, int id, Action<JsonNode> change) =>
            fixtures.Capture.MapBody = (uri, body) =>
            {
                if (!uri.Contains("workitemsbatch", StringComparison.Ordinal))
                {
                    return body;
                }

                var read = JsonNode.Parse(body)!;
                foreach (var item in read["value"]!.AsArray().Where(i => i!["id"]!.GetValue<int>() == id && i["fields"]!["System.Title"] is not null))
                {
                    item!["rev"] = item["rev"]!.GetValue<int>() + 1;
                    change(item);
                }

                return read.ToJsonString();
            };

        public async ValueTask DisposeAsync()
        {
            Actions.CancelCommand.Execute(null);
            await Run;
            Tab.Dispose();
            Services.Dispose();
            Fixtures.Dispose();
        }
    }
}
