using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig;
using Markdig.Parsers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// <see cref="MarkdownText"/>: Azure DevOps's image size syntax, the HTML rule and the parser's failures, and
/// <see cref="MarkdownLinks"/>: which addresses stay links or images.
/// </summary>
public class MarkdownTextTests
{
    [Test]
    [Arguments("![d](https://x.example/a.png =300x)", "![d](https://x.example/a.png \"=300x100000\")")]
    [Arguments("![d](https://x.example/a.png =x200)", "![d](https://x.example/a.png \"=100000x200\")")]
    [Arguments("![d](https://x.example/a.png =300x200)", "![d](https://x.example/a.png \"=300x200\")")]
    [Arguments("![d](https://x.example/a.png =0x200)", "![d](https://x.example/a.png \"=100000x200\")")]
    [Arguments("![d](https://x.example/a.png =x)", "![d](https://x.example/a.png)")]
    [Arguments("![](https://x.example/a.png?fileName=a.png&api-version=7.1 =640x)", "![](https://x.example/a.png?fileName=a.png&api-version=7.1 \"=640x100000\")")]
    [Arguments("![d](https://x.example/a.png)", "![d](https://x.example/a.png)")]
    public async Task Size_hints_become_the_title_MarkView_sizes_by(string markdown, string expected)
    {
        await Assert.That(MarkdownText.Prepare(markdown)).IsEqualTo(expected);
    }

    [Test]
    public async Task A_one_number_hint_sizes_the_parsed_image()
    {
        var image = Parse(MarkdownText.Prepare("Before ![diagram](https://x.example/a.png =300x) after"))
            .Descendants<LinkInline>().Single();

        await Assert.That(image.IsImage).IsTrue();
        await Assert.That(image.Url).IsEqualTo("https://x.example/a.png");
        await Assert.That(image.Title).IsEqualTo("=300x100000");
    }

    [Test]
    public async Task Hints_and_comments_in_code_stay_as_written()
    {
        const string Markdown = "`![d](u =300x)` and `<!-- kept -->`\n\n```\n![d](u =x20)\n<!-- kept too -->\n```\n";

        await Assert.That(MarkdownText.Prepare(Markdown)).IsEqualTo(Markdown);
    }

    [Test]
    public async Task Html_comments_are_left_out()
    {
        var prepared = MarkdownText.Prepare("Keep <!-- a note --> this.\n\n<!--\nTemplate: reviewers, check the table.\n-->\n\nAnd this.");

        await Assert.That(prepared).DoesNotContain("note");
        await Assert.That(prepared).DoesNotContain("Template");
        await Assert.That(prepared).Contains("Keep  this.");
        await Assert.That(prepared).Contains("And this.");
    }

    [Test]
    public async Task Raw_html_is_parsed_as_literal_text_never_as_html()
    {
        const string Markdown = "<script>alert(1)</script>\n\nText <b id=\"x\">bold</b> <u>u</u> <img src=\"https://x.example/a.png\"> <a href=\"javascript:x()\">x</a>\n\n<details><summary>s</summary>hidden</details>";

        var document = Parse(MarkdownText.Prepare(Markdown));
        var literal = string.Concat(document.Descendants<LiteralInline>().Select(l => l.Content.ToString()));

        await Assert.That(document.Descendants<HtmlBlock>().Any()).IsFalse();
        await Assert.That(document.Descendants<HtmlInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(literal).Contains("<script>alert(1)</script>");
        await Assert.That(literal).Contains("<b id=\"x\">bold</b> <u>u</u>");
        await Assert.That(literal).Contains("<details><summary>s</summary>hidden</details>");
    }

    [Test]
    public async Task Every_element_parses()
    {
        var document = Parse("# H\n\n**b** *i* ~~s~~ `c` [l](https://x.example) https://x.example/auto :smile:\n\n- [x] done\n- [ ] open\n\n> q\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n```cs\nx\n```\n");

        await Assert.That(document.Descendants<HeadingBlock>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<Markdig.Extensions.Tables.Table>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<Markdig.Extensions.TaskLists.TaskList>().Count()).IsEqualTo(2);
        await Assert.That(document.Descendants<QuoteBlock>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<FencedCodeBlock>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<LinkInline>().Count()).IsEqualTo(2);
        // A :shortcode: becomes its emoji, then the emoji its own inline (EmojiPresentationExtension).
        await Assert.That(document.Descendants<EmojiTextInline>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task A_text_the_parser_throws_on_is_reported_so_the_view_can_fall_back()
    {
        var pipeline = new MarkdownPipelineBuilder().Use<ThrowingExtension>().Build();

        await Assert.That(() => MarkdownText.Prepare("<!-- c --> text", pipeline)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("https://example.com/a", true)]
    [Arguments("http://example.com/a", true)]
    [Arguments("  https://example.com/a  ", true)]
    [Arguments("javascript:alert(1)", false)]
    [Arguments("JAVASCRIPT:alert(1)", false)]
    [Arguments("file:///C:/Windows/System32/calc.exe", false)]
    [Arguments("mailto:a@example.com", false)]
    [Arguments("ms-settings:privacy", false)]
    [Arguments("data:image/png;base64,AAAA", false)]
    [Arguments("vbscript:x", false)]
    [Arguments("docs/readme.md", false)]
    [Arguments("/docs/readme.md", false)]
    [Arguments("//example.com/a", false)]
    [Arguments("", false)]
    public async Task Only_absolute_http_addresses_are_kept(string url, bool kept)
    {
        await Assert.That(MarkdownLinks.Keep(url) is not null).IsEqualTo(kept);
        await Assert.That(MarkdownLinks.ToWeb(url) is not null).IsEqualTo(kept);
    }

    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(markdown, MarkdownText.Pipeline);

    private sealed class ThrowingExtension : IMarkdownExtension
    {
        public void Setup(MarkdownPipelineBuilder pipeline) => pipeline.BlockParsers.Insert(0, new ThrowingParser());

        public void Setup(MarkdownPipeline pipeline, Markdig.Renderers.IMarkdownRenderer renderer)
        {
        }
    }

    private sealed class ThrowingParser : BlockParser
    {
        public ThrowingParser() => OpeningCharacters = ['t'];

        public override BlockState TryOpen(BlockProcessor processor) => throw new InvalidOperationException("The parser failed.");
    }
}
