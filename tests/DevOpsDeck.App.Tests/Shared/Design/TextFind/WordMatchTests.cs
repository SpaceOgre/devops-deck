using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Tests.Shared.Design.TextFind;

/// <summary>The matching word as a plain class: which word a caret or a selection gives, and where else it is a whole word.</summary>
public class WordMatchTests
{
    private static List<CharRange> Places(string line, string word)
    {
        var found = new List<CharRange>();
        WordMatch.FindIn(line, word, found);
        return found;
    }

    [Test]
    [Arguments("var retryBudget = 3;", 4, "retryBudget")]
    [Arguments("var retryBudget = 3;", 9, "retryBudget")]
    [Arguments("var retryBudget = 3;", 15, "retryBudget")]
    [Arguments("var retryBudget = 3;", 0, "var")]
    [Arguments("tenant_id+1", 6, "tenant_id")]
    [Arguments("_limit--", 0, "_limit")]
    [Arguments("item2 = x", 2, "item2")]
    public async Task The_caret_in_or_right_after_an_identifier_gives_it(string line, int column, string word)
    {
        await Assert.That(WordMatch.WordAt(line, column)).IsEqualTo(word);
    }

    [Test]
    [Arguments("a = b;", 0)]
    [Arguments("var x = 3;", 16)]
    [Arguments("    return;", 2)]
    [Arguments("foo(); // bar", 5)]
    [Arguments("x => y", 2)]
    [Arguments("", 0)]
    [Arguments("abc", 7)]
    public async Task Whitespace_punctuation_one_letter_or_past_the_end_give_none(string line, int column)
    {
        await Assert.That(WordMatch.WordAt(line, column)).IsNull();
    }

    [Test]
    public async Task Letters_of_every_script_combining_marks_and_letters_past_the_bmp_count()
    {
        await Assert.That(WordMatch.WordAt("var größe = 1;", 6)).IsEqualTo("größe");
        await Assert.That(WordMatch.WordAt("π_r * 2", 0)).IsEqualTo("π_r");
        await Assert.That(WordMatch.WordAt("nai\u0308ve()", 2)).IsEqualTo("nai\u0308ve");

        // 𝑥𝑦 (mathematical italic, two surrogate pairs) is one identifier; the caret between a pair's halves too.
        const string math = "let \U0001D465\U0001D466 = 0";
        await Assert.That(WordMatch.WordAt(math, 4)).IsEqualTo("\U0001D465\U0001D466");
        await Assert.That(WordMatch.WordAt(math, 5)).IsEqualTo("\U0001D465\U0001D466");
        await Assert.That(WordMatch.IsWordChar("\uD835", 0)).IsFalse();
    }

    [Test]
    public async Task A_selection_gives_a_word_only_when_it_is_exactly_one_identifier()
    {
        await Assert.That(WordMatch.WordOf("retryBudget")).IsEqualTo("retryBudget");
        await Assert.That(WordMatch.WordOf("retry Budget")).IsNull();
        await Assert.That(WordMatch.WordOf("retryBudget;")).IsNull();
        await Assert.That(WordMatch.WordOf("a\nb")).IsNull();
        await Assert.That(WordMatch.WordOf("x")).IsNull();
        await Assert.That(WordMatch.WordOf("   ")).IsNull();
        await Assert.That(WordMatch.WordOf(null)).IsNull();
    }

    [Test]
    public async Task Occurrences_are_whole_words_and_case_counts()
    {
        const string line = "budget = Budget(budgets, _budget, budget_2, budget);";

        await Assert.That(Places(line, "budget")).IsEquivalentTo([new CharRange(0, 6), new CharRange(44, 6)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Places(line, "Budget")).IsEquivalentTo([new CharRange(9, 6)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Places("größer größe", "größe")).IsEquivalentTo([new CharRange(7, 5)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Places("x\U0001D465ab ab", "ab")).IsEquivalentTo([new CharRange(6, 2)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Places("abab ab", "ab")).IsEquivalentTo([new CharRange(5, 2)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
