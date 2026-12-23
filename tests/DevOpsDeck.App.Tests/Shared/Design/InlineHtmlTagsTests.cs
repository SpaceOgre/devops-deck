using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// The short list of inline HTML tags <see cref="InlineHtmlTagsExtension"/> reads as Markdown formatting, and every
/// case that must stay the text it was written as.
/// </summary>
public class InlineHtmlTagsTests
{
    [Test]
    [Arguments("<code>pkg-alpha</code>")]
    [Arguments("<CODE>pkg-alpha</Code>")]
    [Arguments("<kbd>pkg-alpha</kbd>")]
    public async Task Code_and_kbd_are_inline_code(string tag)
    {
        var document = Parse($"{tag} 4.0.2 → 5.0.0: no releases in this range.");

        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo("pkg-alpha");
        await Assert.That(Literal(document)).DoesNotContain("<");
    }

    [Test]
    public async Task What_code_holds_is_text_with_entities_decoded()
    {
        var document = Parse("<code>**not bold** #4102 &lt;T&gt; &amp; src/Export/RetryBudget/Writer.cs `x`</code>");

        await Assert.That(document.Descendants<CodeInline>().Single().Content)
            .IsEqualTo("**not bold** #4102 <T> & src/Export/RetryBudget/Writer.cs `x`");
        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<MentionInline>().Any()).IsFalse();
    }

    [Test]
    public async Task A_code_tag_split_across_lines_is_one_span()
    {
        var document = Parse("See <code>first\nsecond</code> here.");

        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo("first second");
    }

    [Test]
    [Arguments("<b>x</b>", '*', 2)]
    [Arguments("<STRONG>x</strong>", '*', 2)]
    [Arguments("<i>x</i>", '*', 1)]
    [Arguments("<em>x</em>", '*', 1)]
    [Arguments("<s>x</s>", '~', 2)]
    [Arguments("<del>x</del>", '~', 2)]
    [Arguments("<Strike>x</STRIKE>", '~', 2)]
    public async Task Emphasis_tags_are_emphasis(string markdown, char delimiter, int count)
    {
        var document = Parse($"Before {markdown} after");
        var emphasis = document.Descendants<EmphasisInline>().Single();

        await Assert.That(emphasis.DelimiterChar).IsEqualTo(delimiter);
        await Assert.That(emphasis.DelimiterCount).IsEqualTo(count);
        await Assert.That(emphasis.Descendants<LiteralInline>().Single().Content.ToString()).IsEqualTo("x");
        await Assert.That(Literal(document)).DoesNotContain("<");
    }

    [Test]
    public async Task Tags_nest_and_hold_markdown()
    {
        var document = Parse("<b><code>pkg-alpha</code> and <i>*more*</i></b>");
        var bold = document.Descendants<EmphasisInline>().First();

        await Assert.That(bold.DelimiterCount).IsEqualTo(2);
        await Assert.That(bold.Descendants<CodeInline>().Single().Content).IsEqualTo("pkg-alpha");
        await Assert.That(bold.Descendants<EmphasisInline>().Count()).IsEqualTo(2);
        await Assert.That(Literal(document)).DoesNotContain("<");
    }

    [Test]
    [Arguments("<br>")]
    [Arguments("<br/>")]
    [Arguments("<BR />")]
    public async Task Br_is_a_line_break(string tag)
    {
        var document = Parse($"first{tag}second");

        await Assert.That(document.Descendants<LineBreakInline>().Single().IsHard).IsTrue();
        await Assert.That(Literal(document)).IsEqualTo("first|second");
    }

    [Test]
    [Arguments("<b>open only")]
    [Arguments("close only</b>")]
    [Arguments("<code>never closed")]
    [Arguments("</code> first")]
    [Arguments("<b class=\"x\">attribute</b>")]
    [Arguments("<code title=\"x\">attribute</code>")]
    [Arguments("<b >space</b>")]
    [Arguments("<b/>")]
    [Arguments("</br>")]
    [Arguments("<br clear=\"all\">")]
    public async Task Unpaired_tags_and_attributes_stay_text(string markdown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<CodeInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<LineBreakInline>().Any()).IsFalse();
        await Assert.That(Literal(document).Replace("|", string.Empty, StringComparison.Ordinal)).IsEqualTo(markdown);
    }

    [Test]
    public async Task Mis_nested_tags_stay_text()
    {
        var document = Parse("<b><i>x</b></i>");

        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(Literal(document).Replace("|", string.Empty, StringComparison.Ordinal)).IsEqualTo("<b><i>x</b></i>");
    }

    [Test]
    public async Task Tags_across_markdown_emphasis_do_not_pair()
    {
        var document = Parse("<b>**x</b>**");

        await Assert.That(document.Descendants<EmphasisInline>().Count(e => e.DelimiterCount == 2 && e.Span.Start == 0)).IsEqualTo(0);
        await Assert.That(Literal(document)).Contains("<b>");
        await Assert.That(Literal(document)).Contains("</b>");
    }

    [Test]
    public async Task Tags_in_code_stay_as_written()
    {
        var document = Parse("`<code>x</code> <b>y</b>`\n\n```\n<b>z</b><br>\n```\n\n    <i>w</i>");

        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo("<code>x</code> <b>y</b>");
        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<CodeBlock>().Count()).IsEqualTo(2);
    }

    [Test]
    public async Task Tags_work_in_lists_tables_quotes_links_and_details()
    {
        const string Markdown = """
            - <b>item</b>

            | Package | Change |
            |---|---|
            | <code>pkg-alpha</code> | <i>major</i> |

            > <s>quoted</s>

            [<b>link</b>](https://example.com/notes)

            <details><summary>Notes</summary>

            <code>pkg-beta</code> 1.0.0 → 2.0.0

            </details>
            """;

        var document = Parse(Markdown);

        await Assert.That(document.Descendants<ListBlock>().Single().Descendants<EmphasisInline>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<Table>().Single().Descendants<CodeInline>().Single().Content).IsEqualTo("pkg-alpha");
        await Assert.That(document.Descendants<Table>().Single().Descendants<EmphasisInline>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<QuoteBlock>().Single().Descendants<EmphasisInline>().Single().DelimiterChar).IsEqualTo('~');
        await Assert.That(document.Descendants<LinkInline>().Single().Descendants<EmphasisInline>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<DetailsSection>().Single().Descendants<CodeInline>().Single().Content).IsEqualTo("pkg-beta");
        await Assert.That(Literal(document)).DoesNotContain("<");
    }

    [Test]
    public async Task Other_tags_stay_text_and_nothing_becomes_html()
    {
        const string Markdown = "<script>alert(1)</script> <img src=\"https://example.com/a.png\"> <a href=\"https://example.com\">x</a> <span style=\"color:red\">y</span> <div>z</div> <u>u</u> <pre>p</pre>";

        var document = Parse(Markdown);

        await Assert.That(document.Descendants<HtmlInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<HtmlBlock>().Any()).IsFalse();
        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(Literal(document).Replace("|", string.Empty, StringComparison.Ordinal)).IsEqualTo(Markdown);
    }

    [Test]
    public async Task An_autolink_is_still_a_link()
    {
        var document = Parse("<https://example.com/b> and <b>bold</b>");

        await Assert.That(document.Descendants<AutolinkInline>().Single().Url).IsEqualTo("https://example.com/b");
        await Assert.That(document.Descendants<EmphasisInline>().Count()).IsEqualTo(1);
    }

    private static string Literal(MarkdownDocument document) =>
        string.Join("|", document.Descendants<LiteralInline>().Select(l => l.Content.ToString()));

    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline);
}
