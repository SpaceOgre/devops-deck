using System.Net;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// A short fixed list of inline HTML tags shown as the Markdown formatting they stand for, without rendering HTML. The
/// pipeline keeps every tag as literal text (<see cref="MarkdownPipelineBuilderExtensions.DisableHtml"/>); this extension
/// only reads these, written exactly so, with no attribute, outside code:
/// <list type="bullet">
/// <item><c>&lt;code&gt;…&lt;/code&gt;</c> and <c>&lt;kbd&gt;…&lt;/kbd&gt;</c>: inline code. What is between the tags is
/// text, as in a backtick span (no Markdown, mentions or path breaks), with entities decoded (<c>&amp;lt;T&amp;gt;</c>
/// shows <c>&lt;T&gt;</c>) and line breaks as spaces. Without its closing tag in the same paragraph the tag is text.</item>
/// <item><c>&lt;b&gt;</c> and <c>&lt;strong&gt;</c> bold, <c>&lt;i&gt;</c> and <c>&lt;em&gt;</c> italic,
/// <c>&lt;s&gt;</c>, <c>&lt;del&gt;</c> and <c>&lt;strike&gt;</c> strikethrough: paired once the paragraph is parsed,
/// within one run of inlines (so <c>&lt;b&gt;**x&lt;/b&gt;**</c> pairs nothing), properly nested. What is between them
/// is Markdown as usual.</item>
/// <item><c>&lt;br&gt;</c>, <c>&lt;br/&gt;</c> and <c>&lt;br /&gt;</c>: a line break.</item>
/// </list>
/// Tag names ignore case. A tag with any attribute (<c>&lt;b class="x"&gt;</c>), one without its pair, a mis-nested
/// pair (<c>&lt;b&gt;&lt;i&gt;x&lt;/b&gt;&lt;/i&gt;</c>) and every other tag (<c>&lt;script&gt;</c>, <c>&lt;img&gt;</c>,
/// <c>&lt;a&gt;</c>, <c>&lt;span&gt;</c>) show as the text they were written as. Nothing here loads or runs anything:
/// the tags become Markdig's own code, emphasis and line break inlines.
/// </summary>
public sealed class InlineHtmlTagsExtension : IMarkdownExtension
{
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!pipeline.InlineParsers.Contains<InlineHtmlTagParser>())
        {
            // Before the autolink parser, which also opens on '<'; this one takes only the exact tags of its list.
            var autolink = pipeline.InlineParsers.FindIndex(p => p is AutolinkInlineParser);
            pipeline.InlineParsers.Insert(autolink < 0 ? 0 : autolink, new InlineHtmlTagParser());
        }

        pipeline.DocumentProcessed -= InlineHtmlTagPairs.Process;
        pipeline.DocumentProcessed += InlineHtmlTagPairs.Process;
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }
}

/// <summary>What an emphasis tag stands for.</summary>
internal enum InlineHtmlStyle
{
    Bold,
    Italic,
    Strikethrough,
}

/// <summary>An opening or closing emphasis tag, before <see cref="InlineHtmlTagPairs"/> pairs it; text if it stays alone.</summary>
internal sealed class InlineHtmlTagInline : LeafInline
{
    public InlineHtmlStyle Style { get; init; }

    public bool IsClosing { get; init; }

    /// <summary>The tag as written (<c>&lt;B&gt;</c>), shown when it has no pair.</summary>
    public string Raw { get; init; } = string.Empty;
}

internal sealed class InlineHtmlTagParser : InlineParser
{
    public InlineHtmlTagParser() => OpeningCharacters = ['<'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var text = slice.Text;
        var start = slice.Start;
        var end = slice.End;
        if (!TryReadTag(text, start, end, out var name, out var closing, out var selfClosing, out var length))
        {
            return false;
        }

        var position = processor.GetSourcePosition(start, out var line, out var column);
        switch (name)
        {
            case "br" when !closing:
                processor.Inline = new LineBreakInline { IsHard = true, Line = line, Column = column, Span = new SourceSpan(position, position + length - 1) };
                slice.Start = start + length;
                return true;

            case "code" or "kbd" when !closing && !selfClosing:
                // The content is text up to the first closing tag of the same name: nothing inside is parsed.
                var contentStart = start + length;
                if (!TryReadCode(text, contentStart, end, name, out var content, out var after))
                {
                    return false;
                }

                processor.Inline = new CodeInline(content)
                {
                    Delimiter = '`',
                    DelimiterCount = 1,
                    Line = line,
                    Column = column,
                    Span = new SourceSpan(position, processor.GetSourcePosition(after - 1)),
                };
                slice.Start = after;
                return true;

            case not null when !selfClosing && StyleOf(name) is { } style:
                processor.Inline = new InlineHtmlTagInline
                {
                    Style = style,
                    IsClosing = closing,
                    Raw = text.Substring(start, length),
                    Line = line,
                    Column = column,
                    Span = new SourceSpan(position, position + length - 1),
                };
                slice.Start = start + length;
                return true;

            default:
                return false;
        }
    }

    private static InlineHtmlStyle? StyleOf(string name) => name switch
    {
        "b" or "strong" => InlineHtmlStyle.Bold,
        "i" or "em" => InlineHtmlStyle.Italic,
        "s" or "del" or "strike" => InlineHtmlStyle.Strikethrough,
        _ => null,
    };

    /// <summary>
    /// A tag of the list at <paramref name="start"/>: <c>&lt;name&gt;</c> or <c>&lt;/name&gt;</c> exactly, or
    /// <c>&lt;br/&gt;</c> and <c>&lt;br /&gt;</c>; no attribute, no space inside but before the <c>/</c> of a void
    /// <c>br</c>. <paramref name="name"/> comes lowercased.
    /// </summary>
    internal static bool TryReadTag(string text, int start, int end, out string? name, out bool closing, out bool selfClosing, out int length)
    {
        name = null;
        closing = false;
        selfClosing = false;
        length = 0;
        var at = start + 1;
        if (at <= end && text[at] == '/')
        {
            closing = true;
            at++;
        }

        var nameStart = at;
        while (at <= end && char.IsAsciiLetter(text[at]))
        {
            at++;
        }

        if (at == nameStart || at - nameStart > 6)
        {
            return false;
        }

        var candidate = text[nameStart..at].ToLowerInvariant();
        if (candidate is not ("code" or "kbd" or "b" or "strong" or "i" or "em" or "s" or "del" or "strike" or "br"))
        {
            return false;
        }

        if (candidate == "br" && !closing)
        {
            var slash = at;
            if (slash <= end && text[slash] == ' ')
            {
                slash++;
            }

            if (slash <= end && text[slash] == '/')
            {
                at = slash + 1;
                selfClosing = true;
            }
        }

        if (at > end || text[at] != '>')
        {
            return false;
        }

        name = candidate;
        length = at + 1 - start;
        return true;
    }

    // Code content ends at the first literal closing tag. Decode only after finding the raw pair.
    internal static bool TryReadCode(string text, int from, int end, string name, out string content, out int after)
    {
        var closing = "</" + name + ">";
        var at = text.IndexOf(closing, from, StringComparison.OrdinalIgnoreCase);
        after = at + closing.Length;
        if (at < 0 || after - 1 > end)
        {
            content = string.Empty;
            return false;
        }

        content = Content(text.AsSpan(from, at - from));
        return true;
    }

    // As a backtick span's: line breaks become spaces; then entities are decoded, as a browser shows <code>&lt;T&gt;</code>.
    private static string Content(ReadOnlySpan<char> raw) =>
        WebUtility.HtmlDecode(raw.ToString().Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' '));
}

/// <summary>Pairs the emphasis tags of each run of inlines into Markdig's emphasis; what stays unpaired becomes text.</summary>
internal static class InlineHtmlTagPairs
{
    public static void Process(MarkdownDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var containers = document.Descendants<InlineHtmlTagInline>()
            .Select(t => t.Parent)
            .OfType<ContainerInline>()
            .Distinct()
            .ToList();
        foreach (var container in containers)
        {
            Pair(container);
        }
    }

    private static void Pair(ContainerInline container)
    {
        var open = new List<InlineHtmlTagInline>();
        var alone = new List<InlineHtmlTagInline>();
        for (var inline = container.FirstChild; inline is not null;)
        {
            var next = inline.NextSibling;
            if (inline is InlineHtmlTagInline tag)
            {
                if (!tag.IsClosing)
                {
                    open.Add(tag);
                }
                else if (open.Count > 0 && open[^1].Style == tag.Style)
                {
                    Wrap(open[^1], tag);
                    open.RemoveAt(open.Count - 1);
                }
                else
                {
                    // A closing tag without its opener, or one that would close across another open tag
                    // (<b><i>x</b></i>): it and the tags it would cross stay text.
                    var opener = open.FindLastIndex(o => o.Style == tag.Style);
                    if (opener >= 0)
                    {
                        alone.AddRange(open.Skip(opener));
                        open.RemoveRange(opener, open.Count - opener);
                    }

                    alone.Add(tag);
                }
            }

            inline = next;
        }

        alone.AddRange(open);
        foreach (var tag in alone)
        {
            tag.ReplaceBy(new LiteralInline(tag.Raw) { Span = tag.Span, Line = tag.Line, Column = tag.Column });
        }
    }

    // Everything between the two tags goes into one emphasis inline, which takes the opening tag's place.
    private static void Wrap(InlineHtmlTagInline opening, InlineHtmlTagInline closing)
    {
        var emphasis = new EmphasisInline
        {
            DelimiterChar = opening.Style == InlineHtmlStyle.Strikethrough ? '~' : '*',
            DelimiterCount = opening.Style == InlineHtmlStyle.Italic ? 1 : 2,
            Line = opening.Line,
            Column = opening.Column,
            Span = new SourceSpan(opening.Span.Start, closing.Span.End),
        };
        for (var inline = opening.NextSibling; inline is not null && inline != closing;)
        {
            var next = inline.NextSibling;
            inline.Remove();
            emphasis.AppendChild(inline);
            inline = next;
        }

        opening.ReplaceBy(emphasis);
        closing.Remove();
    }
}
