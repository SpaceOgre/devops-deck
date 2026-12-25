using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary><c>#</c> and <c>!</c> beside <c>@</c>: where they open the list, what matches, choosing and searching. <c>|</c> marks the caret.</summary>
public class MentionItemsTests
{
    private static readonly MentionPerson _robin = new(Guid.Parse("5a3c1e00-0000-4000-8000-000000000002"), new PersonKey("2", "Robin Sample"), "Reviewer");

    private static MentionItem Item(int id, string title, MentionKind kind = MentionKind.WorkItem, string? by = null, bool isMine = false) =>
        new(new MarkdownMention(kind, id, title, "Icon.Bug", null, "Active", null, StatusKind.Neutral), by, isMine);

    private sealed class Items(params MentionItem[] held) : IMentionItems
    {
        public int Searched { get; private set; }

        public Func<string, Task<MentionSearch>> Search { get; init; } = _ => Task.FromResult<MentionSearch>(new MentionItemsFound([], null));

        public IReadOnlyList<MentionItem> Held(MentionKind kind) => [.. held.Where(i => i.Shown.Kind == kind)];

        public Task<MentionSearch> SearchAsync(string words)
        {
            Searched++;
            return Search(words);
        }
    }

    private sealed class People(params MentionPerson[] people) : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync() => Task.FromResult<MentionSourceResult>(new MentionPeopleRead(people));
    }

    private static MentionSession Session(IMentionItems? items) => new(new MentionLookup(null, [new People(_robin)]) { Items = items });

    private static MentionSuggestions Type(MentionSession session, string text)
    {
        session.Draft.Update(text);
        session.Suggestions.Update(text.Length, typed: true);
        return session.Suggestions;
    }

    [Test]
    [Arguments("#|", 0, "", '#')]
    [Arguments("See #41|", 4, "41", '#')]
    [Arguments("See #exp wor|", 4, "exp wor", '#')]
    [Arguments("(!48|)", 1, "48", '!')]
    [Arguments("[x] (#4|", 5, "4", '#')]
    [Arguments("[x](y) (#4|", 8, "4", '#')]
    [Arguments("line\n!web|", 5, "web", '!')]
    [Arguments("#41|01", 0, "41", '#')]
    [Arguments("Ask @ro|", 4, "ro", '@')]
    [Arguments("@Robin Sample! #4|", 15, "4", '#')]
    [Arguments("#4101 and !4|", 10, "4", '!')]
    public async Task The_list_opens(string marked, int at, string query, char mark) =>
        await Assert.That(Find(marked)).IsEqualTo(new MentionTrigger(at, query, mark));

    [Test]
    [Arguments("# |")]
    [Arguments("# Head|")]
    [Arguments("##|")]
    [Arguments("## Head|")]
    [Arguments("Good!|")]
    [Arguments("Good! Now|")]
    [Arguments("![|")]
    [Arguments("![alt|")]
    [Arguments("C#|")]
    [Arguments("a#4|")]
    [Arguments("`#41|`")]
    [Arguments("`!48|")]
    [Arguments("```\n#41|\n```")]
    [Arguments("#41\nnext|")]
    [Arguments("[x](#|")]
    [Arguments("[x](#part|")]
    [Arguments("[x](<#4|")]
    [Arguments("[x](!4|")]
    [Arguments("[x](@ro|")]
    public async Task The_list_does_not_open(string marked) => await Assert.That(Find(marked)).IsNull();

    private static MentionTrigger? Find(string marked)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        return MentionSyntax.Find(marked.Remove(caret, 1), caret, MentionSyntax.AllMarks);
    }

    [Test]
    public async Task Without_items_only_people_open_it()
    {
        await Assert.That(Type(Session(null), "#4").IsShown).IsFalse();
        await Assert.That(Type(Session(null), "!4").IsShown).IsFalse();
        await Assert.That(Type(Session(null), "@r").IsShown).IsTrue();
    }

    [Test]
    public async Task Numbers_come_first_then_titles_that_start_then_words_then_the_rest()
    {
        MentionItem[] items =
        [
            Item(1, "An export worker"), Item(2, "Reexport"), Item(3, "Export page"), Item(3, "Export page"), Item(4, "Éxport log"), Item(5, "Other", by: "Expo Sample"),
        ];
        await Assert.That(MentionItemFilter.Filter(items, "exp").Select(m => m.Item.Shown.Id)).IsEquivalentTo([3, 4, 1, 2, 5], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(MentionItemFilter.Filter([Item(412, "a"), Item(41, "b"), Item(7, "41 days")], "41").Select(m => m.Item.Shown.Id))
            .IsEquivalentTo([41, 412, 7], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var match = MentionItemFilter.Filter(items, "worker").Single();
        await Assert.That((match.MatchStart, match.MatchLength)).IsEqualTo((10, 6));
    }

    [Test]
    [Arguments("See #4001", "See #4001 ")]
    [Arguments("See #exp", "See #4101 ")]
    public async Task A_chosen_item_is_its_number_and_a_space(string typed, string wanted)
    {
        var session = Session(new Items(Item(4101, "Export"), Item(4001, "Import")));
        Type(session, typed);
        var (text, caret) = session.Put(session.Suggestions.Accept()!);
        await Assert.That(text).IsEqualTo(wanted);
        await Assert.That(caret).IsEqualTo(wanted.Length);
        await Assert.That(session.Draft.Encode()).IsEqualTo(wanted);
        await Assert.That(session.Draft.Ranges).IsEmpty();
    }

    /// <summary>A space or a line break that is there is not doubled, and the caret never goes to the next line.</summary>
    [Test]
    public async Task What_follows_stays()
    {
        foreach (var (after, caretAfter) in new[] { (" works", 1), ("\nworks", 0) })
        {
            var session = Session(null);
            session.Draft.Update("Ask @ro" + after);
            session.Suggestions.Update(7, typed: true);
            var (text, caret) = session.Put(session.Suggestions.Accept()!);
            await Assert.That(text).IsEqualTo("Ask @Robin Sample" + after);
            await Assert.That(caret).IsEqualTo("Ask @Robin Sample".Length + caretAfter);
            await Assert.That(session.Draft.Encode()).IsEqualTo($"Ask {MarkdownMentions.Written(_robin.Id)}{after}");
        }
    }

    [Test]
    public async Task A_number_that_is_not_held_and_a_sentence_that_goes_on_close_it()
    {
        var items = new Items(Item(4101, "Export worker"));
        await Assert.That(Type(Session(items), "#999").IsShown).IsFalse();
        await Assert.That(Type(Session(items), "#4101 is").IsShown).IsFalse();
        await Assert.That(Type(Session(items), "!4101").IsShown).IsFalse();
        await Assert.That(Type(Session(items), "#zebra").SearchFor).IsEqualTo("zebra");
        await Assert.That(items.Searched).IsEqualTo(0);
    }

    [Test]
    public async Task What_a_search_found_is_listed_also_when_no_title_has_the_words()
    {
        var items = new Items(Item(1, "Zebra page")) { Search = _ => Task.FromResult<MentionSearch>(new MentionItemsFound([Item(1, "Zebra page"), Item(9, "Stripes")], "More")) };
        var session = Session(items);
        var list = Type(session, "#zebra");
        await list.SearchAsync();
        await Assert.That(list.Rows.Select(r => r.Written)).IsEquivalentTo(["#1", "#9"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That((list.Note, list.SearchFor)).IsEqualTo(("More", null));

        // Another word is another search; what was found stays held.
        Type(session, "#str");
        await Assert.That(list.Rows.Single().Written).IsEqualTo("#9");
        await Assert.That((list.Note, list.SearchFor)).IsEqualTo((null, "str"));
    }

    [Test]
    public async Task A_search_without_an_answer_or_a_find_says_which()
    {
        foreach (var (typed, hasFailed, wanted) in new[] { ("#zebra", false, "No other work items found."), ("#zebra", true, "Note"), ("#lion", false, "Note") })
        {
            var list = Type(Session(new Items(Item(1, "Zebra page")) { Search = _ => Task.FromResult<MentionSearch>(hasFailed ? new MentionSearchFailed("Note") : new MentionItemsFound([], "Note")) }), typed);
            await list.SearchAsync();
            await Assert.That(list.Note).IsEqualTo(wanted);
            await Assert.That(list.IsShown).IsTrue();

            // One that failed can be asked for again.
            await Assert.That(list.SearchFor).IsEqualTo(hasFailed ? "zebra" : null);
            await Assert.That(list.IsSearching).IsFalse();
        }
    }

    [Test]
    public async Task A_search_that_failed_is_tried_again_and_its_answer_comes_under_the_rows()
    {
        var answers = new Queue<MentionSearch>([new MentionSearchFailed("Why"), new MentionItemsFound([Item(9, "Zebra")], null)]);
        var items = new Items(Item(1, "The zebra page")) { Search = _ => Task.FromResult(answers.Dequeue()) };
        var list = Type(Session(items), "#zebra");
        var first = list.Rows[0];
        await list.SearchAsync();
        await list.SearchAsync();
        await Assert.That(items.Searched).IsEqualTo(2);
        await Assert.That((list.Note, list.SearchFor)).IsEqualTo((null, null));
        await Assert.That(ReferenceEquals(list.Rows[0], first)).IsTrue();
        await Assert.That(list.Rows.Select(r => r.Written)).IsEquivalentTo(["#1", "#9"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    /// <summary>The person typed on while it ran: the list is about the new words, and the old answer opens nothing.</summary>
    [Test]
    public async Task An_answer_that_comes_late_opens_no_closed_list()
    {
        var answer = new TaskCompletionSource<MentionSearch>();
        var session = Session(new Items { Search = _ => answer.Task });
        var list = Type(session, "#zebra");
        var searching = list.SearchAsync();
        await Assert.That(list.IsSearching).IsTrue();
        await list.SearchAsync();
        list.Dismiss();
        answer.SetResult(new MentionItemsFound([Item(9, "Zebra")], null));
        await searching;
        await Assert.That(list.IsShown).IsFalse();
        await Assert.That(list.Rows).IsEmpty();
    }

    [Test]
    public async Task A_restored_text_has_only_the_people_whose_names_stand_there()
    {
        var draft = new MentionDraft();
        MentionRange At(int start, string name = "Robin Sample", int? length = null) => new(start, length ?? name.Length + 1, _robin.Id, name);
        draft.Restore("@Robin Sample @Robin Sample", [At(14), At(0), At(3), At(15), At(40), At(-1), At(0, "Robin"), At(0, length: 3), At(0, string.Empty)]);
        await Assert.That(draft.Ranges).IsEquivalentTo([At(0), At(14)]);
        draft.Restore("@Rosie Sample", [At(0)]);
        await Assert.That(draft.Ranges).IsEmpty();
        draft.Restore("@Robin Sample", []);
        await Assert.That(draft.Encode()).IsEqualTo("@Robin Sample");
    }

    /// <summary>The numbers and what follows them are never cut, and the rows are at most as many as the list draws.</summary>
    [Test]
    public async Task At_most_so_many_rows()
    {
        var session = new MentionSession(new MentionLookup(null, []) { Items = new Items([.. Enumerable.Range(1, 50).Select(i => Item(i, "Export"))]), MostRows = 30 });
        await Assert.That(Type(session, "#exp").Rows.Count).IsEqualTo(30);
    }

    /// <summary>The word after the caret is another one once a space ended what was typed: it is never taken.</summary>
    [Test]
    [Arguments("#export |now broken", "#4101 now broken")]
    [Arguments("!retry |now broken", "!4821 now broken")]
    [Arguments("@Robin |now broken", "@Robin Sample now broken")]
    [Arguments("#exp|ort now", "#4101 now")]
    [Arguments("@Robin |Sample now", "@Robin Sample now")]
    [Arguments("@Robin |Samples now", "@Robin Sample Samples now")]
    public async Task Choosing_takes_no_word_after_a_space(string marked, string wanted)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        var session = Session(new Items(Item(4101, "Export worker"), Item(4821, "Retry budget", MentionKind.PullRequest)));
        session.Draft.Update(marked.Remove(caret, 1));
        session.Suggestions.Update(caret, typed: true);
        await Assert.That(session.Put(session.Suggestions.Accept()!).Text).IsEqualTo(wanted);
    }

    [Test]
    [Arguments("#", false)]
    [Arguments("!", false)]
    [Arguments("Super !", false)]
    [Arguments("#4", false)]
    [Arguments("#410", false)]
    [Arguments("!48", false)]
    [Arguments("#4101", true)]
    [Arguments("!4821", true)]
    [Arguments("#exp", true)]
    [Arguments("#4 d", true)]
    [Arguments("@", true)]
    public async Task Nothing_is_selected_for_a_number_that_is_only_begun(string typed, bool isSelected)
    {
        var list = Type(Session(new Items(Item(4101, "Export"), Item(4102, "4 days"), Item(4821, "Retry", MentionKind.PullRequest))), typed);
        await Assert.That(list.IsOpen).IsTrue();
        await Assert.That((list.SelectedIndex, list.TakesEnter)).IsEqualTo((isSelected ? 0 : -1, isSelected));
        if (!isSelected)
        {
            await Assert.That(list.Accept()).IsNull();
            await Assert.That(list.Move(-1)).IsFalse();
            await Assert.That(list.Move(1)).IsTrue();
            await Assert.That(list.SelectedIndex).IsEqualTo(0);
        }
    }

    [Test]
    public async Task What_the_keys_chose_for_a_number_stays_until_the_next_digit()
    {
        var session = Session(new Items(Item(4101, "Export"), Item(4102, "Import"), Item(410, "Exact")));
        var list = Type(session, "#4");
        list.Move(1);
        list.Move(1);
        list.Update(2, typed: false);
        await Assert.That(list.SelectedIndex).IsEqualTo(1);

        Type(session, "#41");
        await Assert.That(list.SelectedIndex).IsEqualTo(-1);
        list.Move(1);
        list.Move(1);
        Type(session, "#410");
        await Assert.That(list.Rows[list.SelectedIndex].Written).IsEqualTo("#410");
    }

    [Test]
    public async Task A_mark_inside_a_chosen_name_opens_nothing()
    {
        var team = new MentionPerson(Guid.Parse("5a3c1e00-0000-4000-8000-000000000009"), new PersonKey("9", "Team #1"), "Reviewer");
        var session = new MentionSession(new MentionLookup(null, [new People(team)]) { Items = new Items(Item(1, "Export"), Item(12, "Import")) });
        Type(session, "Ask @te");
        var (text, _) = session.Put(session.Suggestions.Accept()!);
        await Assert.That(text).IsEqualTo("Ask @Team #1 ");
        foreach (var caret in new[] { "Ask @Team #".Length, "Ask @Team #1".Length, text.Length })
        {
            session.Suggestions.Update(caret, typed: true);
            await Assert.That(session.Suggestions.IsShown).IsFalse();
        }

        // Typed by hand it is only text, with a number in it.
        await Assert.That(Type(Session(new Items(Item(1, "Export"))), "Ask Team #1").IsShown).IsTrue();
    }

    [Test]
    public async Task The_keys_reach_the_search_below_the_rows_and_only_they_do()
    {
        var session = Session(new Items(Item(4101, "Export"), Item(4102, "Exports")));
        var list = Type(session, "#exp");
        await Assert.That((list.SelectedIndex, list.IsSearchSelected)).IsEqualTo((0, false));

        list.Move(1);
        await Assert.That(list.Move(1)).IsTrue();
        await Assert.That((list.SelectedIndex, list.IsSearchSelected)).IsEqualTo((-1, true));
        await Assert.That(list.Accept()).IsNull();
        list.Move(1);
        await Assert.That(list.IsSearchSelected).IsTrue();
        list.Move(-1);
        await Assert.That((list.SelectedIndex, list.IsSearchSelected)).IsEqualTo((1, false));

        // Another letter is about other words: back to the first row.
        list.Move(1);
        Type(session, "#expo");
        await Assert.That((list.SelectedIndex, list.IsSearchSelected)).IsEqualTo((0, false));

        // The search alone is not chosen for the person, and Up leaves the box its key.
        Type(session, "#exposure");
        await Assert.That((list.IsOpen, list.IsShown, list.IsSearchSelected)).IsEqualTo((false, true, false));
        await Assert.That(list.Move(-1)).IsFalse();
        await Assert.That(list.Move(1)).IsTrue();
        await Assert.That(list.IsSearchSelected).IsTrue();
        await Assert.That(list.Move(-1)).IsFalse();
        list.Dismiss();
        await Assert.That((list.IsShown, list.IsSearchSelected)).IsEqualTo((false, false));
    }

    [Test]
    public async Task After_a_search_the_keys_are_on_what_it_found()
    {
        var answer = new TaskCompletionSource<MentionSearch>();
        var session = Session(new Items(Item(4101, "Export")) { Search = _ => answer.Task });
        var list = Type(session, "#exp");
        list.Move(1);
        var searching = list.SearchAsync();
        await Assert.That((list.IsSearching, list.IsSearchSelected, list.WhenLoadedAsync().IsCompleted)).IsEqualTo((true, true, false));
        answer.SetResult(new MentionItemsFound([Item(4101, "Export"), Item(4200, "Export log")], null));
        await searching;

        await Assert.That((list.IsSearchSelected, list.SelectedIndex)).IsEqualTo((false, 1));
        await Assert.That(((MentionItemRow)list.Rows[1]).Item.Id).IsEqualTo(4200);
    }

    [Test]
    public async Task A_search_begun_by_a_tap_leaves_the_first_row_selected()
    {
        var session = Session(new Items(Item(4101, "Export")) { Search = _ => Task.FromResult<MentionSearch>(new MentionItemsFound([Item(4200, "Export log")], null)) });
        var list = Type(session, "#exp");
        await list.SearchAsync();
        await Assert.That((list.Rows.Count, list.SelectedIndex)).IsEqualTo((2, 0));
    }

    [Test]
    public async Task Of_very_many_held_the_nearest_are_listed_and_what_a_search_found_all_the_same()
    {
        var held = Enumerable.Range(1000, 200).Select(i => Item(i, "Export")).ToArray();
        var list = Type(Session(new Items([.. held, Item(4200, "Export log")])
        {
            Search = _ => Task.FromResult<MentionSearch>(new MentionItemsFound([Item(4200, "Export log")], null)),
        }), "#exp");
        await Assert.That(list.Rows.Count).IsEqualTo(MentionSuggestions.MostHeld);
        await list.SearchAsync();
        await Assert.That(list.Rows.Cast<MentionItemRow>().Select(r => r.Item.Id)).Contains(4200);
    }
}
