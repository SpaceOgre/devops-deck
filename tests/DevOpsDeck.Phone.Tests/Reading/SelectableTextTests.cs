using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.Reading;

namespace DevOpsDeck.Phone.Tests.Reading;

public sealed class SelectableTextTests
{
    private static SelectableText Text(params TextPiece[] pieces) => new(pieces);

    [Test]
    [Arguments("Index work item tags", 8, "work")]
    [Arguments("Index work item tags", 6, "work")]
    [Arguments("Index work item tags", 10, "work")]
    [Arguments("Index work item tags", 20, "tags")]
    [Arguments("It's 1.5 s, not 2.", 1, "It's")]
    [Arguments("It's 1.5 s, not 2.", 6, "1.5")]
    [Arguments("It's 1.5 s, not 2.", 18, "2")]
    [Arguments("reindex --tags", 9, "-")]
    [Arguments("a_name_of_code()", 4, "a_name_of_code")]
    [Arguments("Så här, Zoë", 9, "Zoë")]
    [Arguments("Done 👍🏽 now", 6, "👍🏽")]
    public async Task A_finger_on_a_text_selects_the_word_there(string text, int place, string word)
    {
        var whole = Text(new TextPiece(text, "\n"));
        await Assert.That(whole.Copy(whole.Word(0, place)!.Value)).IsEqualTo(word);
    }

    [Test]
    public async Task Where_nothing_is_written_there_is_no_word() => await Assert.That(Text(new TextPiece("", "\n")).Word(0, 0)).IsNull();

    /// <summary>Pulled past each other the two ends change places, also from one paragraph into another.</summary>
    [Test]
    public async Task A_part_goes_across_paragraphs_from_either_end()
    {
        var whole = Text(new TextPiece("It took 40 ms.", "\n"), new TextPiece("Is it removed?", "\n"));
        var (from, to) = (whole.At(0, 8), whole.At(1, 5));

        await Assert.That(whole.Copy(TextPart.Between(from, to))).IsEqualTo("40 ms.\nIs it");
        await Assert.That(TextPart.Between(to, from)).IsEqualTo(TextPart.Between(from, to));
        await Assert.That(whole.Copy(whole.All)).IsEqualTo("It took 40 ms.\nIs it removed?");
        await Assert.That(whole.In(0, TextPart.Between(from, to))).IsEqualTo(new TextPart(8, 14));
        await Assert.That(whole.In(1, TextPart.Between(from, to))).IsEqualTo(new TextPart(0, 5));
        await Assert.That(whole.In(1, new TextPart(0, 3))).IsNull();
    }

    [Test]
    public async Task Cells_have_a_tab_between_them_and_a_part_that_ends_in_one_has_none()
    {
        var whole = Text(new TextPiece("Name", "\t"), new TextPiece("Days", "\n"), new TextPiece("web", "\t"), new TextPiece("3", "\n"));

        await Assert.That(whole.Copy(whole.All)).IsEqualTo("Name\tDays\nweb\t3");
        await Assert.That(whole.Copy(new(whole.At(1, 0), whole.At(2, 3)))).IsEqualTo("Days\nweb");
    }

    /// <summary>What is drawn as a chip is copied as it was written, and a long path without the places it may break at.</summary>
    [Test]
    public async Task What_is_copied_is_plain_text()
    {
        var path = $"src/{PathBreaksExtension.Break}Orders";
        var whole = Text(new TextPiece($"See {TextPiece.Drawn} in {path}\r\nand on", "\n", new Dictionary<int, string> { [4] = "#4102" }));

        await Assert.That(whole.Copy(whole.All)).IsEqualTo("See #4102 in src/Orders\nand on");
        await Assert.That(whole.Copy(whole.Word(0, 4)!.Value)).IsEqualTo("#4102");
    }

    /// <summary>A finger that rests on a link can copy where it leads: a word of it is enough, and one beside it is not.</summary>
    [Test]
    [Arguments(1, null)]
    [Arguments(5, "https://example.com/a")]
    [Arguments(9, "https://example.com/a")]
    [Arguments(14, null)]
    [Arguments(19, "https://example.com/b")]
    public async Task A_word_of_a_link_has_its_address(int place, string? address)
    {
        TextLink[] links = [new(new(4, 12), "https://example.com/a"), new(new(17, 21), "https://example.com/b")];
        var whole = Text(new TextPiece("Before", "\n"), new TextPiece("See the page and that", "\n", Links: links));

        await Assert.That(whole.Link(whole.Word(1, place)!.Value)).IsEqualTo(address);
    }

    /// <summary>A picture without a text: nothing would be copied, and the clipboard would keep what it had.</summary>
    [Test]
    public async Task A_picture_without_a_text_copies_as_nothing()
    {
        var whole = Text(new TextPiece(TextPiece.Drawn.ToString(), "\n", new Dictionary<int, string> { [0] = string.Empty }));

        await Assert.That(whole.Copy(whole.Word(0, 0)!.Value)).IsEmpty();
    }

    [Test]
    public async Task Drawn_anew_it_is_the_same_text_only_when_it_reads_the_same()
    {
        static SelectableText Linked(string address) => Text(new TextPiece("a", "\n", Links: [new(new(0, 1), address)]));
        static SelectableText Named(string written) => Text(new TextPiece(TextPiece.Drawn.ToString(), "\n", new Dictionary<int, string> { [0] = written }));

        await Assert.That(Named("#4102").Reads(Named("#4102"))).IsTrue();
        await Assert.That(Named("#4102").Reads(Named("#4103"))).IsFalse();
        await Assert.That(Text(new TextPiece("a", "\n")).Reads(Text(new TextPiece("a", "\t")))).IsFalse();
        await Assert.That(Text(new TextPiece("a", "\n")).Reads(Text())).IsFalse();
        await Assert.That(Linked("https://example.com/a").Reads(Linked("https://example.com/a"))).IsTrue();
        await Assert.That(Linked("https://example.com/a").Reads(Linked("https://example.com/b"))).IsFalse();
    }

    [Test]
    public async Task A_text_without_pieces_has_nothing_to_copy() => await Assert.That(Text().Copy(Text().All)).IsEmpty();
}
