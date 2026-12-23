using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>A wrong mention is public: the ways a message could name the wrong person, or show an id to its readers.</summary>
public class MentionSafetyTests
{
    private static readonly Guid _first = Guid.Parse("5a3c1e00-0000-4000-8000-000000000002");
    private static readonly Guid _second = Guid.Parse("5a3c1e00-0000-4000-8000-00000000000a");

    private const string First = "@<5A3C1E00-0000-4000-8000-000000000002>";

    private static void Change(MentionDraft draft, string text, int? start = null, int? end = null)
    {
        draft.Expect(start ?? draft.Text.Length, end ?? draft.Text.Length, TextEditKind.Insert);
        draft.Update(text);
    }

    private static void Undo(MentionDraft draft, string text)
    {
        draft.ExpectUndoRedo();
        draft.Update(text);
    }

    private static void Pick(MentionDraft draft, Guid id, string name = "Ann Lee")
    {
        Change(draft, "@" + name + " ", 0, draft.Text.Length);
        draft.Mark(0, id, name);
    }

    [Test]
    public async Task Undo_to_a_text_that_named_two_people_names_neither()
    {
        var draft = new MentionDraft();
        Pick(draft, _first);
        Change(draft, string.Empty, 0, draft.Text.Length);
        Pick(draft, _second);
        Change(draft, string.Empty, 0, draft.Text.Length);

        Undo(draft, "@Ann Lee ");

        await Assert.That(draft.Encode()).IsEqualTo("@Ann Lee ");
    }

    [Test]
    public async Task Undo_to_a_name_typed_by_hand_does_not_make_it_a_mention()
    {
        var draft = new MentionDraft();
        Change(draft, "@Ann Lee ");
        Change(draft, string.Empty, 0, draft.Text.Length);
        Pick(draft, _first);
        Change(draft, string.Empty, 0, draft.Text.Length);

        Undo(draft, "@Ann Lee ");

        await Assert.That(draft.Encode()).IsEqualTo("@Ann Lee ");
    }

    [Test]
    public async Task A_change_without_a_key_back_to_a_text_that_named_another_person_names_neither()
    {
        var draft = new MentionDraft();
        Change(draft, "a ");
        Change(draft, "a @Ann Lee");
        draft.Mark(2, _first, "Ann Lee");
        Change(draft, "b ", 0, draft.Text.Length);
        Change(draft, "b @Ann Lee");
        draft.Mark(2, _second, "Ann Lee");

        // The context menu's Undo gives no key to go by.
        draft.Update("a @Ann Lee");

        await Assert.That(draft.Encode()).IsEqualTo("a @Ann Lee");
    }

    [Test]
    public async Task Without_a_key_a_mention_is_kept_only_where_the_change_cannot_be_read_another_way()
    {
        var draft = new MentionDraft();
        Change(draft, "@Ann Lee @Ann Lee ");
        draft.Mark(0, _first, "Ann Lee");
        draft.Mark(9, _second, "Ann Lee");

        draft.Update("@Ann Lee ");

        await Assert.That(draft.Encode()).IsEqualTo("@Ann Lee ");
    }

    [Test]
    [Arguments("> ```\n> @Ann Lee\n> ```")]
    [Arguments("- item\n\n  ```\n  @Ann Lee\n  ```")]
    [Arguments(">     @Ann Lee")]
    [Arguments("<!-- @Ann Lee -->")]
    [Arguments("[see @Ann Lee](https://example.test/)")]
    [Arguments("<code>@Ann Lee</code>")]
    public async Task A_mention_the_preview_would_not_show_is_sent_as_the_name(string text)
    {
        var draft = new MentionDraft();
        Change(draft, text);
        draft.Mark(text.IndexOf('@', StringComparison.Ordinal), _first, "Ann Lee");

        await Assert.That(draft.Encode()).IsEqualTo(text);
    }

    [Test]
    [Arguments("- item\n    @Ann Lee")]
    [Arguments("1. item\n\n    @Ann Lee")]
    [Arguments("> quoted @Ann Lee")]
    [Arguments("| a |\n|---|\n| @Ann Lee |")]
    [Arguments("**@Ann Lee**")]
    public async Task A_mention_the_preview_shows_is_sent_by_id(string text)
    {
        var draft = new MentionDraft();
        Change(draft, text);
        draft.Mark(text.IndexOf('@', StringComparison.Ordinal), _first, "Ann Lee");

        await Assert.That(draft.Encode()).IsEqualTo(text.Replace("@Ann Lee", First, StringComparison.Ordinal));
    }

    [Test]
    [Arguments("foo")]
    [Arguments("2")]
    [Arguments("é")]
    public async Task A_word_typed_straight_after_a_mention_sends_the_name(string word)
    {
        var draft = new MentionDraft();
        Change(draft, "@Ann Lee");
        draft.Mark(0, _first, "Ann Lee");
        Change(draft, "@Ann Lee" + word);

        await Assert.That(draft.Encode()).IsEqualTo("@Ann Lee" + word);
    }

    [Test]
    [Arguments(",")]
    [Arguments(".")]
    [Arguments("'s")]
    [Arguments(")")]
    public async Task Punctuation_straight_after_a_mention_is_fine(string after)
    {
        var draft = new MentionDraft();
        Change(draft, "@Ann Lee");
        draft.Mark(0, _first, "Ann Lee");
        Change(draft, "@Ann Lee" + after);

        await Assert.That(draft.Encode()).IsEqualTo(First + after);
    }
}
