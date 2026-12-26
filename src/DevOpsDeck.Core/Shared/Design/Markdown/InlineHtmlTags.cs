using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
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
/// only reads these, outside code:
/// <list type="bullet">
/// <item><c>&lt;code&gt;…&lt;/code&gt;</c> and <c>&lt;kbd&gt;…&lt;/kbd&gt;</c>: inline code. What is between the tags is
/// text, as in a backtick span (no Markdown, mentions or path breaks), with entities decoded (<c>&amp;lt;T&amp;gt;</c>
/// shows <c>&lt;T&gt;</c>) and line breaks as spaces. Without its closing tag in the same paragraph the tag is text.</item>
/// <item><c>&lt;b&gt;</c> and <c>&lt;strong&gt;</c> bold, <c>&lt;i&gt;</c> and <c>&lt;em&gt;</c> italic,
/// <c>&lt;s&gt;</c>, <c>&lt;del&gt;</c> and <c>&lt;strike&gt;</c> strikethrough: paired once the paragraph is parsed,
/// within one run of inlines (so <c>&lt;b&gt;**x&lt;/b&gt;**</c> pairs nothing), properly nested. What is between them
/// is Markdown as usual.</item>
/// <item><c>&lt;br&gt;</c>, <c>&lt;br/&gt;</c> and <c>&lt;br /&gt;</c>: a line break, made once the tables are
/// (a pipe table takes every line break as the end of a row).</item>
/// <item><c>&lt;p&gt;…&lt;/p&gt;</c>: a paragraph, on lines of its own: an empty line between it and the text beside it,
/// in a table cell a line break. <c>align</c> (left, center, right, justify) is ignored.</item>
/// <item><c>&lt;span style="…"&gt;…&lt;/span&gt;</c>: of the style only <c>color</c> is read, and only a plain colour
/// (<see cref="CssColour"/>); the rest of the style is ignored. A span whose style has no colour shows its words, unless
/// the style holds <c>url(</c>, <c>var(</c> or <c>expression</c>.</item>
/// </list>
/// Tag names ignore case. Pairs are as for the emphasis tags; the only attributes honoured are the two above, and a
/// span's colour is the only one that changes what is seen. A tag with any other attribute, one without its pair, a
/// mis-nested pair (<c>&lt;b&gt;&lt;i&gt;x&lt;/b&gt;&lt;/i&gt;</c>), a span without a style and every other tag
/// (<c>&lt;script&gt;</c>, <c>&lt;img&gt;</c>, <c>&lt;a&gt;</c>) show as the text they were written as. Nothing here
/// loads or runs anything, and no link comes from a tag.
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

/// <summary>What a paired tag stands for.</summary>
internal enum InlineHtmlStyle
{
    Bold,
    Italic,
    Strikethrough,
    Span,
    Paragraph,
}

/// <summary>An opening or closing tag, before <see cref="InlineHtmlTagPairs"/> pairs it; text if it stays alone.</summary>
internal sealed class InlineHtmlTagInline : LeafInline
{
    public InlineHtmlStyle Style { get; init; }

    public bool IsClosing { get; init; }

    /// <summary>
    /// An opening tag with something in it that is not read (another attribute, a colour that is not plain): it still takes
    /// its closing tag, so that an outer one is not closed by it, and both stay text.
    /// </summary>
    public bool IsRefused { get; init; }

    /// <summary>A span's colour; null when its style names none.</summary>
    public HexColour? Colour { get; init; }

    /// <summary>The tag as written (<c>&lt;B&gt;</c>), shown when it has no pair.</summary>
    public string Raw { get; init; } = string.Empty;
}

/// <summary><c>&lt;br&gt;</c> until the tables are made; then a <see cref="LineBreakInline"/>.</summary>
internal sealed class InlineHtmlBreakInline : LeafInline;

/// <summary>Where a paired <c>&lt;p&gt;</c> or <c>&lt;/p&gt;</c> was, until the line breaks around it are written.</summary>
internal sealed class ParagraphEdgeInline : LeafInline;

/// <summary>The words of a <c>&lt;span style="color:…"&gt;</c>, in its colour.</summary>
public sealed class ColourSpanInline : ContainerInline
{
    /// <summary>The colour as written; what is drawn is one that can be read on the theme's surfaces.</summary>
    public required HexColour Colour { get; init; }
}

internal sealed partial class InlineHtmlTagParser : InlineParser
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
            return TryReadAttributed(processor, ref slice);
        }

        var position = processor.GetSourcePosition(start, out var line, out var column);
        switch (name)
        {
            case "br" when !closing:
                processor.Inline = new InlineHtmlBreakInline { Line = line, Column = column, Span = new SourceSpan(position, position + length - 1) };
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
                    // A span without a style has nothing to say.
                    IsRefused = !closing && style == InlineHtmlStyle.Span,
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
        "span" => InlineHtmlStyle.Span,
        "p" => InlineHtmlStyle.Paragraph,
        // Any other name is not a tag of the list.
        _ => null,
    };

    // A longer tag is text: nothing that is read needs more.
    private const int MaxTagLength = 200;

    /// <summary>An opening <c>span</c> or <c>p</c> with attributes: read or refused, but always a tag, so it takes its closing one.</summary>
    private static bool TryReadAttributed(InlineProcessor processor, ref StringSlice slice)
    {
        var start = slice.Start;
        var found = AttributedTag().Match(slice.Text, start, Math.Min(MaxTagLength, slice.End - start + 1));
        if (!found.Success)
        {
            return false;
        }

        var style = StyleOf(found.Groups["name"].Value.ToLowerInvariant())!.Value;
        var (refused, colour) = Read(style, found.Groups["attributes"].Value);
        var position = processor.GetSourcePosition(start, out var line, out var column);
        processor.Inline = new InlineHtmlTagInline
        {
            Style = style,
            IsRefused = refused,
            Colour = colour,
            Raw = found.Value,
            Line = line,
            Column = column,
            Span = new SourceSpan(position, position + found.Length - 1),
        };
        slice.Start = start + found.Length;
        return true;
    }

    private static (bool Refused, HexColour? Colour) Read(InlineHtmlStyle style, string attributes)
    {
        if (style == InlineHtmlStyle.Paragraph)
        {
            return (!AlignAlone().IsMatch(attributes), null);
        }

        if (StyleAlone().Match(attributes) is not { Success: true } found)
        {
            return (true, null);
        }

        var declarations = found.Groups["double"].Success ? found.Groups["double"].Value : found.Groups["single"].Value;
        string? colour = null;
        foreach (var declaration in declarations.Split(';'))
        {
            var colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0 && declaration.AsSpan(0, colon).Trim().Equals("color", StringComparison.OrdinalIgnoreCase))
            {
                colour = declaration[(colon + 1)..];
            }
        }

        if (colour is null)
        {
            return (Unsafe().IsMatch(declarations), null);
        }

        var parsed = CssColour.Parse(colour);
        return (parsed is null, parsed);
    }

    // <span …> or <p …>, on one line, with no '<', '>' or '|' inside (a '|' is a table's) and not self-closing.
    [GeneratedRegex(
        """\G<(?<name>span|p)(?<attributes>[ \t]+(?:[^<>|\r\n"'/]|/(?!>)|"[^<>|\r\n"]*"|'[^<>|\r\n']*')*)>""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AttributedTag();

    [GeneratedRegex("""\A[ \t]+style[ \t]*=[ \t]*(?:"(?<double>[^"]*)"|'(?<single>[^']*)')[ \t]*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StyleAlone();

    [GeneratedRegex("""\A(?:[ \t]+align[ \t]*=[ \t]*(?:"(?:left|center|right|justify)"|'(?:left|center|right|justify)'|(?:left|center|right|justify)))?[ \t]*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AlignAlone();

    [GeneratedRegex(@"url\(|var\(|expression", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Unsafe();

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
        if (candidate is not ("code" or "kbd" or "b" or "strong" or "i" or "em" or "s" or "del" or "strike" or "br" or "span" or "p"))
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

/// <summary>
/// Once the tables are made: pairs the tags of each run of inlines (what stays unpaired becomes text), makes the line
/// breaks of <c>br</c> and writes the breaks around each <c>p</c>.
/// </summary>
internal static class InlineHtmlTagPairs
{
    /// <summary>On a table cell: how many characters of tags it holds that are not seen, for its column's width.</summary>
    public static readonly object HiddenLength = new();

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

        foreach (var br in document.Descendants<InlineHtmlBreakInline>().ToList())
        {
            br.ReplaceBy(Break(br));
        }

        var paragraphs = document.Descendants<ParagraphEdgeInline>().Select(BlockOf).OfType<LeafBlock>().Distinct().ToList();
        foreach (var block in paragraphs)
        {
            Paragraphs(block);
        }
    }

    private static LineBreakInline Break(Inline at) => new() { IsHard = true, Line = at.Line, Column = at.Column, Span = at.Span };

    private static LeafBlock? BlockOf(Inline inline)
    {
        var root = inline.Parent;
        while (root?.Parent is { } parent)
        {
            root = parent;
        }

        return root?.ParentBlock;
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
                    if (open[^1].IsRefused)
                    {
                        alone.Add(open[^1]);
                        alone.Add(tag);
                    }
                    else
                    {
                        Wrap(container, open[^1], tag);
                    }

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

    private static void Wrap(ContainerInline container, InlineHtmlTagInline opening, InlineHtmlTagInline closing)
    {
        switch (opening.Style)
        {
            case InlineHtmlStyle.Paragraph:
                Hide(container, opening, closing);
                opening.ReplaceBy(new ParagraphEdgeInline { Span = opening.Span, Line = opening.Line, Column = opening.Column });
                closing.ReplaceBy(new ParagraphEdgeInline { Span = closing.Span, Line = closing.Line, Column = closing.Column });
                break;

            case InlineHtmlStyle.Span when opening.Colour is null:
                Hide(container, opening, closing);
                opening.Remove();
                closing.Remove();
                break;

            case InlineHtmlStyle.Span:
                Hide(container, opening, closing);
                Enclose(new ColourSpanInline { Colour = opening.Colour!.Value }, opening, closing);
                break;

            case InlineHtmlStyle.Bold or InlineHtmlStyle.Italic or InlineHtmlStyle.Strikethrough:
                Enclose(
                    new EmphasisInline
                    {
                        DelimiterChar = opening.Style == InlineHtmlStyle.Strikethrough ? '~' : '*',
                        DelimiterCount = opening.Style == InlineHtmlStyle.Italic ? 1 : 2,
                    },
                    opening,
                    closing);
                break;

            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    // A tag's characters are not seen, so a table's column is not made wide for them.
    private static void Hide(ContainerInline container, InlineHtmlTagInline opening, InlineHtmlTagInline closing)
    {
        if (BlockOf(container.FirstChild!)?.Parent is TableCell cell)
        {
            cell.SetData(HiddenLength, (cell.GetData(HiddenLength) as int? ?? 0) + opening.Raw.Length + closing.Raw.Length);
        }
    }

    // Everything between the two tags goes into one inline, which takes the opening tag's place.
    private static void Enclose(ContainerInline into, InlineHtmlTagInline opening, InlineHtmlTagInline closing)
    {
        into.Line = opening.Line;
        into.Column = opening.Column;
        into.Span = new SourceSpan(opening.Span.Start, closing.Span.End);
        for (var inline = opening.NextSibling; inline is not null && inline != closing;)
        {
            var next = inline.NextSibling;
            inline.Remove();
            into.AppendChild(inline);
            inline = next;
        }

        opening.ReplaceBy(into);
        closing.Remove();
    }

    // The edges of paragraphs, with the line breaks and spaces beside them, become one gap: none at the text's start or
    // end, an empty line between two texts, a single break in a table cell.
    private static void Paragraphs(LeafBlock block)
    {
        var leaves = block.Inline!.Descendants<LeafInline>().ToList();
        var breaks = block.Parent is TableCell ? 1 : 2;
        var seen = false;
        for (var i = 0; i < leaves.Count;)
        {
            if (!IsGap(leaves[i]))
            {
                seen = true;
                i++;
                continue;
            }

            var after = i;
            while (after < leaves.Count && IsGap(leaves[after]))
            {
                after++;
            }

            var gap = leaves.GetRange(i, after - i);
            if (gap.Find(l => l is ParagraphEdgeInline) is { } edge)
            {
                if (seen && after < leaves.Count)
                {
                    // Never InsertBefore: Markdig then forgets what stands before the new one.
                    Inline last = edge;
                    for (var n = 0; n < breaks; n++)
                    {
                        var made = Break(edge);
                        last.InsertAfter(made);
                        last = made;
                    }
                }

                foreach (var leaf in gap)
                {
                    leaf.Remove();
                }
            }

            i = after;
        }

        static bool IsGap(LeafInline leaf) => leaf switch
        {
            ParagraphEdgeInline or LineBreakInline => true,
            LiteralInline literal => literal.Content.ToString().AsSpan().IndexOfAnyExcept(" \t") < 0,
            // Anything else is something to read.
            _ => false,
        };
    }
}
