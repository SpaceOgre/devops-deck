using DevOpsDeck.App.Features.Wiki;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>The buttons over a Markdown text. In each text ‹ and › stand for the ends of the selection; together they are the caret.</summary>
public sealed class MarkdownEditsTests
{
    [Test]
    [Arguments("- one\n- ‹two›", false, "- one\n‹  - two›")]
    [Arguments("‹- one\n\n  - two›\nx", false, "‹  - one\n\n    - two›\nx")]
    [Arguments("9. one\n‹10. two›", false, "9. one\n‹    10. two›")]
    [Arguments("‹- [ ] one›", false, "‹  - [ ] one›")]
    [Arguments("‹  - one\n    - two›", true, "‹- one\n  - two›")]
    [Arguments("‹\t- one\n - two›", true, "‹- one\n- two›")]
    [Arguments("‹- one\n- two›", true, null)]
    [Arguments("‹- one\n  - two›", true, "‹- one\n- two›")]
    [Arguments("‹- - -›", false, null)]
    [Arguments("‹- one\n* * *›", false, null)]
    [Arguments("‹- - one›", false, "‹  - - one›")]
    [Arguments("- one‹›", false, null)]
    [Arguments("‹- one\ntext›", false, null)]
    [Arguments("‹text›", true, null)]
    public async Task Tab_moves_selected_list_lines_alone(string before, bool isOut, string? after)
    {
        var (text, start, end) = Read(before);

        var edit = MarkdownEdits.Indent(text, start, end, isOut);

        await Assert.That(edit is null ? null : text.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.With).Insert(edit.SelectEnd, "›").Insert(edit.SelectStart, "‹")).IsEqualTo(after);
    }

    [Test]
    [Arguments(MarkdownFormat.Bold, "a ‹word› b", "a **‹word›** b")]
    [Arguments(MarkdownFormat.Bold, "a **‹word›** b", "a ‹word› b")]
    [Arguments(MarkdownFormat.Bold, "a ‹**word**› b", "a ‹word› b")]
    [Arguments(MarkdownFormat.Bold, "a‹ word › b", "a **‹word›**  b")]
    [Arguments(MarkdownFormat.Italic, "‹word›", "_‹word›_")]
    [Arguments(MarkdownFormat.Code, "‹word›", "`‹word›`")]
    [Arguments(MarkdownFormat.Code, "‹one\ntwo›", "```‹›\none\ntwo\n```")]
    [Arguments(MarkdownFormat.Heading, "ti‹›tle\nx", "## title‹›\nx")]
    [Arguments(MarkdownFormat.Heading, "## ti‹›tle", "### title‹›")]
    [Arguments(MarkdownFormat.Heading, "### ti‹›tle", "title‹›")]
    [Arguments(MarkdownFormat.Bullets, "‹one\n\ntwo\n›three", "‹- one\n\n- two›\nthree")]
    [Arguments(MarkdownFormat.Bullets, "‹- one\n- two›", "‹one\ntwo›")]
    [Arguments(MarkdownFormat.Numbers, "‹- one\n  - two›", "‹1. one\n  2. two›")]
    [Arguments(MarkdownFormat.Checks, "- one‹›", "- [ ] one‹›")]
    [Arguments(MarkdownFormat.Checks, "- [x] one‹›", "one‹›")]
    [Arguments(MarkdownFormat.Link, "‹›", "[‹text›](address)")]
    [Arguments(MarkdownFormat.Link, "‹word›", "[word](‹address›)")]
    [Arguments(MarkdownFormat.Link, "‹https://example.test/›", "[‹text›](https://example.test/)")]
    [Arguments(MarkdownFormat.Table, "one‹›\ntwo", "one\n\n| ‹Heading› | Heading |\n| --- | --- |\n| Text | Text |\n\ntwo")]
    public async Task A_button_changes_only_what_it_says(MarkdownFormat format, string before, string after)
    {
        var (text, start, end) = Read(before);
        var edit = MarkdownEdits.Apply(format, text, start, end);
        var now = text[..edit.Start] + edit.With + text[(edit.Start + edit.Length)..];
        await Assert.That(now.Insert(edit.SelectEnd, "›").Insert(edit.SelectStart, "‹")).IsEqualTo(after);
    }

    [Test]
    public async Task No_button_ever_loses_a_word()
    {
        var random = new Random(4821);
        string[] pieces = ["one", " ", "\n", "- ", "1. ", "## ", "**", "`", "_", "- [ ] ", "é", "\n\n", "|", "  "];
        for (var i = 0; i < 4000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(12)).Select(_ => pieces[random.Next(pieces.Length)]));
            var (a, b) = (random.Next(text.Length + 1), random.Next(text.Length + 1));
            foreach (var format in Enum.GetValues<MarkdownFormat>())
            {
                var edit = MarkdownEdits.Apply(format, text, a, b);
                var now = text[..edit.Start] + edit.With + text[(edit.Start + edit.Length)..];
                if (Words(now) < Words(text) || edit.SelectStart > edit.SelectEnd || edit.SelectEnd > now.Length)
                {
                    Assert.Fail($"{format} at {a} to {b} of \"{text}\" gives \"{now}\"");
                }
            }
        }

        await Assert.That(random).IsNotNull();
    }

    private static int Words(string text) => text.Count(c => c is 'o' or 'n' or 'é');

    private static (string Text, int Start, int End) Read(string marked)
    {
        var start = marked.IndexOf('‹', StringComparison.Ordinal);
        var end = marked.IndexOf('›', StringComparison.Ordinal) - 1;
        return (marked.Replace("‹", string.Empty, StringComparison.Ordinal).Replace("›", string.Empty, StringComparison.Ordinal), start, end);
    }
}
