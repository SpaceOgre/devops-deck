using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// People and items in the long texts of Edit: what the box shows and what is sent, and that a person who was chosen is still
/// that person after a conflict, a closed form and a conversion. Story 4101's description names Noor Sample from the start.
/// </summary>
public partial class EditWorkItemTests
{
    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";
    private const string Rosa = "@<5A3C1E00-0000-4000-8000-000000000017>";
    private const string Noor = "@<5A3C1E00-0000-4000-8000-000000000011>";

    // Types at the end of a text and chooses the first that is suggested, as Enter and Tab do.
    private static async Task ChooseAsync(EditedText text, string typed)
    {
        var suggestions = text.Mentions.Session.Suggestions;
        text.Text += typed;
        suggestions.Update(text.Text.Length, typed: true);
        await suggestions.WhenLoadedAsync();
        if (suggestions.SelectedIndex < 0)
        {
            suggestions.Select(0);
        }

        text.Text = text.Mentions.Session.Put(suggestions.Accept() ?? throw new InvalidOperationException($"Nothing is suggested for {typed}.")).Text;
    }

    [Test]
    public async Task A_person_the_text_names_shows_by_name_and_goes_back_as_it_came()
    {
        await using var edit = await Edit.OpenAsync(4101);
        var text = edit.Form.Texts[0];

        await Assert.That(text.Text).Contains("@Noor Sample owns the ledger side.");
        await Assert.That(text.Text).DoesNotContain("@<");
        await Assert.That(text.Mine).IsEqualTo(edit.Row.PaneData!.Details!.Description!.Markdown);
        await Assert.That(text.MentionRanges.Select(r => text.Text.Substring(r.Start, r.Length))).IsEquivalentTo(["@Noor Sample"], CollectionOrdering.Matching);
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);

        text.Text += "\nOne more line";
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Note).IsNull();
        await Assert.That(edit.Patches[^1].Body).Contains($"{Escaped(Noor)} owns the ledger side.");
    }

    [Test]
    public async Task A_chosen_person_is_sent_by_id_and_the_review_names_only_who_and_what_is_new()
    {
        await using var edit = await Edit.OpenAsync(4101);
        var before = edit.Fixtures.Requests.Count;
        await ChooseAsync(edit.Form.Texts[0], "\nAsk @robin");
        await ChooseAsync(edit.Form.Texts[0], "about #4103");
        edit.Form.Texts[0].Text += "and !4821";
        await Assert.That(edit.Fixtures.Requests.Skip(before).Count(r => !r.Contains("/members", StringComparison.Ordinal))).IsEqualTo(0);
        await edit.ReviewAsync();

        var row = edit.Form.ReviewRows.Single();
        await Assert.That(row.Note).IsEqualTo("Mentions Robin Sample. Names work item #4103, which Azure DevOps may link to this one.");
        await Assert.That(row.Lines.Any(l => l.IsAdded && l.Text.StartsWith("Ask @Robin Sample about #4103 and !4821", StringComparison.Ordinal))).IsTrue();
        await edit.SaveAsync();
        await Assert.That(edit.Patches[^1].Body).Contains($"Ask {Escaped(Robin)} about #4103 and !4821");
        await Assert.That(edit.Patches[^1].Body).IsEqualTo(edit.Patches[^2].Body);
        await Assert.That(edit.Fixtures.Handler.Unmapped).IsEmpty();
    }

    [Test]
    public async Task A_name_typed_by_hand_is_sent_as_text()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("acceptance:Ask @Robin Sample");
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Note).IsNull();
        await Assert.That(edit.Patches[^1].Body).Contains("Ask @Robin Sample\"");
    }

    [Test]
    public async Task An_edit_laid_on_their_change_keeps_the_people_chosen()
    {
        await using var edit = await Edit.OpenAsync(4101);
        await ChooseAsync(edit.Form.Texts[1], "\nAsk @robin");
        edit.TheyChange(item =>
        {
            item["fields"]!["System.Title"] = "Their title";
            item["fields"]![Acceptance] = "Theirs";
        });
        await edit.ReviewAsync();
        edit.Form.ToggleTheirsCommand.Execute(null);
        edit.Form.KeepMineCommand.Execute(null);

        await Assert.That(edit.Form.TitleText).IsEqualTo("Their title");
        await Assert.That(edit.Form.Texts[1].Text).EndsWith("Ask @Robin Sample ");
        edit.TheyAccept();
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Note).IsEqualTo("Mentions Robin Sample.");
        await edit.SaveAsync();
        await Assert.That(edit.Patches[^1].Body).Contains($"Ask {Escaped(Robin)} ");
        await Assert.That(edit.Patches[^1].Body).DoesNotContain("Their title");
    }

    [Test]
    public async Task A_conflict_found_at_the_save_and_a_closed_form_keep_the_people_chosen()
    {
        // Known from the team only: the name comes from what is kept, not from the item.
        await using var edit = await Edit.OpenAsync(4101);
        await ChooseAsync(edit.Form.Texts[1], "\nAsk @rosa");
        await edit.ReviewAsync();
        edit.TheyChange(item => item["fields"]!["System.Title"] = "Their title");
        var form = edit.Form;
        edit.Actions.ConfirmCommand.Execute(null);
        await Support.Wait.UntilAsync(() => form.HasConflict && ReferenceEquals(edit.Actions.PendingForm, form), "the form open again");
        await Assert.That(form.Texts[1].Mine).EndsWith($"Ask {Rosa} ");

        edit.Actions.CancelCommand.Execute(null);
        await edit.Run;
        await edit.ReopenAsync();
        await Assert.That(edit.Form).IsNotEqualTo(form);
        await Assert.That(edit.Form.Texts[1].Text).EndsWith("Ask @Rosa Example ");
        await Assert.That(edit.Form.Texts[1].Mine).EndsWith($"Ask {Rosa} ");
    }

    [Test]
    public async Task Their_change_is_shown_with_names()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("title:Mine");
        edit.TheyChange(item => item["fields"]![Acceptance] = $"{Noor} decides");
        await edit.ReviewAsync();
        var lines = edit.Form.TheirChanges.Single(c => c.Field == Acceptance).Lines;
        await Assert.That(lines.Where(l => l.IsAdded).Select(l => l.Text)).IsEquivalentTo(["@Noor Sample decides"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_mention_goes_from_one_text_to_the_other_and_from_a_comment()
    {
        await using var edit = await Edit.OpenAsync(4101);
        await ChooseAsync(edit.Form.Texts[1], "\nAsk @rosa");
        var from = edit.Form.Texts[1].Mentions.Session.Draft;
        from.Copy(from.Text.Length - "@Rosa Example ".Length, from.Text.Length);
        var to = edit.Form.Texts[0];
        to.Mentions.Session.Draft.ExpectPaste(to.Text.Length, to.Text.Length);
        to.Text += "@Rosa Example ";

        // The comments of the same connection share it.
        await Assert.That(to.Mine).EndsWith($"{Rosa} ");
        await Assert.That(DevOpsDeck.App.Shared.Mentions.MentionSources.For(
            edit.Fixtures.Connection, () => throw new InvalidOperationException(), new MemoryLog()).Clip).IsSameReferenceAs(edit.Fixtures.Connection.Session.MentionClip);
    }

    [Test]
    public async Task Taking_theirs_drops_mine_and_who_it_named()
    {
        await using var edit = await Edit.OpenAsync(4101);
        await ChooseAsync(edit.Form.Texts[1], "\nAsk @robin");
        edit.TheyChange(item => item["fields"]![Acceptance] = $"{Noor} decides");
        await edit.ReviewAsync();
        edit.Form.ToggleTheirsCommand.Execute(null);
        edit.Fill("use-theirs");

        await Assert.That(edit.Form.Texts[1].Text).IsEqualTo("@Noor Sample decides");
        await Assert.That(edit.Form.Texts[1].Mine).IsEqualTo($"{Noor} decides");
        await Assert.That(edit.Form.Changes.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_converted_text_takes_a_person_in_the_form_of_Markdown()
    {
        await using var edit = await OpenOldAsync();
        edit.Fill("convert");
        await ChooseAsync(edit.Form.Texts[0], "\n\nAsk @robin");
        await edit.ReviewAsync();
        await Assert.That(edit.Form.ReviewRows.Single().Note).IsEqualTo(
            "It uses the older formatting (HTML). Saving turns it into Markdown for good. Mentions Robin Sample.");
        await Assert.That(edit.Patches[^1].Body).Contains($"Ask {Escaped(Robin)} ");
        await Assert.That(edit.Patches[^1].Body).Contains("\"path\":\"/multilineFieldsFormat/System.Description\",\"value\":\"Markdown\"");
        await Assert.That(edit.Patches[^1].Body).DoesNotContain("data-vss-mention");
    }

    [Test]
    public async Task Esc_closes_the_suggestions_before_the_form()
    {
        await using var edit = await Edit.OpenAsync(4101);
        edit.Fill("acceptance:Ask @rob");
        var suggestions = edit.Actions.Typing!.Suggestions;
        suggestions.Update("Ask @rob".Length, typed: true);
        await edit.Actions.WhenFormIdleAsync();
        await Assert.That(suggestions.IsShown).IsTrue();

        edit.Actions.Escape();
        await Assert.That(suggestions.IsShown).IsFalse();
        await Assert.That(edit.Actions.PendingForm).IsNotNull();
        edit.Actions.Escape();
        await edit.Run;
        await Assert.That(edit.Actions.PendingForm).IsNull();
    }

    // As the request's JSON has it.
    private static string Escaped(string text) => System.Text.Json.JsonSerializer.Serialize(text).Trim('"');
}
