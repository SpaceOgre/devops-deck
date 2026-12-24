using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// HTML made Markdown to save: what comes out, that it reads as the HTML did (with the view's parser, against what the pane
/// showed of the HTML), and that everything it cannot carry is named.
/// </summary>
public partial class HtmlConversionTests
{
    [Test]
    // Lines and paragraphs.
    [Arguments("<div>One</div><div>Two</div><div><br></div><div>Three</div>", "One  \nTwo\n\nThree")]
    [Arguments("<p>One</p><p>Two<br>Three<br></p>", "One\n\nTwo  \nThree")]
    [Arguments("One<br><br>Two", "One\n\nTwo")]
    [Arguments("<div>Åäö &aring;&auml;&ouml; &eacute; 日本 ✅ &amp; so on</div>", "Åäö åäö é 日本 ✅ & so on")]
    [Arguments("<div>  a \n b&nbsp; c </div>", "a b\u00A0 c")]
    [Arguments("<div>a</div><div>&nbsp;</div><div>b</div>", "a\n\nb")]
    [Arguments("<div>a</div><div>&nbsp;</div><div>&nbsp;</div><div>b</div>", "a\n\nb")]
    [Arguments("<div>a</div><div><span>&nbsp;</span></div><div><font color=\"black\">&nbsp; </font></div><div>b</div>", "a\n\nb")]
    [Arguments("<div>a</div><div> </div><div>b&nbsp;</div>c", "a  \nb\u00A0  \nc")]
    [Arguments("a<br>&nbsp;<br>b", "a\n\nb")]
    [Arguments("<div>&nbsp;&nbsp;a</div><p>&nbsp;</p><div>b</div>", "\u00A0\u00A0a\n\nb")]
    [Arguments("<ul><li>a<div>&nbsp;</div><div>b</div></li></ul>", "- a\n\n  b")]
    [Arguments("<blockquote><div>a</div><div>&nbsp;</div><div>b</div></blockquote>", "> a\n>\n> b")]
    [Arguments("<h2>a&nbsp;</h2><b>b&nbsp;</b>c", "## a\u00A0\n\n**b**\u00A0c")]
    // Looks.
    [Arguments("<div><b>Bold </b>and <i>italic</i>, <s>gone</s></div>", "**Bold** and _italic_, ~~gone~~")]
    [Arguments("<div><b>a <i>b</i></b><i> c</i></div>", "**a _b_** _c_")]
    [Arguments("<div>in<i>si</i>de</div>", "in*si*de")]
    [Arguments("<div><b>One<br>Two</b></div>", "**One**  \n**Two**")]
    [Arguments("<div><span style=\"font-weight:700\">a</span> <span style=\"font-style:italic\">b</span> <span style=\"text-decoration:line-through\">c</span></div>", "**a** _b_ ~~c~~")]
    [Arguments("<div><b>a <span style=\"font-weight:normal\">b</span></b></div>", "**a** b")]
    [Arguments("<h1>Title</h1><h3>Under <code>x</code></h3>text", "# Title\n\n### Under `x`\n\ntext")]
    [Arguments("a<hr>b", "a\n\n***\n\nb")]
    [Arguments("<hr>b<hr>", "***\n\nb\n\n***")]
    // Code.
    [Arguments("<div>Run <code>a &lt;b&gt; *c* `d`</code></div>", "Run `` a <b> *c* `d` ``")]
    [Arguments("<pre>one\n\ttwo &lt;T&gt;\n\n**three**\n</pre>", "```\none\n\ttwo <T>\n\n**three**\n```")]
    [Arguments("<pre><code>a\n```\nb</code></pre>", "````\na\n```\nb\n````")]
    // Lists.
    [Arguments("<ul><li>a<ul><li>b<ol><li>c</li></ol></li></ul></li><li>d</li></ul>", "- a\n  - b\n    1. c\n- d")]
    [Arguments("<ul><li>a</li><ul><li>b</li></ul></ul>", "- a\n  - b")]
    [Arguments("<ol start=\"9\"><li>a</li><li>b<div>c</div></li></ol>", "9. a\n10. b  \n    c")]
    [Arguments("<ul><li><p>a</p><p>b</p></li><li><pre>x\ny</pre></li></ul>", "- a\n\n  b\n- ```\n  x\n  y\n  ```")]
    [Arguments("<blockquote><div>a</div><ul><li>b</li></ul></blockquote>", "> a\n>\n> - b")]
    // Tables.
    [Arguments("<table style=\"border-collapse:collapse\"><thead><tr><th>A</th><th>B</th></tr></thead><tbody><tr><td>1 | 2</td><td></td></tr></tbody></table>",
        "| A | B |\n| --- | --- |\n| 1 \\| 2 |  |")]
    // Links and images keep their addresses.
    [Arguments("<a href=\"https://a.example.test/x?a=1&amp;copy;=2#top\" target=\"_blank\">the <b>page</b></a>", "[the **page**](https://a.example.test/x?a=1&amp;copy;=2#top)")]
    [Arguments("<a href=\"https://a.example.test/a_(b)\">x</a>", "[x](<https://a.example.test/a_(b)>)")]
    [Arguments("<a href=\"https://a.example.test/a_b\">https://a.example.test/a_b</a>", "[https\\://a.example.test/a\\_b](https://a.example.test/a_b)")]
    [Arguments("<img src=\"https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/1?fileName=a%20b.png\" alt=\"A [box]\">",
        "![A \\[box\\]](https://dev.azure.com/fabrikam-sample/_apis/wit/attachments/1?fileName=a%20b.png)")]
    // Text that looks like Markdown, HTML or a mention.
    [Arguments("<div># no</div><div>- no</div><div>1. no</div><div>2) no</div><div>&gt; no</div><div>+ no</div><div>===</div><div>---</div>",
        "\\# no  \n\\- no  \n1\\. no  \n2\\) no  \n\\> no  \n\\+ no  \n\\=\\==  \n\\---")]
    [Arguments("<div>*a* _b_ ~~c~~ `d` [e](f) &lt;T&gt; &amp;lt; C:\\x</div>", "\\*a\\* \\_b\\_ \\~\\~c\\~\\~ \\`d\\` \\[e\\](f) \\<T> \\&lt; C:\\\\x")]
    [Arguments("<div>#123 !45 @someone :smile: www.a.example.test https://a.example.test 10:30 a-b 3.5</div>",
        "\\#123 \\!45 \\@someone \\:smile: www\\.a.example.test https\\://a.example.test 10:30 a-b 3.5")]
    [Arguments("<div>a &lt; b &lt;!-- c --&gt; | d $x$ - e. f</div>", "a \\< b \\<\\!-- c --> \\| d \\$x\\$ - e. f")]
    // Azure DevOps's own noise.
    [Arguments("<ol><li style=\"list-style-type:decimal;display:list-item\">a</li></ol>", "1. a")]
    [Arguments("<ul><li style=\"list-style-type:disc\"><span style=\"color:var(--text-primary-color, rgba(0, 0, 0, .9))\">a</span></li></ul>", "- a")]
    [Arguments("<div style=\"box-sizing:border-box;margin:0px;color:rgba(0, 0, 0, 0.9);font-family:&quot;Segoe UI&quot;, system-ui;font-size:14px;background-color:rgb(255, 255, 255)\"><span></span>a<span style=\"display:inline !important\">b</span></div>",
        "ab")]
    [Arguments("", "")]
    public async Task A_text_becomes_Markdown_that_reads_the_same(string html, string markdown)
    {
        var conversion = HtmlConversion.Of(html);

        await Assert.That(string.Join(", ", conversion.Losses)).IsEqualTo(string.Empty);
        await Assert.That(conversion.Markdown).IsEqualTo(markdown);

        // Through the view's parser: the HTML's own lines, and the structure the pane showed of it.
        await Assert.That(string.Join('|', Lines(markdown).Where(l => l.Length > 0))).IsEqualTo(string.Join('|', BrowserLines(html).Where(l => l.Length > 0)));
        await Assert.That(Kinds(markdown)).IsEqualTo(Kinds(HtmlMarkdown.Translate(html)));
    }

    [Test]
    public async Task An_empty_list_item_stays_which_the_pane_leaves_out() =>
        await Assert.That(HtmlConversion.Of("<ul><li>a</li><li>&nbsp;</li><li>b</li></ul>").Markdown).IsEqualTo("- a\n-\n- b");

    [Test]
    [Arguments("<td>b&nbsp;</td>", "b")]
    [Arguments("<td>&nbsp;b</td>", "b")]
    [Arguments("<td>&nbsp; &nbsp;b&nbsp; </td>", "b")]
    [Arguments("<td><div><b>b&nbsp;</b><span> &nbsp;</span></div></td>", "**b**")]
    [Arguments("<td>b&nbsp;c</td>", "b\u00A0c")]
    [Arguments("<td>&nbsp;b&nbsp;c&nbsp;</td>", "b\u00A0c")]
    [Arguments("<td><a href=\"https://a.example.test\">b&nbsp;</a>&nbsp;</td>", "[b](https://a.example.test)")]
    [Arguments("<td>&nbsp;</td>", "")]
    public async Task A_cell_leaves_out_the_no_break_spaces_at_its_edges_alone(string cell, string text)
    {
        var body = HtmlConversion.Of($"<table><tr><th>a</th></tr><tr>{cell}</tr></table>");
        await Assert.That(body.Markdown).IsEqualTo($"| a |\n| --- |\n| {text} |");

        var heading = HtmlConversion.Of($"<table><tr>{cell.Replace("td>", "th>", StringComparison.Ordinal)}</tr><tr><td>a</td></tr></table>");
        await Assert.That(heading.Markdown).IsEqualTo($"| {text} |\n| --- |\n| a |");
    }

    [Test]
    public async Task Two_lists_after_each_other_stay_two()
    {
        const string html = "<ul><li>a</li></ul><ul><li>b</li></ul><ol><li>c</li></ol><ol><li>d</li></ol>";

        await Assert.That(HtmlConversion.Of(html).Markdown).IsEqualTo("- a\n\n* b\n\n1. c\n\n1) d");
    }

    [Test]
    [Arguments("<span style=\"color:#ff0000\">a</span>", "coloured text")]
    [Arguments("<font color=\"red\">a</font>", "coloured text")]
    [Arguments("<span style=\"background-color:yellow\">a</span>", "a background colour")]
    [Arguments("<u>a</u>", "underlined text")]
    [Arguments("<span style=\"text-decoration:underline\">a</span>", "underlined text")]
    [Arguments("x<sup>2</sup>", "raised or lowered text")]
    [Arguments("<span style=\"font-size:20px\">a</span>", "text in another size")]
    [Arguments("<h1><span style=\"font-size:14px\">a</span></h1>", "text in another size")]
    [Arguments("<h1><span style=\"font-weight:normal\">a</span></h1>", "text of another weight")]
    [Arguments("<span style=\"font-family:Consolas\">a</span>", "text in another font")]
    [Arguments("<div style=\"text-align:center\">a</div>", "text that is centred or to the right")]
    [Arguments("<div align=\"right\">a</div>", "text that is centred or to the right")]
    [Arguments("<blockquote style=\"margin:0 0 0 40px\">a</blockquote>", "indented text")]
    [Arguments("<a href=\"#\" data-vss-mention=\"version:2.0,0a1b2c3d-0000-4000-8000-000000000001\">@Someone</a>", "a mention of a person or an item")]
    [Arguments("<a href=\"https://dev.azure.com/x/_workitems/edit/1\" data-vss-mention=\"version:1.0\">#1</a>", "a mention of a person or an item")]
    [Arguments("<a href=\"mailto:a@example.test\">a</a>", "a link to something else than a web page")]
    [Arguments("<a href=\"/relative\">a</a>", "a link to something else than a web page")]
    [Arguments("<a href=\"javascript:alert(1)\">a</a>", "a link to something else than a web page")]
    [Arguments("<a href=\"https://a.example.test\" title=\"More\">a</a>", "formatting the app does not know (title)")]
    [Arguments("<img src=\"data:image/png;base64,AAAA\">", "an image stored in the text itself")]
    [Arguments("<img src=\"cid:1\">", "an image without a web address")]
    [Arguments("<img src=\"https://a.example.test/a.png\" width=\"40\">", "an image with a size of its own")]
    [Arguments("<img src=\"https://a.example.test/a.png\" style=\"height:40px\">", "an image with a size of its own")]
    [Arguments("<table><tr><th colspan=\"2\">a</th></tr></table>", "a table with merged cells")]
    [Arguments("<table><tr><td>a</td></tr></table>", "a table without a heading row")]
    [Arguments("<table><tr><th>a</th></tr><tr><th>b</th></tr></table>", "a table with headings beside its rows")]
    [Arguments("<table><tr><th>a</th></tr><tr><td>b<br>c</td></tr></table>", "a table cell with more than one line of text")]
    [Arguments("<table><tr><th>a</th></tr><tr><td><ul><li>c</li></ul></td></tr></table>", "a table cell with more than one line of text")]
    [Arguments("<table><tr><th>a</th><th>b</th></tr><tr><td>c</td></tr></table>", "a table whose rows differ in length")]
    [Arguments("<table><caption>x</caption><tr><th>a</th></tr></table>", "a table with a caption, a foot or columns of its own")]
    [Arguments("<h2>a<br>b</h2>", "a heading with several lines")]
    [Arguments("<ol type=\"a\"><li>a</li></ol>", "a list with other numbers or marks")]
    [Arguments("<ol><li value=\"4\">a</li></ol>", "a list with other numbers or marks")]
    [Arguments("<pre>a <b>b</b></pre>", "formatting inside code")]
    [Arguments("<b><pre>a</pre></b>", "formatting inside code")]
    [Arguments("a<!-- b -->", "a hidden comment")]
    [Arguments("<abbr>a</abbr>", "formatting the app does not know (abbr)")]
    [Arguments("<script>a</script>", "formatting the app does not know (script)")]
    [Arguments("<div onclick=\"a()\">a</div>", "formatting the app does not know (onclick)")]
    [Arguments("<div class=\"note\">a</div>", "formatting the app does not know (class)")]
    [Arguments("<span style=\"opacity:0\">a</span>", "formatting the app does not know (opacity)")]
    [Arguments("<span style=\"display:none\">a</span>", "formatting the app does not know (display)")]
    [Arguments("<div>a", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("<b><i>a</b></i>", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("<p>a<ul><li>b</li></ul></p>", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("<div>x</div><a href=\"https://a.example.test/x\"></a>", "a link without any text")]
    [Arguments("a <a href=\"https://a.example.test/x\"> </a>b", "a link without any text")]
    [Arguments("<a href=\"https://a.example.test/x\"><b>&nbsp;</b><br></a>", "a link without any text")]
    [Arguments("<div><code> </code></div><div>x</div>", "code with nothing but spaces in it")]
    [Arguments("a<code>&nbsp;</code>b", "code with nothing but spaces in it")]
    [Arguments("<ol><li style=\"list-style-type:disc\">a</li></ol>", "a list with other numbers or marks")]
    [Arguments("<ol><li>a<ul><li>b</li></ul></li><li style=\"list-style-type:disc\">c</li></ol>", "a list with other numbers or marks")]
    [Arguments("<ul><li style=\"list-style-type:decimal\">a</li></ul>", "a list with other numbers or marks")]
    [Arguments("<div style=\"list-style-type:disc\"><ol><li>a</li></ol></div>", "a list with other numbers or marks")]
    [Arguments("<ul><li style=\"display:block\">a</li></ul>", "formatting the app does not know (display)")]
    [Arguments("<span style=\"color:var(--palette-black-alpha-4)\">a</span>", "coloured text")]
    [Arguments("<span style=\"color:var(--text-primary-color-faint, rgba(0,0,0,.1))\">a</span>", "coloured text")]
    [Arguments("<b style=\"font-weight:inherit\">a</b>", "text of another weight")]
    [Arguments("<h1 style=\"font-size:1em\">a</h1>", "text in another size")]
    [Arguments("<div dir=\"auto\">a</div>", "formatting the app does not know (dir)")]
    [Arguments("<img src=\"https://a.example.test/a.png\" align=\"left\">", "formatting the app does not know (align)")]
    [Arguments("<div title=\"a>b</div>", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("a &notanentity; b", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("&copy 2026", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("a</div>", "HTML with mistakes in it, such as a tag that is not closed")]
    [Arguments("<div><b>Note:</b>text</div>", "a layout Markdown cannot repeat")]
    public async Task What_Markdown_cannot_carry_is_named_and_nothing_is_converted(string html, string loss)
    {
        var conversion = HtmlConversion.Of(html);

        await Assert.That(conversion.Losses).Contains(loss);
        await Assert.That(conversion.Markdown).IsNull();
    }

    [Test]
    public async Task Every_ASCII_character_around_every_other_reads_as_written_or_is_refused()
    {
        List<string> wrong = [];
        var refused = 0;
        var marks = Enumerable.Range(33, 94).Select(i => (char)i).Where(c => !char.IsAsciiLetterOrDigit(c)).ToList();
        foreach (var (a, b) in marks.SelectMany(a => marks.Select(b => (a, b))))
        {
            foreach (var words in new[] { $"{a}{b} x", $"x{a}{b}x{b}{a}", $"{a}{a}{a}{b}", $"1{a}{b} 2" })
            {
                var conversion = HtmlConversion.Of($"<div>{System.Net.WebUtility.HtmlEncode(words)}</div>");
                refused += conversion.Markdown is null ? 1 : 0;
                if (conversion.Markdown is { } markdown && Words(markdown) != words.Trim())
                {
                    wrong.Add($"{words} became {markdown}");
                }
            }
        }

        await Assert.That(wrong).IsEmpty();
        await Assert.That(refused).IsEqualTo(0);
    }

    [Test]
    public async Task A_text_too_long_or_too_deep_is_refused_and_a_long_one_is_not()
    {
        await Assert.That(HtmlConversion.Of(new string('a', HtmlConversion.MaxLength + 1)).Losses).IsEquivalentTo(["its length"]);
        await Assert.That(HtmlConversion.Of(string.Concat(Enumerable.Repeat("<div>", 500)) + string.Concat(Enumerable.Repeat("</div>", 500))).Markdown).IsNull();
        await Assert.That(HtmlConversion.Of(string.Concat(Enumerable.Repeat("<div>Some <b>words</b> here</div>", 2000))).Markdown).IsNotNull();
    }

    [Test]
    public async Task Every_mix_of_lines_and_blanks_keeps_its_lines_or_is_refused()
    {
        string[] parts =
        [
            "a", " ", "&nbsp;", "<br>", "&nbsp;d", "e&nbsp;", "<b>c</b>", "<b>&nbsp;</b>", "<div>b</div>", "<div> </div>", "<div>&nbsp;</div>", "<div><br></div>",
            "<div><span>&nbsp;</span></div>", "<i>f<br></i>", "<code> </code>", "<a href=\"https://a.example.test\">&nbsp;</a>", "<a href=\"https://a.example.test\">g </a>",
        ];
        List<string> wrong = [];
        var checkedTexts = 0;
        // Three of them as they are, two in a list item and in a quote.
        var pairs = parts.SelectMany(a => parts.Select(b => a + b)).ToList();
        foreach (var (inner, isPair) in pairs.SelectMany(p => parts.Select(c => (p + c, false))).Concat(pairs.Select(p => (p, true))))
        {
            var isLoss = inner.Contains("<code>", StringComparison.Ordinal) || inner.Contains("\">&nbsp;</a>", StringComparison.Ordinal);
            foreach (var html in isPair ? [$"<ul><li>{inner}</li></ul>", $"<blockquote>{inner}</blockquote>"] : new[] { inner })
            {
                checkedTexts++;
                var conversion = HtmlConversion.Of(html);
                if (conversion.Markdown is null != isLoss)
                {
                    wrong.Add($"{html}: {string.Join(", ", conversion.Losses)}");
                }
                else if (conversion.Markdown is { } markdown && !Lines(markdown).SequenceEqual(BrowserLines(html)))
                {
                    wrong.Add($"{html} became {markdown.Replace("\n", "\\n", StringComparison.Ordinal)}");
                }
            }
        }

        await Assert.That(checkedTexts).IsEqualTo((17 * 17 * 17) + (17 * 17 * 2));
        await Assert.That(string.Join('\n', wrong.Take(20))).IsEqualTo(string.Empty);
    }

    [GeneratedRegex("""<img[^>]*alt="([^"]*)"[^>]*>|<(/?[a-z0-9]+)[^>]*>|[^<]+""")]
    private static partial Regex Token();

    [GeneratedRegex("[ \\t\\r\\n]+")]
    private static partial Regex OrdinarySpaces();

    // The lines a browser shows, read without the app's own reader; an empty one for one or more empty lines between two.
    private static List<string> BrowserLines(string html)
    {
        List<string> lines = [];
        var line = string.Empty;
        var isCode = false;
        foreach (Match token in Token().Matches(html))
        {
            var tag = token.Groups[2].Value;
            if (tag.Length == 0)
            {
                var text = System.Net.WebUtility.HtmlDecode(token.Groups[1].Success ? token.Groups[1].Value : token.Value).Split(isCode ? '\n' : '\0');
                foreach (var part in text[..^1])
                {
                    line += part;
                    End(isBreak: true);
                }

                line += text[^1];
            }
            else if (tag == "br" || tag.TrimStart('/') is "p" or "div" or "ul" or "ol" or "li" or "blockquote" or "pre" or "hr" or "table" or "thead" or "tbody" or "tr" or "td" or "th" or "h1" or "h2" or "h3")
            {
                End(tag == "br");
                isCode = tag == "pre" || (isCode && tag != "/pre");
            }
        }

        End(isBreak: false);
        return Tidy(lines);

        void End(bool isBreak)
        {
            var shown = OrdinarySpaces().Replace(line, " ").Trim(' ');
            if (shown.Length > 0 || isBreak)
            {
                lines.Add(string.IsNullOrWhiteSpace(shown) ? string.Empty : shown);
            }

            line = string.Empty;
        }
    }

    private static List<string> Lines(string markdown)
    {
        List<string> lines = [];
        Add(MarkdownBlocks.Read(markdown));
        return Tidy(lines);

        void Add(IEnumerable<MarkdownBlock> blocks)
        {
            foreach (var block in blocks)
            {
                lines.Add(string.Empty);
                lines.AddRange((string.Concat(block.Runs.Select(r => PathBreaksExtension.Strip(r.Text))) + block.Code).Split('\n').Select(l => OrdinarySpaces().Replace(l, " ").Trim(' ')));
                foreach (var part in block.Parts)
                {
                    Add(part);
                }
            }
        }
    }

    private static List<string> Tidy(List<string> lines)
    {
        List<string> tidy = [];
        foreach (var line in lines.Where(l => l.Length > 0 || (tidy.Count > 0 && tidy[^1].Length > 0)))
        {
            tidy.Add(line);
        }

        return tidy is [.., ""] ? tidy[..^1] : tidy;
    }

    private static string Words(string markdown) => string.Join(' ', Texts(MarkdownBlocks.Read(markdown)).SelectMany(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    private static IEnumerable<string> Texts(IEnumerable<MarkdownBlock> blocks) => blocks.SelectMany(b => new[]
    {
        PathBreaksExtension.Strip(string.Concat(b.Runs.Select(r => r.Text))), b.Code,
    }.Concat(b.Parts.SelectMany(Texts)));

    private static string Kinds(string markdown) => Kinds(MarkdownBlocks.Read(markdown));

    // Neighbouring paragraphs count as one: whether a line break or a gap parts them is spacing.
    private static string Kinds(IEnumerable<MarkdownBlock> blocks)
    {
        List<string> kinds = [];
        foreach (var block in blocks)
        {
            var kind = $"{block.Kind}{(block.Kind == MarkdownBlockKind.Heading ? block.Number : 0)}({string.Join('/', block.Parts.Select(Kinds))})";
            if (block.Kind != MarkdownBlockKind.Paragraph || kinds.LastOrDefault() != kind)
            {
                kinds.Add(kind);
            }
        }

        return string.Join(' ', kinds);
    }
}
