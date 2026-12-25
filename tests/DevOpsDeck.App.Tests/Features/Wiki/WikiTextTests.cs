using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Markdown;
using MarkView.Avalonia.Rendering;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>What only a wiki page has, as Markdown.</summary>
public sealed class WikiTextTests
{
    private const string Web = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_wiki/wikis/w?pagePath=%2FA";

    private static WikiDocument Read(string text, params WikiPageRef[] below) => WikiText.Read(text, Web, below, p => "https://example.test" + Uri.EscapeDataString(p));

    [Test]
    public async Task The_contents_list_every_heading_once_where_it_stands()
    {
        var page = Read("First.\n\n[[_TOC_]]\n\n# One\n\n### Deep *down*\n\n## Two\n\n[[_TOC_]]\n\n# `Three`");

        await Assert.That(page.Markdown).Contains($"First.\n\n\n**Contents**\n\n- [One]({Web}#one)\n  - [Deep down]({Web}#deep-down)\n  - [Two]({Web}#two)\n- [Three]({Web}#three)\n");
        await Assert.That(page.Markdown.Split("**Contents**").Length).IsEqualTo(2);
        await Assert.That(page.Markdown).Contains("[[_TOC_]]").Because("Azure DevOps fills in the first only");
        await Assert.That(page.Headings.Select(h => (h.Level, h.Text))).IsEquivalentTo([(1, "One"), (3, "Deep down"), (2, "Two"), (1, "Three")]);
    }

    [Test]
    public async Task On_this_page_has_every_heading_from_two_on_and_a_link_finds_its_own()
    {
        var headings = Read("## One\n\n###### Deep\n\n## One\n\n# Is it, *really*?").Headings;

        await Assert.That(WikiHeadings.Outline(headings)).IsEquivalentTo(
            [new WikiOutlineLine("One", 1, 0), new("Deep", 3, 1), new("One", 1, 2), new("Is it, really?", 0, 3)]);
        await Assert.That(WikiHeadings.Outline(Read("# Alone").Headings)).IsEmpty();
        await Assert.That(WikiHeadings.IndexOf(headings, "one-1")).IsEqualTo(2);
        await Assert.That(WikiHeadings.IndexOf(headings, "is-it,-really?")).IsEqualTo(3);
        await Assert.That(WikiHeadings.IndexOf(headings, "gone")).IsNull();
        await Assert.That(WikiHeadings.IndexOf(headings, null)).IsNull();
    }

    [Test]
    public async Task The_contents_in_code_are_text()
    {
        const string Text = "```\n[[_TOC_]]\n# No heading\n```\n\n# One";
        var page = Read(Text);

        await Assert.That(page.Markdown).IsEqualTo(Text);
        await Assert.That(page.Headings.Select(h => h.Text)).IsEquivalentTo(["One"]);
    }

    [Test]
    [Arguments("    [[_TOC_]]")]
    [Arguments("Text\n\n    $$\n    x^2\n    $$\n\nMore")]
    [Arguments("Text\n\n    ::: mermaid\n    graph LR\n    :::")]
    [Arguments("\t[[_TOSP_]]")]
    [Arguments("    ```mermaid\n    graph LR\n    ```")]
    [Arguments("- One\n\n      [[_TOC_]]")]
    public async Task Indented_code_is_left_as_it_is_written(string code)
    {
        await Assert.That(Read(code, new WikiPageRef("/A/B", null, false)).Markdown).IsEqualTo(code);
    }

    // Four spaces in a list, or after a line of text, are not code.
    [Test]
    public async Task What_only_stands_further_in_is_no_code()
    {
        await Assert.That(Read("1. One\n\n    ::: video\n    <iframe>\n    :::").Markdown).Contains("**Video.**");
    }

    [Test]
    public async Task The_pages_below_are_links_and_nothing_when_there_are_none()
    {
        var page = Read("[[_TOSP_]]", new WikiPageRef("/A/B [1]", null, false), new WikiPageRef("/A/C", null, true));

        await Assert.That(page.Markdown.Trim()).IsEqualTo("**Child pages**\n\n- [B \\[1\\]](https://example.test%2FA%2FB%20%5B1%5D)\n- [C](https://example.test%2FA%2FC)");
        await Assert.That(Read("[[_TOSP_]]").Markdown.Trim()).IsEmpty();
    }

    [Test]
    [Arguments("```math\nx^2\n```", "Formula", "x^2")]
    [Arguments("$$\nx^2\n$$", "Formula", "x^2")]
    [Arguments("$$x^2$$", "Formula", "x^2")]
    [Arguments("::: video\n<iframe src=\"https://v.test\"></iframe>\n:::", "Video", "<iframe src=\"https://v.test\"></iframe>")]
    [Arguments("::: query-table 5a3c1e00\n:::", "Work item query", "query-table 5a3c1e00")]
    public async Task What_the_app_does_not_draw_is_a_box_with_its_text(string text, string what, string shown)
    {
        await Assert.That(Read(text).Markdown.Trim())
            .IsEqualTo($"> **{what}.** The app shows its text. [Open in browser]({Web})\n>\n> ```\n> {shown}\n> ```");
    }

    [Test]
    [Arguments("::: mermaid\ngraph LR")]
    [Arguments("::: mermaid\ngraph LR\n:::")]
    [Arguments(":::mermaid\ngraph LR\n[[_TOC_]]\n:::")]
    [Arguments("```mermaid\ngraph LR\n```")]
    [Arguments("1. One\n\n    ::: mermaid\n    graph LR\n    :::")]
    [Arguments("::: note\nHello\n:::")]
    [Arguments("$$\nx^2")]
    [Arguments("It costs $5 and $6.")]
    [Arguments("```csharp\nvar x = 1;\n```")]
    [Arguments("---\nowner: Noor")]
    public async Task What_it_does_not_know_stays_as_written(string text) => await Assert.That(Read(text).Markdown).IsEqualTo(text);

    [Test]
    public async Task A_box_cannot_be_left_by_its_text()
    {
        var page = Read("::: video\n```\n# Out\n```\n:::");

        await Assert.That(page.Markdown).Contains("> ````\n> ```\n> # Out\n> ```\n> ````");
        await Assert.That(page.Headings).IsEmpty();
    }

    [Test]
    public async Task A_header_is_a_table()
    {
        var page = Read("---\nowner: \"Noor | Sample\"\ntags:\n  - a\n  - b\n---\nText");

        await Assert.That(page.Markdown).IsEqualTo("| owner | tags |\n| --- | --- |\n| Noor \\| Sample | a, b |\n\nText");
    }

    [Test]
    public async Task A_header_of_more_than_names_and_values_is_shown_as_written() =>
        await Assert.That(Read("---\na:\n  b:\n    c\n---\nText").Markdown).IsEqualTo("```yaml\na:\n  b:\n    c\n```\n\nText");

    [Test]
    public async Task A_link_to_a_heading_gets_the_id_of_the_view()
    {
        var page = Read("# Who moves it?\n\n[a](#who-moves-it%3F) [b](#Who-Moves-It) [c](#gone) `[d](#who-moves-it%3F)`");

        // Under the page's own address: MarkView would keep "#x" for itself.
        await Assert.That(page.Markdown).EndsWith($"[a]({Web}#who-moves-it) [b]({Web}#who-moves-it) [c]({Web}#gone) `[d](#who-moves-it%3F)`");
    }

    [Test]
    public async Task A_link_to_a_heading_may_have_a_title_or_stand_apart()
    {
        var page = Read("# One\n\n[a](#one \"The first\") [b][far] #one\n\n[far]: #one\n\n```\n[far]: #one\n```");

        await Assert.That(page.Markdown).EndsWith($"[a]({Web}#one \"The first\") [b][far] #one\n\n[far]: {Web}#one\n\n```\n[far]: #one\n```");
    }

    [Test]
    public async Task An_empty_page_is_empty()
    {
        await Assert.That(Read(string.Empty).Markdown).IsEmpty();
        await Assert.That(WikiText.Read(null, Web, [], _ => null).Headings).IsEmpty();
    }

    [Test]
    public async Task Heading_ids_are_those_of_the_view()
    {
        string[] headings = ["API & data: v2.1", "Same", "Same", "Same-1", "Same", "Så här?", "??", "Two  spaces", "a_b"];
        var theirs = new SlugGenerator();
        var ours = Read(string.Join("\n\n", headings.Select(h => "# " + h))).Headings;

        await Assert.That(string.Join('|', ours.Select(h => h.Id))).IsEqualTo(string.Join('|', headings.Select(h => theirs.GenerateSlug(h))));
    }

    [Test]
    public async Task The_result_is_parsed_by_the_view()
    {
        var page = Read("---\na: b\n---\n[[_TOC_]]\n# One\n::: mermaid\nx\n:::\n[[_TOSP_]]", new WikiPageRef("/A/C", null, false));

        await Assert.That(() => Markdig.Markdown.Parse(page.Markdown, MarkdownText.Pipeline)).ThrowsNothing();
    }
}
