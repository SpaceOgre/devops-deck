using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Gallery;
using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// <c>br</c> in a table's cells, <c>p</c> and the coloured <c>span</c> (<see cref="InlineHtmlTagsExtension"/>): what a
/// reader sees of each, and what stays the text it was written as.
/// </summary>
public class LineBreaksAndSpansTests
{
    [Test]
    [Arguments("| x<br>y | z |\n|---|---|", "x/y | z")]
    [Arguments("| h | i |\n|---|---|\n| x<br/>y | z |", "h | i ; x/y | z")]
    [Arguments("| h | i |\n|---|---|\n| a | b<BR />c |", "h | i ; a | b/c")]
    [Arguments("| h | i |\n|---|---|\n| <br> | <br>x<br> |", "h | i ; / | /x/")]
    [Arguments("| h | i |\n|---|---|\n| a<br>b<br>c | d |", "h | i ; a/b/c | d")]
    [Arguments("h<br>1 | i\n---|---\na<br>b | c", "h/1 | i ; a/b | c")]
    [Arguments("| h | i |\n|---|---|\n| a\\|<br>b | c |", "h | i ; a|/b | c")]
    [Arguments("| h | i |\n|---|---|\n| `a<br>b` | c<br>d |", "h | i ; `a<br>b` | c/d")]
    [Arguments("| h |\n|---|\n| <p>one</p><p>two</p> |", "h ; one/two")]
    [Arguments("| h |\n|---|\n| <p>one</p> |", "h ; one")]
    public async Task A_break_stays_inside_its_cell(string markdown, string rows)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<Table>().Count()).IsEqualTo(1);
        await Assert.That(document.Count).IsEqualTo(1);
        await Assert.That(Rows(document.Descendants<Table>().Single())).IsEqualTo(rows);
    }

    [Test]
    public async Task A_pair_in_a_cell_holds_both_its_lines()
    {
        var document = Parse("| h | i |\n|---|---|\n| <b>a<br>b</b> | **c<br>d** |\n| <span style=\"color:red\">e<br>f</span> | g |");

        var emphasis = document.Descendants<EmphasisInline>().ToList();
        await Assert.That(emphasis.Count).IsEqualTo(2);
        await Assert.That(emphasis.Count(e => e.Descendants<LineBreakInline>().Count() == 1)).IsEqualTo(2);
        await Assert.That(document.Descendants<ColourSpanInline>().Single().Descendants<LineBreakInline>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task A_pair_across_two_cells_stays_text()
    {
        var document = Parse("| h | i |\n|---|---|\n| <b>a | b</b> |");

        await Assert.That(document.Descendants<EmphasisInline>().Any()).IsFalse();
        await Assert.That(Words(document)).Contains("<b>a");
        await Assert.That(Words(document)).Contains("b</b>");
    }

    [Test]
    [Arguments("<span style=\"color:red\">x</span>", "#FF0000")]
    [Arguments("<SPAN STYLE='Color: Green;'>x</span>", "#008000")]
    [Arguments("<span style = \" color : #0af \" >x</span>", "#00AAFF")]
    [Arguments("<span style=\"color:#A1b2C3\">x</span>", "#A1B2C3")]
    [Arguments("<span style=\"color: rgb( 1, 2 ,255 )\">x</span>", "#0102FF")]
    [Arguments("<span style=\"color:red; color:blue\">x</span>", "#0000FF")]
    [Arguments("<span style=\"background:url(a.png); font-size:40px; color:red\">x</span>", "#FF0000")]
    [Arguments("<span style=\"background-color:blue;color:red\">x</span>", "#FF0000")]
    public async Task A_plain_colour_is_read_and_nothing_else_of_the_style(string markdown, string colour)
    {
        var document = Parse(markdown);
        var span = document.Descendants<ColourSpanInline>().Single();

        await Assert.That(span.Colour.ToString()).IsEqualTo(colour);
        await Assert.That(Words(document)).IsEqualTo("x");
        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
    }

    [Test]
    [Arguments("<span style=\"\">x</span>")]
    [Arguments("<span style=\"font-weight:bold\">x</span>")]
    [Arguments("<span style=\"background-color:red\">x</span>")]
    public async Task A_style_without_a_colour_shows_the_words(string markdown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<ColourSpanInline>().Any()).IsFalse();
        await Assert.That(Words(document)).IsEqualTo("x");
    }

    [Test]
    [Arguments("<span>x</span>")]
    [Arguments("<span class=\"a\">x</span>")]
    [Arguments("<span style=\"color:red\" class=\"a\">x</span>")]
    [Arguments("<span class=\"a\" style=\"color:red\">x</span>")]
    [Arguments("<span style=color:red>x</span>")]
    [Arguments("<span style=\"color:url(a)\">x</span>")]
    [Arguments("<span style=\"color:var(--x)\">x</span>")]
    [Arguments("<span style=\"color:expression(1)\">x</span>")]
    [Arguments("<span style=\"color:transparent\">x</span>")]
    [Arguments("<span style=\"color:#12345\">x</span>")]
    [Arguments("<span style=\"color:rgb(256,0,0)\">x</span>")]
    [Arguments("<span style=\"color:red !important\">x</span>")]
    [Arguments("<span style=\"color:\">x</span>")]
    [Arguments("<span style=\"background:url(a)\">x</span>")]
    [Arguments("<span style=\"color:red\">x")]
    [Arguments("x</span>")]
    [Arguments("<span style=\"color:red\"/>x")]
    [Arguments("<span onclick=\"go()\" style=\"color:red\">x</span>")]
    [Arguments("<p class=\"a\">x</p>")]
    [Arguments("<p align=\"x\">y</p>")]
    [Arguments("<p>no end")]
    [Arguments("no start</p>")]
    [Arguments("<p/>")]
    public async Task Anything_else_stays_as_written(string markdown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<ColourSpanInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<LineBreakInline>().Any()).IsFalse();
        await Assert.That(Words(document)).IsEqualTo(markdown);
    }

    [Test]
    public async Task A_tag_longer_than_the_bound_stays_text()
    {
        var markdown = $"<span style=\"font-family:{new string('a', 200)};color:red\">x</span>";

        await Assert.That(Words(Parse(markdown))).IsEqualTo(markdown);
    }

    [Test]
    public async Task The_inner_of_two_spans_wins_and_markdown_works_between_them()
    {
        var document = Parse("<span style=\"color:red\">a **b** <span style=\"color:blue\">[c](https://example.com)</span></span>");

        var spans = document.Descendants<ColourSpanInline>().ToList();
        await Assert.That(spans.Count).IsEqualTo(2);
        await Assert.That(spans[0].Descendants<EmphasisInline>().Count()).IsEqualTo(1);
        await Assert.That(spans[1].Parent).IsSameReferenceAs(spans[0]);
        await Assert.That(spans[1].Descendants<LinkInline>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task A_refused_span_takes_its_own_end_and_not_the_one_around_it()
    {
        var document = Parse("<span style=\"color:red\">a <span class=\"x\">b</span> c</span>");

        var span = document.Descendants<ColourSpanInline>().Single();
        await Assert.That(Words(span)).IsEqualTo("a <span class=\"x\">b</span> c");
    }

    [Test]
    [Arguments("<p>one</p>", "one")]
    [Arguments("<P>one</P>", "one")]
    [Arguments("<p align=\"center\">one</p>", "one")]
    [Arguments("<p>one</p><p>two</p>", "one//two")]
    [Arguments("<p>one</p>\n<p>two</p>", "one//two")]
    [Arguments("before <p>one</p> after", "before //one// after")]
    [Arguments("before<p>one</p>after", "before//one//after")]
    [Arguments("<p>\none\n</p>", "one")]
    [Arguments("a<br><p>b</p>", "a//b")]
    [Arguments("<p><b>one</b></p>", "one")]
    [Arguments("<p></p>", "")]
    [Arguments("<p>one</p><p></p><p>two</p>", "one//two")]
    public async Task A_paragraph_is_on_lines_of_its_own(string markdown, string shown)
    {
        await Assert.That(Lines(Parse(markdown).Descendants<ParagraphBlock>().Single().Inline!)).IsEqualTo(shown);
    }

    [Test]
    public async Task A_tag_in_code_stays_as_written()
    {
        var document = Parse("`<p>a</p>` and\n\n```\n<span style=\"color:red\">b</span><br>\n```");

        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo("<p>a</p>");
        await Assert.That(document.Descendants<ColourSpanInline>().Any()).IsFalse();
    }

    [Test]
    public async Task A_table_written_from_HTML_keeps_its_breaks()
    {
        var markdown = HtmlMarkdown.Translate("<table><tr><th>A</th></tr><tr><td>x<br>y</td></tr></table>");

        await Assert.That(Rows(Parse(markdown).Descendants<Table>().Single())).IsEqualTo("A ; x/y");
        var written = MarkdownBlocks.Write(MarkdownBlocks.Read(markdown), '_');
        await Assert.That(written).IsEqualTo("| A |\n| --- |\n| x<br>y |");
    }

    [Test]
    public async Task A_columns_width_counts_no_hidden_tag()
    {
        var table = Parse("| h |\n|---|\n| <span style=\"color:green\">ok</span> |").Descendants<Table>().Single();
        var cell = table.Descendants<TableCell>().Last();

        await Assert.That(cell.Span.Length - (int)cell.GetData(InlineHtmlTagPairs.HiddenLength)!).IsEqualTo("ok".Length);
    }

    [Test]
    public async Task Every_colour_name_can_be_read_on_every_surface_of_both_themes()
    {
        List<string> unread = [];
        foreach (var theme in new[] { "Dark", "Light" })
        {
            var colours = TokenContrastTests.LoadColours(theme);
            var surfaces = Contrast.TextSurfaces.Select(k => HexColour.Parse(colours[k])!.Value).ToList();
            foreach (var name in CssColour.Names)
            {
                var colour = CssColour.Parse(name)!.Value;
                var shown = IconColour.Readable(colour, surfaces, Contrast.MinimumText);
                if (shown is not { } c || surfaces.Exists(s => Contrast.Ratio((c.R, c.G, c.B), (s.R, s.G, s.B)) < Contrast.MinimumText))
                {
                    unread.Add($"{name} in {theme}");
                }
            }
        }

        await Assert.That(string.Join('\n', unread)).IsEmpty();
        await Assert.That(CssColour.Names.Count).IsEqualTo(148);
    }

    [Test]
    public async Task The_gallerys_sample_shows_a_coloured_paragraph_and_a_table()
    {
        var document = Parse(new GalleryViewModel().MarkdownSample);

        var spans = document.Descendants<ColourSpanInline>().ToList();
        await Assert.That(spans.Count).IsEqualTo(3);
        await Assert.That(document.Descendants<TableCell>().Count(cell => cell.Descendants<ColourSpanInline>().Any())).IsEqualTo(1);
    }

    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline);

    private static string Rows(Table table) => string.Join(
        " ; ",
        table.OfType<TableRow>().Select(row => string.Join(
            " | ",
            row.OfType<TableCell>().Select(cell => Lines(cell.Descendants<ParagraphBlock>().SingleOrDefault()?.Inline)))));

    // Its words, a slash for each line break and backticks round code.
    private static string Lines(ContainerInline? inlines) => inlines is null
        ? string.Empty
        : string.Concat(inlines.Descendants<LeafInline>().Select(leaf => leaf switch
        {
            LiteralInline literal => literal.Content.ToString(),
            LineBreakInline => "/",
            CodeInline code => $"`{code.Content}`",
            _ => "?",
        }));

    private static string Words(MarkdownObject root) =>
        string.Concat(root.Descendants<LiteralInline>().Select(l => l.Content.ToString()));
}
