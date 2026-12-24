using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>Filtering, order and the list's own state: opening, moving, choosing and closing.</summary>
public class MentionSuggestionsTests
{
    private static MentionPerson Person(int number, string name, string detail = "Reviewer") =>
        new(Guid.Parse($"5a3c1e00-0000-4000-8000-{number:D12}"), new PersonKey($"{number}", name), detail);

    private static readonly MentionPerson[] _carried =
        [Person(1, "Alex Example", "Author"), Person(2, "Tove Rosén"), Person(3, "Robin Sample")];

    private static readonly MentionPerson[] _team =
        [Person(4, "Rosa Example", "In your team"), Person(3, "Robin Sample", "In your team"), Person(5, "Åke Sample", "In your team")];

    private sealed class Source(params MentionPerson[] people) : IMentionSource
    {
        public int Asked { get; private set; }

        public TaskCompletionSource<MentionSourceResult>? Held { get; init; }

        public string? Note { get; init; }

        public Task<MentionSourceResult> LoadAsync()
        {
            Asked++;
            return Held?.Task ?? Task.FromResult<MentionSourceResult>(Note is null ? new MentionPeopleRead(people) : new MentionPeopleMissing(people, Note));
        }
    }

    private static string[] Names(IEnumerable<MentionMatch> matches) => [.. matches.Select(m => m.Person.Name)];

    [Test]
    public async Task A_query_matches_the_start_of_any_part_in_group_order_and_the_user_last()
    {
        var found = MentionFilter.Filter([_carried, _team], "ro", me: null);

        await Assert.That(Names(found)).IsEquivalentTo(["Robin Sample", "Tove Rosén", "Rosa Example"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        var everyone = MentionFilter.Filter([_carried, _team], string.Empty, me: _carried[0].Id);

        await Assert.That(Names(everyone)).IsEquivalentTo(
            ["Robin Sample", "Tove Rosén", "Rosa Example", "Åke Sample", "Alex Example"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Each_person_is_listed_once_in_the_first_group_that_has_them()
    {
        var robin = MentionFilter.Filter([_carried, _team], "robin", me: null).Single();

        await Assert.That(robin.Person.Detail).IsEqualTo("Reviewer");
    }

    [Test]
    [Arguments("ake", "Åke Sample", 0, 3)]
    [Arguments("ROSEN", "Tove Rosén", 5, 5)]
    [Arguments("robin s", "Robin Sample", 0, 7)]
    public async Task Case_and_accents_are_ignored_and_the_match_is_marked(string query, string name, int start, int length)
    {
        var found = MentionFilter.Filter([_carried, _team], query, me: null).Single();

        await Assert.That(found.Person.Name).IsEqualTo(name);
        await Assert.That((found.MatchStart, found.MatchLength)).IsEqualTo((start, length));
    }

    [Test]
    public async Task The_middle_of_a_part_and_a_person_without_an_id_do_not_match()
    {
        var unknown = new MentionPerson(Guid.Empty, new PersonKey("x", "Nobody Known"), "Reviewer");

        await Assert.That(MentionFilter.Filter([_carried], "obin", me: null)).IsEmpty();
        await Assert.That(MentionFilter.Filter([[unknown]], string.Empty, me: null)).IsEmpty();
    }

    private static (MentionDraft Draft, MentionSuggestions List) Open(MentionLookup lookup, string text)
    {
        var draft = new MentionDraft();
        var list = new MentionSuggestions(draft, lookup);
        draft.Update(text);
        list.Update(text.Length, typed: true);
        return (draft, list);
    }

    [Test]
    public async Task Nothing_is_asked_before_an_at_and_each_source_only_once()
    {
        var source = new Source(_carried);
        var (draft, list) = Open(new MentionLookup(null, [source]), "no mention here");
        await Assert.That(source.Asked).IsEqualTo(0);

        draft.Update("@r");
        list.Update(2, typed: true);
        draft.Update("@ro");
        list.Update(3, typed: true);

        await Assert.That(source.Asked).IsEqualTo(1);
        await Assert.That(list.Rows.Select(r => (r.Before, r.Match, r.After))).IsEquivalentTo([("", "Ro", "bin Sample"), ("Tove ", "Ro", "sén")], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_group_that_arrives_later_joins_the_open_list_and_keeps_the_chosen_row()
    {
        var held = new TaskCompletionSource<MentionSourceResult>();
        var (_, list) = Open(new MentionLookup(null, [new Source(_carried), new Source { Held = held }]), "@ro");
        list.Move(1);

        held.SetResult(new MentionPeopleMissing(_team, "A note."));
        await list.WhenLoadedAsync();

        await Assert.That(list.Rows.Count).IsEqualTo(3);
        await Assert.That(((MentionPersonRow)list.Rows[list.SelectedIndex]).Person.Name).IsEqualTo("Tove Rosén");
        await Assert.That(list.Note).IsEqualTo("A note.");
    }

    /// <summary>A finger may be on its way to a row: what comes later goes under it, and the next letter puts all in order.</summary>
    [Test]
    public async Task What_arrives_later_moves_no_row_that_is_there()
    {
        var held = new TaskCompletionSource<MentionSourceResult>();
        var (draft, list) = Open(new MentionLookup(null, [new Source { Held = held }, new Source(_team)]) { MostRows = 3 }, "@");
        var before = list.Rows.ToList();
        await Assert.That(before.Count).IsEqualTo(3);

        held.SetResult(new MentionPeopleRead(_carried));
        await list.WhenLoadedAsync();

        // The very same rows, so that they need not be drawn again.
        await Assert.That(list.Rows.Take(3).SequenceEqual(before)).IsTrue();
        await Assert.That(list.Rows.Skip(3).Select(r => r.Written)).IsEquivalentTo(["@Alex Example", "@Tove Rosén"]);
        draft.Update("@ro");
        list.Update(3, typed: true);
        await Assert.That(list.Rows.Select(r => r.Written)).IsEquivalentTo(["@Robin Sample", "@Tove Rosén", "@Rosa Example"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    /// <summary>Two people of one name are told apart also when the second comes later.</summary>
    [Test]
    public async Task A_second_person_of_a_name_that_arrives_later_is_told_apart_from_the_first()
    {
        var held = new TaskCompletionSource<MentionSourceResult>();
        var lookup = new MentionLookup(null, [new Source { Held = held }, new Source(Person(1, "Ann Lee", "In your team"))], id => $"{id:N}@example.test");
        var (_, list) = Open(lookup, "@an");
        held.SetResult(new MentionPeopleRead([Person(2, "Ann Lee", "Author")]));
        await list.WhenLoadedAsync();
        await Assert.That(list.Rows.Cast<MentionPersonRow>().Select(r => r.Detail == $"{r.Person.Id:N}@example.test")).IsEquivalentTo([true, true]);
    }

    /// <summary>Not at a letter, and only those with something missing.</summary>
    [Test]
    public async Task What_was_missing_is_asked_for_again_at_the_next_at()
    {
        var whole = new Source(_carried);
        var missing = new Source(_team) { Note = "A note." };
        var thrown = new Source { Held = new TaskCompletionSource<MentionSourceResult>() };
        thrown.Held.SetException(new InvalidOperationException("no"));
        var (draft, list) = Open(new MentionLookup(null, [whole, missing, thrown]), "@");
        foreach (var text in new[] { "@r", "@ro", "@r", "@", "@ro and ", "@ro and @" })
        {
            await Assert.That((whole.Asked, missing.Asked, thrown.Asked)).IsEqualTo((1, 1, 1)).Because(text);
            draft.Update(text);
            list.Update(text.Length, typed: true);
        }

        await Assert.That((whole.Asked, missing.Asked, thrown.Asked)).IsEqualTo((1, 2, 2));
    }

    [Test]
    public async Task Moving_stops_at_the_ends_and_accepting_closes()
    {
        var (_, list) = Open(new MentionLookup(null, [new Source(_carried)]), "hi @ro");

        list.Move(-1);
        await Assert.That(list.SelectedIndex).IsEqualTo(0);
        list.Move(1);
        list.Move(1);
        await Assert.That(list.SelectedIndex).IsEqualTo(1);

        var choice = list.Accept();

        await Assert.That((choice!.At, choice.Length, choice.Person!.Name)).IsEqualTo((3, 3, "Tove Rosén"));
        await Assert.That(list.IsOpen).IsFalse();
        await Assert.That(list.Accept()).IsNull();
    }

    [Test]
    public async Task No_match_closes_the_list()
    {
        var (draft, list) = Open(new MentionLookup(null, [new Source(_carried)]), "@ro");
        draft.Update("@rox");
        list.Update(4, typed: true);

        await Assert.That(list.IsOpen).IsFalse();
    }

    [Test]
    public async Task Moving_the_caret_never_opens_a_closed_list()
    {
        var draft = new MentionDraft();
        var list = new MentionSuggestions(draft, new MentionLookup(null, [new Source(_carried)]));
        draft.Update("@ro");
        list.Update(3, typed: false);

        await Assert.That(list.IsOpen).IsFalse();
    }

    [Test]
    public async Task A_list_closed_with_esc_stays_closed_for_that_at()
    {
        var (draft, list) = Open(new MentionLookup(null, [new Source(_carried)]), "@r");
        list.Dismiss();
        draft.Update("@ro");
        list.Update(3, typed: true);
        await Assert.That(list.IsOpen).IsFalse();

        // Text typed before it moves it.
        draft.Expect(0, 0, TextEditKind.Insert);
        draft.Update("so @ro");
        list.Update(6, typed: true);
        await Assert.That(list.IsOpen).IsFalse();

        // A new @ is another one.
        draft.Update("so @ro @ro");
        list.Update(10, typed: true);
        await Assert.That(list.IsOpen).IsTrue();
    }

    [Test]
    public async Task People_with_the_same_name_show_their_sign_in_names()
    {
        MentionPerson[] people = [Person(1, "Ann Lee", "Author"), Person(2, "Ann Lee"), Person(3, "Ana Other")];
        var lookup = new MentionLookup(null, [new Source(people)], id => id == people[0].Id ? "ann.lee@example.test" : id == people[1].Id ? "alee@example.test" : "ana@example.test");

        var (_, list) = Open(lookup, "@an");

        await Assert.That(list.Rows.Select(r => r.Detail)).IsEquivalentTo(
            ["ann.lee@example.test", "alee@example.test", "Reviewer"]);
    }

    [Test]
    public async Task A_shared_name_without_a_sign_in_name_keeps_why_they_are_offered()
    {
        var (_, list) = Open(new MentionLookup(null, [new Source(Person(1, "Ann Lee", "Author"), Person(2, "Ann Lee"))]), "@an");

        await Assert.That(list.Rows.Select(r => r.Detail)).IsEquivalentTo(["Author", "Reviewer"]);
    }

    [Test]
    [Arguments("@Robin", 3, "@Robin", 6)]
    [Arguments("@Robxx and", 4, "@Robxx", 6)]
    [Arguments("@Robin Sample", 3, "@Robin Sample", 13)]
    [Arguments("@Ro, too", 3, "@Ro", 3)]
    [Arguments("@Ro's", 3, "@Ro", 3)]
    public async Task Choosing_with_the_caret_inside_the_word_replaces_all_of_it(string text, int caret, string replaced, int length)
    {
        var draft = new MentionDraft();
        var list = new MentionSuggestions(draft, new MentionLookup(null, [new Source(_carried)]));
        draft.Update(text);
        list.Update(caret, typed: true);

        var choice = list.Accept()!;

        await Assert.That(draft.Text.Substring(choice.At, choice.Length)).IsEqualTo(replaced);
        await Assert.That(choice.Length).IsEqualTo(length);
    }

    [Test]
    public async Task A_source_that_throws_leaves_the_others_working()
    {
        var thrown = new Source { Held = new TaskCompletionSource<MentionSourceResult>() };
        thrown.Held.SetException(new InvalidOperationException("no"));

        var (_, list) = Open(new MentionLookup(null, [new Source(_carried), thrown]), "@ro");
        await list.WhenLoadedAsync();

        await Assert.That(list.IsOpen).IsTrue();
    }

    [Test]
    public async Task A_chosen_mention_does_not_open_the_list_again()
    {
        var (draft, list) = Open(new MentionLookup(null, [new Source(_carried)]), "@Robin Sample");
        draft.Mark(0, _carried[2].Id, "Robin Sample");
        list.Update(draft.Text.Length, typed: true);

        await Assert.That(list.IsOpen).IsFalse();
    }
}
