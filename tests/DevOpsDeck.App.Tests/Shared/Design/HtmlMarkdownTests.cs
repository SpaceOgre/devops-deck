using System.Text;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// <see cref="HtmlMarkdown"/>: a work item's HTML is never rendered as HTML. Each allowed tag becomes the Markdown the
/// view already draws; everything else is dropped or shown as text; the result, parsed with the app's own pipeline,
/// holds no HTML, no link or image other than an absolute http(s) one, and no Markdown the HTML's text did not mean.
/// </summary>
public class HtmlMarkdownTests
{
    // ---- Allowed tags ----

    [Test]
    [Arguments("<h1>Title</h1>", "# Title")]
    [Arguments("<h3>Title</h3>", "### Title")]
    [Arguments("<h6>Title</h6>", "###### Title")]
    [Arguments("<p>One</p><p>Two</p>", "One\n\nTwo")]
    [Arguments("<div>One</div><div>Two</div>", "One\n\nTwo")]
    [Arguments("One<br>Two", "One<br>Two")]
    [Arguments("<b>bold</b> <strong>strong</strong>", "<b>bold</b> <b>strong</b>")]
    [Arguments("<i>it</i> <em>em</em>", "<i>it</i> <i>em</i>")]
    [Arguments("<s>a</s> <strike>b</strike> <del>c</del>", "<s>a</s> <s>b</s> <s>c</s>")]
    [Arguments("<code>a &lt; b</code>", "<code>a &lt; b</code>")]
    [Arguments("<hr>", "***")]
    public async Task Each_allowed_tag_becomes_its_Markdown(string html, string expected)
    {
        await Assert.That(HtmlMarkdown.Translate(html)).IsEqualTo(expected);
    }

    [Test]
    public async Task Lists_nest_and_number()
    {
        var markdown = HtmlMarkdown.Translate("<ul><li>One<ul><li>Inner</li></ul></li><li>Two</li></ul><ol><li>First</li><li>Second</li></ol>");
        var document = Parse(markdown);

        var lists = document.Descendants<ListBlock>().ToList();
        await Assert.That(lists.Count).IsEqualTo(3);
        await Assert.That(lists[0].IsOrdered).IsFalse();
        await Assert.That(lists[0].Count).IsEqualTo(2);
        await Assert.That(lists[1].Parent).IsTypeOf<ListItemBlock>(); // the inner list sits inside "One"
        await Assert.That(lists[2].IsOrdered).IsTrue();
        await Assert.That(lists[2].Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_quote_a_table_and_code_become_their_blocks()
    {
        var markdown = HtmlMarkdown.Translate(
            "<blockquote>Quoted</blockquote>"
            + "<table><tr><th>Name</th><th>State</th></tr><tr><td>a|b</td><td><b>Done</b></td></tr></table>"
            + "<pre>if (a &lt; b)\n{\n    ```\n}</pre>");
        var document = Parse(markdown);

        await Assert.That(document.Descendants<QuoteBlock>().Count()).IsEqualTo(1);
        var table = document.Descendants<Table>().Single();
        await Assert.That(table.Count).IsEqualTo(2);
        await Assert.That(PlainText(table)).Contains("a|b"); // the pipe in a cell is escaped, not a column
        var code = document.Descendants<FencedCodeBlock>().Single();
        await Assert.That(code.Info).IsNullOrEmpty(); // no language is guessed
        await Assert.That(code.Lines.ToString()).IsEqualTo("if (a < b)\n{\n    ```\n}"); // a longer fence keeps ``` inside
    }

    [Test]
    public async Task A_web_link_and_image_stay_and_open_only_on_a_click()
    {
        var document = Parse(HtmlMarkdown.Translate(
            "<a href=\"https://example.test/a?b=1&amp;c=2\">the page</a> <img src=\"https://images.example.test/x.png\" alt=\"Diagram\">"));

        var links = document.Descendants<LinkInline>().ToList();
        await Assert.That(links.Count).IsEqualTo(2);
        await Assert.That(links[0].IsImage).IsFalse();
        await Assert.That(links[0].Url).IsEqualTo("https://example.test/a?b=1&c=2");
        await Assert.That(links[1].IsImage).IsTrue();
        await Assert.That(links[1].Url).IsEqualTo("https://images.example.test/x.png");
    }

    [Test]
    public async Task Azure_DevOps_mentions_become_the_mentions_the_view_shows()
    {
        var markdown = HtmlMarkdown.Translate(
            "<div>Ask <a href=\"#\" data-vss-mention=\"version:2.0,7b1d2e00-0000-4000-8000-000000000002\">@Noor Sample</a> about "
            + "<a href=\"https://dev.azure.com/sample-org/Sample/_workitems/edit/4112\" data-vss-mention=\"version:1.0\">#4112</a>.</div>");

        await Assert.That(MarkdownMentions.FindPeople(markdown)).IsEquivalentTo([Guid.Parse("7b1d2e00-0000-4000-8000-000000000002")]);
        await Assert.That(MarkdownMentions.Find(markdown)).IsEquivalentTo([(MentionKind.WorkItem, 4112)]);
        await Assert.That(Parse(markdown).Descendants<LinkInline>().Any()).IsFalse(); // the chip, not a link
    }

    [Test]
    public async Task Entities_are_decoded_and_whitespace_collapses()
    {
        await Assert.That(HtmlMarkdown.Translate("<p>Caf&eacute;&nbsp;&#8211; &quot;ok&quot;\n   and   more</p>"))
            .IsEqualTo("Café – \\\"ok\\\" and more"); // a no-break space collapses with the rest
    }

    // ---- Refused constructs ----

    [Test]
    [Arguments("<script>alert(1)</script>Text")]
    [Arguments("<style>p { color: red }</style>Text")]
    [Arguments("<iframe src=\"https://evil.example.test\"></iframe>Text")]
    [Arguments("<object data=\"x.swf\"></object>Text")]
    [Arguments("<form action=\"https://evil.example.test\"><input name=\"a\"><button>Go</button></form>Text")]
    [Arguments("<!-- a comment -->Text")]
    [Arguments("<noscript>hidden</noscript>Text")]
    [Arguments("<template><b>x</b></template>Text")]
    public async Task Active_and_hidden_content_is_dropped(string html)
    {
        await Assert.That(HtmlMarkdown.Translate(html)).IsEqualTo("Text");
    }

    [Test]
    [Arguments("<a href=\"javascript:alert(1)\">click</a>")]
    [Arguments("<a href=\"file:///C:/secret.txt\">click</a>")]
    [Arguments("<a href=\"data:text/html,&lt;script&gt;\">click</a>")]
    [Arguments("<a href=\"/relative/page\">click</a>")]
    [Arguments("<a href=\"#\">click</a>")]
    [Arguments("<a href=\"https://user:pw@example.test/\" onclick=\"steal()\">click</a>")]
    public async Task A_link_that_is_not_a_plain_web_address_is_its_text(string html)
    {
        var markdown = HtmlMarkdown.Translate(html);
        var document = Parse(markdown);

        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(PlainText(document)).IsEqualTo("click");
    }

    [Test]
    [Arguments("<img src=\"javascript:alert(1)\" alt=\"pic\">")]
    [Arguments("<img src=\"data:image/png;base64,AAAA\" alt=\"pic\">")]
    [Arguments("<img src=\"file:///C:/a.png\" alt=\"pic\">")]
    [Arguments("<img src=\"/_apis/a.png\" alt=\"pic\">")]
    [Arguments("<img srcset=\"https://x.example.test/a.png 2x\" alt=\"pic\">")]
    public async Task An_image_that_is_not_a_web_address_is_its_alt_text(string html)
    {
        var document = Parse(HtmlMarkdown.Translate(html));

        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(PlainText(document)).IsEqualTo("pic");
    }

    [Test]
    public async Task Attributes_never_survive()
    {
        var markdown = HtmlMarkdown.Translate(
            "<p style=\"background:url(https://track.example.test)\" class=\"x\" onmouseover=\"steal()\" data-x=\"1\">Text</p>"
            + "<b onclick=\"steal()\">Bold</b>");

        await Assert.That(markdown).IsEqualTo("Text\n\n<b>Bold</b>");
    }

    [Test]
    public async Task Unknown_tags_show_their_text_and_nothing_of_the_tag()
    {
        await Assert.That(HtmlMarkdown.Translate("<custom-widget foo=\"bar\">Inside</custom-widget> <span>span</span> <u>under</u>"))
            .IsEqualTo("Inside span under");
    }

    [Test]
    [Arguments("**not bold** _not italic_ `not code` [not](https://x.example.test) <b>")]
    [Arguments("# not a heading")]
    [Arguments("- not a list")]
    [Arguments("1. not a list")]
    [Arguments("> not a quote")]
    [Arguments("| not | a | table |")]
    [Arguments("![not](https://x.example.test/a.png)")]
    [Arguments("<script>alert(1)</script>")]
    [Arguments("&lt;details&gt;&lt;summary&gt;x&lt;/summary&gt;&lt;/details&gt;")]
    public async Task Text_that_looks_like_Markdown_or_HTML_shows_as_written(string html)
    {
        var written = System.Net.WebUtility.HtmlDecode(html);
        var encoded = System.Net.WebUtility.HtmlEncode(written);
        var document = Parse(HtmlMarkdown.Translate("<p>" + encoded + "</p>"));

        await Assert.That(document.Count).IsEqualTo(1);
        await Assert.That(document[0]).IsTypeOf<ParagraphBlock>();
        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<CodeInline>().Any()).IsFalse();
        await Assert.That(PlainText(document)).IsEqualTo(written);
    }

    [Test]
    public async Task A_mention_mark_before_a_digit_stays_a_mention()
    {
        await Assert.That(HtmlMarkdown.Translate("<p>See #4112 and !4821, not #heading</p>")).IsEqualTo("See #4112 and !4821\\, not \\#heading");
    }

    // ---- Malformed and large ----

    [Test]
    [Arguments("<b>bold <i>both</b> italic</i>")]
    [Arguments("<b>unclosed")]
    [Arguments("</p></div>stray closing")]
    [Arguments("<ul><li>one<li>two")]
    [Arguments("<table><tr><td>one<td>two<tr><td>three")]
    [Arguments("<a href=\"https://x.example.test\">open link")]
    [Arguments("<p attr=\"unclosed>text")]
    [Arguments("<<<>>>&&&;;&#xZZ;&#99999999;")]
    [Arguments("<script>never closed")]
    [Arguments("<!-- never closed")]
    public async Task Malformed_HTML_never_throws_and_leaves_no_HTML(string html)
    {
        await Assert.That(HtmlMarkdown.TryTranslate(html, out var markdown)).IsTrue();
        var document = Parse(markdown!);

        await Assert.That(document.Descendants<HtmlBlock>().Any()).IsFalse();
        await Assert.That(document.Descendants<HtmlInline>().Any()).IsFalse();
    }

    [Test]
    public async Task Deep_nesting_is_capped()
    {
        var html = string.Concat(Enumerable.Repeat("<div><blockquote>", 500)) + "deep" + string.Concat(Enumerable.Repeat("</blockquote></div>", 500));

        await Assert.That(HtmlMarkdown.TryTranslate(html, out var markdown)).IsTrue();
        await Assert.That(markdown!).Contains("deep");
        await Assert.That(Parse(markdown!).Descendants<QuoteBlock>().Count()).IsLessThanOrEqualTo(HtmlMarkdown.MaxDepth);
    }

    [Test]
    public async Task A_document_at_the_cap_translates_and_one_over_falls_back()
    {
        var atCap = Document(HtmlMarkdown.MaxLength);

        await Assert.That(HtmlMarkdown.TryTranslate(atCap, out var markdown)).IsTrue();
        await Assert.That(markdown!.Length).IsGreaterThan(0);

        await Assert.That(HtmlMarkdown.TryTranslate(atCap + new string('x', HtmlMarkdown.MaxLength), out var none)).IsFalse();
        await Assert.That(none).IsNull();
    }

    [Test]
    public async Task Translating_grows_linearly_up_to_the_cap()
    {
        // What the cap is for: a document's cost stays in proportion to its length. Measured against a quarter of the
        // cap in the same run, not a wall-clock limit (which failed on a busy machine): the document at the cap may
        // allocate at most Growth.AllocatedLimit times as much and take at most Growth.TimeLimit times as long (linear is
        // 4 times, quadratic 16).
        var atCap = Document(HtmlMarkdown.MaxLength);
        var quarter = Document(HtmlMarkdown.MaxLength / Growth.Factor);

        var (allocated, time) = Growth.Ratios(
            size => HtmlMarkdown.TryTranslate(size == 1 ? quarter : atCap, out _), small: 1);
        await Assert.That(allocated).IsLessThan(Growth.AllocatedLimit);
        await Assert.That(time).IsLessThan(Growth.TimeLimit);
    }

    /// <summary>Paragraphs with bold and a link, as many as fit in <paramref name="length"/> characters.</summary>
    private static string Document(int length)
    {
        var line = "<p>Row with <b>bold</b> and <a href=\"https://x.example.test\">a link</a></p>";
        var builder = new StringBuilder();
        while (builder.Length + line.Length <= length)
        {
            builder.Append(line);
        }

        return builder.ToString();
    }

    // ---- The format rule for a field Azure DevOps did not mark ----

    [Test]
    [Arguments("<div>Text</div>", true)]
    [Arguments("Line<br/>line", true)]
    [Arguments("<a href=\"https://x.example.test\">x</a>", true)]
    [Arguments("Plain text with a < b and x > y", false)]
    [Arguments("**Markdown** with `code`", false)]
    [Arguments("Generic List<string> in text", false)]
    public async Task A_field_reads_as_HTML_when_it_holds_an_HTML_tag(string text, bool expected)
    {
        await Assert.That(HtmlMarkdown.LooksLikeHtml(text)).IsEqualTo(expected);
    }

    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(markdown, MarkdownText.Pipeline);

    /// <summary>The text a reader sees: every literal and code span, without the Markdown around them.</summary>
    private static string PlainText(MarkdownObject root)
    {
        var text = new StringBuilder();
        foreach (var inline in root.Descendants<Inline>())
        {
            switch (inline)
            {
                case LiteralInline literal:
                    text.Append(literal.Content);
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case LineBreakInline:
                    text.Append('\n');
                    break;
            }
        }

        return text.ToString();
    }
}
