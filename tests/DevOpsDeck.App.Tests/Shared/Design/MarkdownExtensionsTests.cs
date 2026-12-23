using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// What <see cref="MarkdownText.Pipeline"/> adds to Markdown as Azure DevOps shows it: a single newline is a line break,
/// <c>&lt;details&gt;</c> sections (and only they) of HTML, <c>#123</c> and <c>!123</c> mentions, and break
/// opportunities in long paths. Each rule with the cases it must leave alone.
/// </summary>
public class MarkdownExtensionsTests
{
    private static readonly Guid _person = Guid.Parse("7B1D2E00-0000-4000-8000-0000000000A1");

    [Test]
    public async Task A_single_newline_in_a_paragraph_is_a_line_break()
    {
        var document = Parse("Resolved: #4102\nResolved: #4103");

        await Assert.That(document.Count).IsEqualTo(1);
        await Assert.That(document.Descendants<LineBreakInline>().Single().IsHard).IsTrue();
    }

    [Test]
    public async Task A_newline_in_code_stays_a_newline()
    {
        var document = Parse("```\nfirst\nsecond\n```\n\n`a` b");

        await Assert.That(document.Descendants<LineBreakInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<FencedCodeBlock>().Single().Lines.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_details_section_holds_its_markdown_and_names_its_summary()
    {
        const string Markdown = """
            > ✓ Diff coverage check succeeded.

            <details> <summary> Details </summary>

            | Changed files | Lines covered |
            |---|---|
            | [src/A.cs](https://example.com/a) | 1/1 |

            - one
            - two

            </details>

            After.
            """;

        var document = Parse(Markdown);
        var details = document.Descendants<DetailsSection>().Single();

        await Assert.That(details.Summary).IsEqualTo("Details");
        await Assert.That(details.StartsOpen).IsFalse();
        await Assert.That(details.Descendants<Table>().Count()).IsEqualTo(1);
        await Assert.That(details.Descendants<ListBlock>().Count()).IsEqualTo(1);
        await Assert.That(document.Descendants<ParagraphBlock>().Last().Inline!.FirstChild!.ToString()).IsEqualTo("After.");
        await Assert.That(Literal(document)).DoesNotContain("<details>");
    }

    [Test]
    [Arguments("<details open>")]
    [Arguments("<details open=\"\">")]
    [Arguments("<DETAILS Open='open'>")]
    public async Task The_open_attribute_opens_it(string tag)
    {
        var details = Parse($"{tag}\n<summary>Coverage</summary>\n\nInside\n\n</details>").Descendants<DetailsSection>().Single();

        await Assert.That(details.StartsOpen).IsTrue();
        await Assert.That(details.Summary).IsEqualTo("Coverage");
    }

    [Test]
    public async Task Details_nest()
    {
        var document = Parse("<details><summary>Outer</summary>\n\nA\n\n<details><summary>Inner</summary>\n\nB\n\n</details>\n\n</details>");
        var outer = document.Descendants<DetailsSection>().First();

        await Assert.That(outer.Summary).IsEqualTo("Outer");
        await Assert.That(outer.Descendants<DetailsSection>().Single().Summary).IsEqualTo("Inner");
    }

    [Test]
    public async Task Details_without_a_summary_are_labelled_details()
    {
        var details = Parse("<details>\n\nHidden text\n\n</details>").Descendants<DetailsSection>().Single();

        await Assert.That(details.Summary).IsEqualTo(DetailsSection.DefaultSummary);
    }

    [Test]
    [Arguments("<details>\n\nNever closed", "<details>")]
    [Arguments("Text\n\n</details>", "</details>")]
    [Arguments("<summary>Alone</summary>", "<summary>Alone</summary>")]
    public async Task Unpaired_tags_show_as_written(string markdown, string shown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<DetailsSection>().Any()).IsFalse();
        await Assert.That(Literal(document)).Contains(shown);
    }

    [Test]
    public async Task Details_in_code_stay_code()
    {
        var document = Parse("```html\n<details>\n<summary>s</summary>\n</details>\n```\n\n    <details>\n    </details>\n\n`<details>`");

        await Assert.That(document.Descendants<DetailsSection>().Any()).IsFalse();
        await Assert.That(document.Descendants<CodeBlock>().Count()).IsEqualTo(2);
    }

    [Test]
    public async Task Other_html_around_details_stays_text()
    {
        var document = Parse("<details><summary>s</summary>\n\n<script>alert(1)</script> <b>b</b>\n\n</details>\n\n<div>x</div>");

        await Assert.That(document.Descendants<HtmlBlock>().Any()).IsFalse();
        await Assert.That(document.Descendants<HtmlInline>().Any()).IsFalse();
        await Assert.That(Literal(document)).Contains("<script>alert(1)</script>");
        await Assert.That(Literal(document)).Contains("<div>x</div>");
    }

    [Test]
    public async Task A_line_with_text_beside_a_tag_is_not_a_details_tag()
    {
        var document = Parse("<details><summary>s</summary>hidden</details>");

        await Assert.That(document.Descendants<DetailsSection>().Any()).IsFalse();
        await Assert.That(Literal(document)).Contains("<details><summary>s</summary>hidden</details>");
    }

    [Test]
    [Arguments("Closes #4102.", MentionKind.WorkItem, 4102)]
    [Arguments("#4102 first", MentionKind.WorkItem, 4102)]
    [Arguments("(see !4817)", MentionKind.PullRequest, 4817)]
    [Arguments("builds on !4821, and", MentionKind.PullRequest, 4821)]
    [Arguments("- #12345", MentionKind.WorkItem, 12345)]
    public async Task Mentions_are_found(string markdown, MentionKind kind, int id)
    {
        var mention = Parse(markdown).Descendants<MentionInline>().Single();

        await Assert.That(mention.Kind).IsEqualTo(kind);
        await Assert.That(mention.Id).IsEqualTo(id);
        await Assert.That(MarkdownMentions.Find(markdown)).IsEquivalentTo(new[] { (kind, id) });
    }

    [Test]
    [Arguments("#fff")]
    [Arguments("abc#123")]
    [Arguments("#123abc")]
    [Arguments("#12_3")]
    [Arguments("`#123` and `!4821`")]
    [Arguments("```\n#123\n```")]
    [Arguments("[see #123](https://example.com)")]
    [Arguments("#1234567890")]
    [Arguments("&#123; entity")]
    [Arguments("# Heading")]
    [Arguments("#heading")]
    [Arguments("x!123")]
    public async Task These_are_not_mentions(string markdown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<MentionInline>().Any()).IsFalse();
        await Assert.That(MarkdownMentions.Find(markdown)).IsEmpty();
    }

    [Test]
    public async Task Mentions_are_found_once_each_in_order()
    {
        var found = MarkdownMentions.Find("#4102 and #4103, again #4102, then !4817");

        await Assert.That(found).IsEquivalentTo(
            new[] { (MentionKind.WorkItem, 4102), (MentionKind.WorkItem, 4103), (MentionKind.PullRequest, 4817) },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Long_paths_break_after_separators_but_not_before_the_extension()
    {
        var broken = PathBreaksExtension.WithBreaks("see src/Export.Worker/Features/RetryBudget.cs now");

        await Assert.That(broken).IsEqualTo("see src/​Export.​Worker/​Features/​RetryBudget.cs now");
        await Assert.That(PathBreaksExtension.Strip(broken)).IsEqualTo("see src/Export.Worker/Features/RetryBudget.cs now");
    }

    [Test]
    [Arguments("short/path.cs")]
    [Arguments("Fabrikam.Telemetry.Exporters")]
    [Arguments("<script>alert('x')</script>")]
    [Arguments("a sentence with no path in it at all")]
    public async Task Short_words_names_without_a_slash_and_html_are_left_alone(string text)
    {
        await Assert.That(PathBreaksExtension.WithBreaks(text)).IsEqualTo(text);
    }

    [Test]
    public async Task Paths_break_in_table_cells_and_link_text_never_in_code()
    {
        const string Path = "src/Export.Worker/Features/Retry/Budgets/TenantRetryBudgetRegistry.cs";
        var document = Parse($"| File |\n|---|\n| [{Path}](https://example.com/{Path}) |\n\n`{Path}`");

        var linkText = document.Descendants<LinkInline>().Single().Descendants<LiteralInline>().Single().Content.ToString();
        await Assert.That(linkText).Contains("src/​Export");
        await Assert.That(document.Descendants<LinkInline>().Single().Url).IsEqualTo($"https://example.com/{Path}");
        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo(Path);
    }

    private static string Literal(MarkdownDocument document) =>
        string.Join("|", document.Descendants<LiteralInline>().Select(l => l.Content.ToString()));

    [Test]
    [Arguments("@<7B1D2E00-0000-4000-8000-0000000000A1>: can you look at this?")]
    [Arguments("A note for @<7B1D2E00-0000-4000-8000-0000000000A1>: the build")]
    [Arguments("ask @<7b1d2e00-0000-4000-8000-0000000000a1> first")]
    [Arguments("(@<7B1D2E00-0000-4000-8000-0000000000A1>)")]
    [Arguments("- @<7B1D2E00-0000-4000-8000-0000000000A1>")]
    [Arguments("**@<7B1D2E00-0000-4000-8000-0000000000A1>** wrote it")]
    public async Task Person_mentions_are_found_in_either_case(string markdown)
    {
        var mention = Parse(markdown).Descendants<PersonMentionInline>().Single();

        await Assert.That(mention.Id).IsEqualTo(_person);
        await Assert.That(mention.Text).IsEqualTo("@<7B1D2E00-0000-4000-8000-0000000000A1>");
        await Assert.That(MarkdownMentions.FindPeople(markdown)).IsEquivalentTo(new[] { _person });
        await Assert.That(MarkdownMentions.MayHaveMentions(markdown)).IsTrue();
    }

    [Test]
    [Arguments("`@<7B1D2E00-0000-4000-8000-0000000000A1>` in code")]
    [Arguments("```\n@<7B1D2E00-0000-4000-8000-0000000000A1>\n```")]
    [Arguments("    @<7B1D2E00-0000-4000-8000-0000000000A1> indented")]
    [Arguments("[@<7B1D2E00-0000-4000-8000-0000000000A1>](https://example.com)")]
    [Arguments("mail@<7B1D2E00-0000-4000-8000-0000000000A1>")]
    [Arguments("&@<7B1D2E00-0000-4000-8000-0000000000A1>")]
    [Arguments("@7B1D2E00-0000-4000-8000-0000000000A1")]
    [Arguments("@<7B1D2E00-0000-4000-8000-0000000000A>")]
    [Arguments("@<7B1D2E00-0000-4000-8000-0000000000A10>")]
    [Arguments("@<7B1D2E000000400080000000000000A1>")]
    [Arguments("@<{7B1D2E00-0000-4000-8000-0000000000A1}>")]
    [Arguments("@<7B1D2E00-0000-4000-8000-0000000000AG>")]
    [Arguments("@<7B1D2E00-0000-4000-8000-0000000000A1")]
    [Arguments("@ <7B1D2E00-0000-4000-8000-0000000000A1>")]
    [Arguments("@<Robin Sample>")]
    [Arguments("@Robin")]
    public async Task These_are_not_person_mentions(string markdown)
    {
        var document = Parse(markdown);

        await Assert.That(document.Descendants<PersonMentionInline>().Any()).IsFalse();
        await Assert.That(MarkdownMentions.FindPeople(markdown)).IsEmpty();
    }

    [Test]
    public async Task A_bare_id_in_angle_brackets_is_text_not_a_tag_or_an_autolink()
    {
        // HTML is off (DisableHtml) and an autolink needs a scheme or an '@' inside, so Markdig leaves "<GUID>" as text;
        // only "@<GUID>" is a mention.
        var document = Parse("see <7B1D2E00-0000-4000-8000-0000000000A1> and <b>x</b>");

        await Assert.That(document.Descendants<LinkInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<AutolinkInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<HtmlInline>().Any()).IsFalse();
        await Assert.That(document.Descendants<PersonMentionInline>().Any()).IsFalse();
        await Assert.That(string.Concat(document.Descendants<LiteralInline>().Select(l => l.Content.ToString())))
            .Contains("<7B1D2E00-0000-4000-8000-0000000000A1>");
    }

    [Test]
    public async Task People_are_found_once_each_in_order_beside_work_items()
    {
        const string Other = "0a11e700-0000-4000-8000-000000000002";
        var markdown = $"@<{Other}> and #4102 and @<7B1D2E00-0000-4000-8000-0000000000A1>, again @<{Other.ToUpperInvariant()}>";

        await Assert.That(MarkdownMentions.FindPeople(markdown)).IsEquivalentTo(
            new[] { Guid.Parse(Other), _person }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(MarkdownMentions.Find(markdown)).IsEquivalentTo(new[] { (MentionKind.WorkItem, 4102) });
    }

    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline);
}
