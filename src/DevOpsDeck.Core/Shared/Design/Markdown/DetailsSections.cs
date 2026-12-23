using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// A <c>&lt;details&gt;</c> section: a summary row that opens to show the Markdown inside it (tables, lists, code, other
/// sections), rendered by the same rules. Made by <see cref="DetailsExtension"/> from a matched pair of tag lines.
/// </summary>
public sealed class DetailsSection : ContainerBlock
{
    /// <summary>The label shown when a section has no <c>&lt;summary&gt;</c>, as a browser (and so Azure DevOps) shows it.</summary>
    public const string DefaultSummary = "Details";

    public DetailsSection()
        : base(null)
    {
    }

    /// <summary>The summary's visible text, also used for copying and accessibility.</summary>
    public string Summary => Label is { Inline: { } inlines }
        ? string.Concat(inlines.Select(inline => inline is CodeInline code ? code.Content : ((DetailsSummaryText)inline).Text))
        : DefaultSummary;

    internal DetailsSummaryBlock? Label { get; set; }

    /// <summary>The <c>open</c> attribute: shown opened at first.</summary>
    public bool StartsOpen { get; init; }
}

// Keep the summary's code in the syntax tree so both Markdown preprocessors leave its contents alone.
internal sealed class DetailsSummaryBlock() : LeafBlock(null);

internal sealed class DetailsSummaryText(string text) : LeafInline
{
    public string Text { get; } = text;
}

/// <summary>
/// <c>&lt;details&gt;</c> and <c>&lt;summary&gt;</c> without rendering HTML. The pipeline keeps every tag as literal text
/// (<see cref="MarkdownPipelineBuilderExtensions.DisableHtml"/>); this extension only recognises a line that holds
/// nothing but these tags (<c>&lt;details&gt;</c>, <c>&lt;details open&gt;</c>, <c>&lt;summary&gt;…&lt;/summary&gt;</c>,
/// <c>&lt;/details&gt;</c>, with spaces between), outside code, and pairs them once the document is parsed:
/// <list type="bullet">
/// <item>An opening line and a closing line in the same container become a <see cref="DetailsSection"/> holding the
/// blocks between them; a summary right after the opening tag is its label, else <see cref="DetailsSection.DefaultSummary"/>.
/// Sections nest.</item>
/// <item>A tag without its pair (an unclosed section, a stray <c>&lt;/details&gt;</c> or <c>&lt;summary&gt;</c>) shows as
/// the text it was written as, as every other tag does.</item>
/// <item>A summary shows literal text with entities decoded. Exact code tag pairs mark inline code.</item>
/// </list>
/// A tag line can interrupt a paragraph (as an HTML block of this kind does in CommonMark), so <c>&lt;/details&gt;</c>
/// right after a table row closes the section instead of becoming a row. Nothing here loads or runs anything.
/// </summary>
public sealed class DetailsExtension : IMarkdownExtension
{
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!pipeline.BlockParsers.Contains<DetailsTagParser>())
        {
            pipeline.BlockParsers.Insert(0, new DetailsTagParser());
        }

        pipeline.DocumentProcessed -= DetailsGrouper.Process;
        pipeline.DocumentProcessed += DetailsGrouper.Process;
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }
}

internal enum DetailsTagKind
{
    Open,
    Close,
    Summary,
}

internal readonly record struct DetailsTag(
    DetailsTagKind Kind, string Raw, bool IsOpen = false, string? Summary = null, int SummaryStart = 0);

/// <summary>One line of details tags, before <see cref="DetailsGrouper"/> pairs them.</summary>
internal sealed class DetailsTagBlock(BlockParser parser) : LeafBlock(parser)
{
    public IReadOnlyList<DetailsTag> Tags { get; init; } = [];
}

internal sealed partial class DetailsTagParser : BlockParser
{
    public DetailsTagParser() => OpeningCharacters = ['<'];

    // One tag at the current position, after optional spaces.
    [GeneratedRegex(@"\G[ \t]*(?:<details(?<attributes>[ \t][^<>]*)?>|</details[ \t]*>|<summary[ \t]*>(?<summary>.*?)</summary[ \t]*>)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    // The open attribute among the details tag's attributes: open, open="", open="open".
    [GeneratedRegex(@"(?:^|[ \t])open(?:[ \t]*=[ \t]*(?:""[^""]*""|'[^']*'|[^ \t]+))?(?=[ \t]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenAttribute();

    public override BlockState TryOpen(BlockProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        if (processor.IsCodeIndent)
        {
            return BlockState.None;
        }

        var line = processor.Line;
        var tags = Read(line.ToString(), line.Start);
        if (tags is null)
        {
            return BlockState.None;
        }

        processor.NewBlocks.Push(new DetailsTagBlock(this)
        {
            Tags = tags,
            Column = processor.Column,
            Line = processor.LineIndex,
            Span = new SourceSpan(processor.Start, line.End),
        });
        return BlockState.BreakDiscard;
    }

    /// <summary>The tags of a line that holds only details tags and spaces, or null.</summary>
    internal static List<DetailsTag>? Read(string line, int lineStart)
    {
        var tags = new List<DetailsTag>();
        var at = 0;
        Match match;
        while ((match = Tag().Match(line, at)).Success && match.Length > 0)
        {
            at = match.Index + match.Length;
            var raw = match.Value.Trim();
            var summary = match.Groups["summary"];
            if (summary.Success)
            {
                var leadingTrimmed = summary.ValueSpan.TrimStart();
                var start = lineStart + summary.Index + summary.Length - leadingTrimmed.Length;
                tags.Add(new DetailsTag(DetailsTagKind.Summary, raw, Summary: leadingTrimmed.TrimEnd().ToString(), SummaryStart: start));
            }
            else if (raw[1] == '/')
            {
                tags.Add(new DetailsTag(DetailsTagKind.Close, raw));
            }
            else
            {
                tags.Add(new DetailsTag(DetailsTagKind.Open, raw, IsOpen: OpenAttribute().IsMatch(match.Groups["attributes"].Value)));
            }
        }

        return tags.Count > 0 && line.AsSpan(at).IsWhiteSpace() ? tags : null;
    }
}

/// <summary>Pairs the tag lines of each container into <see cref="DetailsSection"/>s; what stays unpaired becomes text.</summary>
internal static class DetailsGrouper
{
    public static void Process(MarkdownDocument document) => Process((ContainerBlock)document);

    private static void Process(ContainerBlock container)
    {
        Group(container);
        foreach (var child in container.OfType<ContainerBlock>().ToList())
        {
            Process(child);
        }
    }

    private static void Group(ContainerBlock container)
    {
        if (!container.OfType<DetailsTagBlock>().Any())
        {
            return;
        }

        var blocks = container.ToList();

        // Every tag of the container in order, and which open and close tags pair up (innermost first).
        var tags = new List<(int Block, DetailsTag Tag)>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is DetailsTagBlock tagBlock)
            {
                tags.AddRange(tagBlock.Tags.Select(t => (i, t)));
            }
        }

        var paired = new bool[tags.Count];
        var open = new Stack<int>();
        for (var t = 0; t < tags.Count; t++)
        {
            if (tags[t].Tag.Kind == DetailsTagKind.Open)
            {
                open.Push(t);
            }
            else if (tags[t].Tag.Kind == DetailsTagKind.Close && open.TryPop(out var opener))
            {
                paired[opener] = true;
                paired[t] = true;
            }
        }

        // A summary right after a paired opening tag is that section's label.
        for (var t = 1; t < tags.Count; t++)
        {
            if (tags[t].Tag.Kind == DetailsTagKind.Summary && tags[t - 1].Tag.Kind == DetailsTagKind.Open && paired[t - 1])
            {
                paired[t] = true;
            }
        }

        container.Clear();
        var targets = new Stack<ContainerBlock>();
        targets.Push(container);
        var next = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not DetailsTagBlock tagBlock)
            {
                targets.Peek().Add(blocks[i]);
                continue;
            }

            var text = new StringBuilder();
            for (; next < tags.Count && tags[next].Block == i; next++)
            {
                var tag = tags[next].Tag;
                if (!paired[next])
                {
                    text.Append(text.Length > 0 ? " " : string.Empty).Append(tag.Raw);
                    continue;
                }

                AddText(targets.Peek(), tagBlock, text);
                switch (tag.Kind)
                {
                    case DetailsTagKind.Open:
                        var section = new DetailsSection
                        {
                            StartsOpen = tag.IsOpen,
                            Line = tagBlock.Line,
                            Column = tagBlock.Column,
                            Span = tagBlock.Span,
                        };
                        targets.Peek().Add(section);
                        targets.Push(section);
                        break;
                    case DetailsTagKind.Close:
                        var closed = targets.Pop();
                        closed.Span = new SourceSpan(closed.Span.Start, tagBlock.Span.End);
                        break;
                    case DetailsTagKind.Summary when targets.Peek() is DetailsSection current:
                        current.Label = ReadSummary(tag.Summary!, tag.SummaryStart);
                        if (current.Label is { } label)
                        {
                            current.Add(label);
                        }

                        break;
                }
            }

            AddText(targets.Peek(), tagBlock, text);
        }
    }

    private static DetailsSummaryBlock? ReadSummary(string raw, int sourceStart)
    {
        const string opening = "<code>";
        var inlines = new ContainerInline();
        var start = 0;
        for (var at = raw.IndexOf(opening, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = raw.IndexOf(opening, at + opening.Length, StringComparison.OrdinalIgnoreCase))
        {
            var before = at - 1;
            while (before >= start && raw[before] == '\\')
            {
                before--;
            }

            if ((at - before - 1) % 2 != 0)
            {
                continue;
            }

            if (!InlineHtmlTagParser.TryReadCode(raw, at + opening.Length, raw.Length - 1, "code", out var code, out var after))
            {
                break;
            }

            if (at > start)
            {
                inlines.AppendChild(new DetailsSummaryText(WebUtility.HtmlDecode(raw[start..at])));
            }

            inlines.AppendChild(new CodeInline(code) { Span = new SourceSpan(sourceStart + at, sourceStart + after - 1) });
            start = after;
            at = after - opening.Length;
        }

        var remaining = WebUtility.HtmlDecode(raw[start..]);
        if (inlines.FirstChild is null && string.IsNullOrWhiteSpace(remaining))
        {
            return null;
        }

        if (remaining.Length > 0)
        {
            inlines.AppendChild(new DetailsSummaryText(remaining));
        }

        return new DetailsSummaryBlock { Inline = inlines, Span = new SourceSpan(sourceStart, sourceStart + raw.Length - 1) };
    }

    // Tags without their pair show as written: one paragraph of literal text in place of the line.
    private static void AddText(ContainerBlock target, DetailsTagBlock line, StringBuilder text)
    {
        if (text.Length == 0)
        {
            return;
        }

        var inline = new ContainerInline();
        inline.AppendChild(new LiteralInline(text.ToString()) { Span = line.Span });
        target.Add(new ParagraphBlock { Inline = inline, Line = line.Line, Column = line.Column, Span = line.Span });
        text.Clear();
    }
}
