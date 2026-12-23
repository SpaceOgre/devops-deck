using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>Every way the text changes, and the exact text sent after it.</summary>
public class MentionDraftTests
{
    private static readonly Guid _robin = Guid.Parse("5a3c1e00-0000-4000-8000-000000000002");
    private static readonly Guid _other = Guid.Parse("5a3c1e00-0000-4000-8000-00000000000a");

    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";
    private const string Other = "@<5A3C1E00-0000-4000-8000-00000000000A>";
    private const string Name = "Robin Sample";

    // "Hi @Robin Sample done", with Robin chosen at 3 (the mention is 3..16).
    private static MentionDraft Chosen()
    {
        var draft = new MentionDraft();
        draft.Update("Hi @Robin Sample done");
        draft.Mark(3, _robin, Name);
        return draft;
    }

    [Test]
    public async Task A_chosen_mention_is_sent_by_its_upper_case_id()
    {
        var draft = Chosen();

        await Assert.That(draft.Encode()).IsEqualTo($"Hi {Robin} done");
        await Assert.That(draft.Text).IsEqualTo("Hi @Robin Sample done");
    }

    [Test]
    public async Task A_name_typed_by_hand_stays_plain_text()
    {
        var draft = new MentionDraft();
        draft.Update("Hi @Robin Sample");

        await Assert.That(draft.Encode()).IsEqualTo("Hi @Robin Sample");
    }

    [Test]
    public async Task Choosing_marks_only_where_the_name_is()
    {
        var draft = new MentionDraft();
        draft.Update("Hi @Robin");
        draft.Mark(3, _robin, Name);
        draft.Mark(-1, _robin, Name);

        await Assert.That(draft.Ranges).IsEmpty();
    }

    [Test]
    public async Task Two_people_with_one_name_keep_their_own_ids()
    {
        var draft = new MentionDraft();
        draft.Update("@Robin Sample and @Robin Sample");
        draft.Mark(0, _robin, Name);
        draft.Mark(18, _other, Name);

        await Assert.That(draft.Encode()).IsEqualTo($"{Robin} and {Other}");

        draft.Expect(0, 13, TextEditKind.Insert);
        draft.Update(" and @Robin Sample");

        await Assert.That(draft.Encode()).IsEqualTo($" and {Other}");
    }

    [Test]
    [Arguments(0, 0, "Well, ", "Well, Hi @ done")]
    [Arguments(21, 21, " now", "Hi @ done now")]
    [Arguments(3, 3, "(", "Hi (@ done")]
    [Arguments(16, 16, "!", "Hi @! done")]
    [Arguments(0, 3, "", "@ done")]
    [Arguments(17, 21, "gone", "Hi @ gone")]
    public async Task An_edit_outside_a_mention_keeps_it(int start, int end, string inserted, string sent)
    {
        var draft = Chosen();
        draft.Expect(start, end, TextEditKind.Insert);
        draft.Update(draft.Text[..start] + inserted + draft.Text[end..]);

        await Assert.That(draft.Encode()).IsEqualTo(sent.Replace("@", Robin, StringComparison.Ordinal));
    }

    [Test]
    [Arguments(5, 5, "x")]
    [Arguments(4, 8, "")]
    [Arguments(10, 18, "?")]
    [Arguments(1, 5, "")]
    [Arguments(0, 21, "")]
    public async Task An_edit_inside_a_mention_makes_it_plain_text(int start, int end, string inserted)
    {
        var draft = Chosen();
        draft.Expect(start, end, TextEditKind.Insert);
        var text = draft.Text[..start] + inserted + draft.Text[end..];
        draft.Update(text);

        await Assert.That(draft.Ranges).IsEmpty();
        await Assert.That(draft.Encode()).IsEqualTo(text);
    }

    [Test]
    public async Task Backspace_and_delete_next_to_a_mention_are_placed_by_the_caret()
    {
        var draft = new MentionDraft();
        draft.Update("@Robin Sample  x");
        draft.Mark(0, _robin, Name);

        draft.Expect(15, 15, TextEditKind.Backspace);
        draft.Update("@Robin Sample x");
        draft.Expect(13, 13, TextEditKind.Delete);
        draft.Update("@Robin Samplex");

        // A word straight after it: the name.
        await Assert.That(draft.Encode()).IsEqualTo("@Robin Samplex");
        await Assert.That(draft.EndingAt(13)?.Id).IsEqualTo(_robin);
        await Assert.That(draft.EndingAt(12)).IsNull();
    }

    [Test]
    public async Task A_word_typed_against_the_at_sends_the_name_until_it_is_put_right()
    {
        var draft = Chosen();
        draft.Expect(3, 3, TextEditKind.Insert);
        draft.Update("Hi x@Robin Sample done");

        await Assert.That(draft.Active).IsEmpty();
        await Assert.That(draft.Encode()).IsEqualTo("Hi x@Robin Sample done");

        draft.Expect(4, 4, TextEditKind.Backspace);
        draft.Update("Hi @Robin Sample done");

        await Assert.That(draft.Encode()).IsEqualTo($"Hi {Robin} done");
    }

    [Test]
    public async Task A_mention_put_into_code_is_sent_as_the_name()
    {
        var draft = new MentionDraft();
        draft.Update("a @Robin Sample b");
        draft.Mark(2, _robin, Name);
        draft.Expect(0, 0, TextEditKind.Insert);
        draft.Update("`a @Robin Sample b");

        // One backtick is only a backtick.
        await Assert.That(draft.Encode()).IsEqualTo($"`a {Robin} b");

        draft.Expect(18, 18, TextEditKind.Insert);
        draft.Update("`a @Robin Sample b`");

        await Assert.That(draft.Encode()).IsEqualTo("`a @Robin Sample b`");
    }

    [Test]
    public async Task Two_mentions_side_by_side_are_both_sent()
    {
        var draft = new MentionDraft();
        draft.Update("@Robin Sample@Robin Sample");
        draft.Mark(0, _robin, Name);
        draft.Mark(13, _other, Name);

        await Assert.That(draft.Encode()).IsEqualTo(Robin + Other);
    }

    [Test]
    public async Task Undo_and_redo_bring_the_mentions_of_the_text_back()
    {
        var draft = Chosen();
        draft.Expect(5, 5, TextEditKind.Insert);
        draft.Update("Hi @Rxobin Sample done");

        draft.ExpectUndoRedo();
        draft.Update("Hi @Robin Sample done");
        await Assert.That(draft.Encode()).IsEqualTo($"Hi {Robin} done");

        draft.ExpectUndoRedo();
        draft.Update("Hi @Rxobin Sample done");
        await Assert.That(draft.Encode()).IsEqualTo("Hi @Rxobin Sample done");
    }

    [Test]
    public async Task A_cut_mention_pasted_again_stays_one()
    {
        var draft = Chosen();
        draft.Copy(3, 16);
        draft.Expect(3, 16, TextEditKind.Delete);
        draft.Update("Hi  done");
        await Assert.That(draft.Encode()).IsEqualTo("Hi  done");

        draft.ExpectPaste(8, 8);
        draft.Update("Hi  done@Robin Sample");
        // Glued to a word: the name, until there is a space.
        await Assert.That(draft.Encode()).IsEqualTo("Hi  done@Robin Sample");
        draft.Expect(8, 8, TextEditKind.Insert);
        draft.Update("Hi  done @Robin Sample");

        await Assert.That(draft.Encode()).IsEqualTo($"Hi  done {Robin}");
    }

    [Test]
    public async Task A_copied_mention_pasted_twice_names_the_person_each_time()
    {
        var draft = Chosen();
        draft.Copy(2, 17);
        draft.ExpectPaste(21, 21);
        draft.Update("Hi @Robin Sample done @Robin Sample ");

        await Assert.That(draft.Encode()).IsEqualTo($"Hi {Robin} done {Robin} ");
    }

    [Test]
    public async Task Other_text_pasted_is_plain()
    {
        var draft = Chosen();
        draft.Copy(0, 2);
        draft.ExpectPaste(21, 21);
        draft.Update("Hi @Robin Sample done @Robin Sample");

        await Assert.That(draft.Encode()).IsEqualTo($"Hi {Robin} done @Robin Sample");
    }

    [Test]
    public async Task A_change_with_no_key_to_go_by_keeps_no_mention_it_could_have_broken()
    {
        var draft = new MentionDraft();
        draft.Update("@Robin Sample");
        draft.Mark(0, _robin, Name);

        // The same characters could have gone in front of or inside the mention.
        draft.Update("@ @Robin Sample");

        await Assert.That(draft.Encode()).IsEqualTo("@ @Robin Sample");
    }

    [Test]
    public async Task Clearing_the_text_forgets_the_mentions()
    {
        var draft = Chosen();
        draft.Update(null);

        await Assert.That(draft.Ranges).IsEmpty();
        await Assert.That(draft.Encode()).IsEqualTo(string.Empty);
    }
}
