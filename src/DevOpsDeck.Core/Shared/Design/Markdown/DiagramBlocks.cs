using System.Text.RegularExpressions;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>A Mermaid diagram's text: <c>::: mermaid</c> or a fence with the language <c>mermaid</c>. What does not draw it shows it as code.</summary>
public sealed class DiagramBlock(BlockParser parser) : FencedCodeBlock(parser)
{
    /// <summary>The diagram as written.</summary>
    public string Written => Lines.ToString();
}

/// <summary>Reads the two ways Azure DevOps has for a Mermaid diagram as a <see cref="DiagramBlock"/>.</summary>
public sealed class DiagramExtension : IMarkdownExtension
{
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!pipeline.BlockParsers.Contains<DiagramParser>())
        {
            pipeline.BlockParsers.Insert(0, new DiagramParser());
        }
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }
}

internal sealed partial class DiagramParser : FencedBlockParserBase<DiagramBlock>
{
    public DiagramParser()
    {
        OpeningCharacters = ['`', '~', ':'];
        InfoPrefix = FencedCodeBlockParser.DefaultInfoPrefix;
    }

    [GeneratedRegex(@"\G(?:`{3,}|~{3,}|:{3,})[ \t]*mermaid[ \t]*\r?(?:\n|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Opening();

    [GeneratedRegex(@"\n[ \t>]*:{3,}[ \t]*\r?(?=\n|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Closing();

    public override BlockState TryOpen(BlockProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);

        // Colons that are never closed are text, or the rest of the page would be the diagram.
        var line = processor.Line;
        return !processor.IsCodeIndent && Opening().IsMatch(line.Text, line.Start) && (line.CurrentChar != ':' || Closing().IsMatch(line.Text, line.Start))
            ? base.TryOpen(processor)
            : BlockState.None;
    }

    protected override DiagramBlock CreateFencedBlock(BlockProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        return new DiagramBlock(this) { IndentCount = processor.Indent };
    }

    public override BlockState TryContinue(BlockProcessor processor, Block block)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var result = base.TryContinue(processor, block);
        if (result == BlockState.Continue)
        {
            // The indentation of the opening line is not the diagram's.
            var indent = ((DiagramBlock)block).IndentCount;
            var c = processor.CurrentChar;
            for (; indent > 0 && c.IsSpace(); indent--)
            {
                c = processor.NextChar();
            }
        }

        return result;
    }
}
