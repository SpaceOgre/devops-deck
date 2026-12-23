using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Tests.Shared.Lists;

public class WordTextTests
{
    [Test]
    [Arguments("Keep the budget\n\nMore", "Keep the budget")]
    [Arguments("Keep the budget\r\nMore", "Keep the budget")]
    [Arguments("One line", "One line")]
    [Arguments("", "")]
    [Arguments(null, "")]
    public async Task The_first_line_of_a_text(string? text, string expected) =>
        await Assert.That(WordText.FirstLine(text) ?? string.Empty).IsEqualTo(expected);

    [Test]
    [Arguments("", "and", "")]
    [Arguments("a", "and", "a")]
    [Arguments("a b", "and", "a and b")]
    [Arguments("a b c", "and", "a, b and c")]
    [Arguments("a b", "or", "a or b")]
    [Arguments("a b c d", "or", "a, b, c or d")]
    public async Task Names_are_joined_as_a_sentence_says_them(string names, string last, string expected)
    {
        await Assert.That(WordText.Join(names.Split(' ', StringSplitOptions.RemoveEmptyEntries), last)).IsEqualTo(expected);
    }

    [Test]
    public async Task A_count_has_its_noun_in_the_right_form()
    {
        await Assert.That(WordText.Count(0, "target")).IsEqualTo("0 targets");
        await Assert.That(WordText.Count(1, "target")).IsEqualTo("1 target");
        await Assert.That(WordText.Count(2, "repository", "repositories")).IsEqualTo("2 repositories");
        await Assert.That(WordText.Count(1, "repository", "repositories")).IsEqualTo("1 repository");
        await Assert.That(WordText.Count(1200, "day")).IsEqualTo("1200 days");
    }

    [Test]
    [Arguments("", "")]
    [Arguments("a", "A")]
    [Arguments("inspection under way", "Inspection under way")]
    [Arguments("Prod", "Prod")]
    [Arguments("ångström", "Ångström")]
    public async Task Only_the_first_letter_becomes_a_capital(string text, string expected)
    {
        await Assert.That(WordText.Capital(text)).IsEqualTo(expected);
    }
}
