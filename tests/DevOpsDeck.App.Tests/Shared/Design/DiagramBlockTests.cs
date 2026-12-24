using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>Where a Mermaid diagram starts and ends in a text, in the two ways Azure DevOps has for one.</summary>
public sealed class DiagramBlockTests
{
    [Test]
    [Arguments("::: mermaid\ngraph LR\nA --> B\n:::")]
    [Arguments(":::mermaid\ngraph LR\nA --> B\n:::")]
    [Arguments("::: Mermaid  \r\ngraph LR\r\nA --> B\r\n:::\r\n")]
    [Arguments("```mermaid\ngraph LR\nA --> B\n```")]
    [Arguments("``` mermaid\ngraph LR\nA --> B\n```")]
    [Arguments("~~~~mermaid\ngraph LR\nA --> B\n~~~~")]
    [Arguments("  ::: mermaid\n  graph LR\n  A --> B\n  :::")]
    [Arguments("- One\n\n  ```mermaid\n  graph LR\n  A --> B\n  ```")]
    [Arguments("> ::: mermaid\n> graph LR\n> A --> B\n> :::")]
    [Arguments("Words before\n::: mermaid\ngraph LR\nA --> B\n:::\nwords after")]
    public async Task A_diagram_is_read_as_written(string text)
    {
        var diagrams = Diagrams(text);

        await Assert.That(diagrams.Count).IsEqualTo(1);
        await Assert.That(diagrams[0].Written.ReplaceLineEndings("\n")).IsEqualTo("graph LR\nA --> B");
    }

    [Test]
    public async Task The_text_goes_on_after_a_diagram()
    {
        var document = Markdig.Markdown.Parse("::: mermaid\ngraph LR\n# no heading\n:::\n# One\n::: mermaid\npie\n:::", MarkdownText.Pipeline);

        await Assert.That(document.Descendants<DiagramBlock>().Count()).IsEqualTo(2);
        await Assert.That(document.Descendants<HeadingBlock>().Count()).IsEqualTo(1);
    }

    [Test]
    [Arguments("::: mermaid\ngraph LR\n\n# The rest of the page")]
    [Arguments("::: mermaids\ngraph LR\n:::")]
    [Arguments("::: note\nmermaid\n:::")]
    [Arguments("```text\n::: mermaid\ngraph LR\n:::\n```")]
    [Arguments("    ::: mermaid\n    graph LR\n    :::")]
    [Arguments("`mermaid`")]
    public async Task What_is_no_diagram_is_not_read_as_one(string text) => await Assert.That(Diagrams(text)).IsEmpty();

    private static List<DiagramBlock> Diagrams(string text) => [.. Markdig.Markdown.Parse(text, MarkdownText.Pipeline).Descendants<DiagramBlock>()];
}
