using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Features.WorkItems;

internal enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    Bullets,
    Numbers,
    Quote,
    Code,
    Rule,
    Table,

    /// <summary>Something the conversion never writes: it equals nothing.</summary>
    Other,
}

/// <summary>A run of a text with one look.</summary>
/// <param name="Text">Its words; an image's description.</param>
/// <param name="IsCode">Whether it is code.</param>
/// <param name="Link">Where it leads.</param>
/// <param name="Image">The address of the image it is.</param>
internal sealed record TextRun(string Text, bool IsBold = false, bool IsItalic = false, bool IsStruck = false, bool IsCode = false, string? Link = null, string? Image = null)
{
    /// <summary>The end of a line inside a paragraph.</summary>
    public static TextRun Break { get; } = new("\n");

    public bool IsBreak => ReferenceEquals(this, Break);
}

/// <summary>One block of a text, whichever format it was read from: what a conversion writes, and what its result is compared by.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Number">A heading's level, or a numbered list's first number.</param>
internal sealed record MarkdownBlock(MarkdownBlockKind Kind, int Number = 0)
{
    /// <summary>A paragraph's or heading's text.</summary>
    public IReadOnlyList<TextRun> Runs { get; init; } = [];

    /// <summary>A list's items, a table's rows (each a paragraph per cell), or a quote's one part.</summary>
    public IReadOnlyList<IReadOnlyList<MarkdownBlock>> Parts { get; init; } = [];

    /// <summary>A code block's text.</summary>
    public string Code { get; init; } = string.Empty;
}

/// <summary>Blocks written as Markdown, and read from it with the parser <c>MarkdownView</c> uses.</summary>
internal static partial class MarkdownBlocks
{
    // ---- Comparing ----

    /// <summary>
    /// The blocks as one text that is equal when they read the same: the words, their look, links, images and structure. How
    /// many ordinary spaces part two words, and the look of any space, do not count.
    /// </summary>
    public static string Shape(IEnumerable<MarkdownBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var shape = new StringBuilder();
        foreach (var block in blocks)
        {
            shape.Append(block.Kind).Append(block.Number.ToString(CultureInfo.InvariantCulture)).Append('(');
            AppendRuns(shape, block.Runs);
            shape.Append(block.Code);
            foreach (var part in block.Parts)
            {
                shape.Append('[').Append(Shape(part)).Append(']');
            }

            shape.Append(")\n");
        }

        return shape.ToString();
    }

    private static void AppendRuns(StringBuilder shape, IReadOnlyList<TextRun> runs)
    {
        var look = string.Empty;
        var space = false;
        var atStart = true;
        foreach (var run in runs)
        {
            if (run.IsBreak)
            {
                shape.Append('\n');
                (space, atStart) = (false, true);
                continue;
            }

            var own = $"{{{(run.IsBold ? "b" : "")}{(run.IsItalic ? "i" : "")}{(run.IsStruck ? "s" : "")}{(run.IsCode ? "c" : "")} {run.Link} {run.Image}}}";
            if (run.Image is not null)
            {
                shape.Append(space && !atStart ? " " : string.Empty).Append(own);
                (look, space, atStart) = (own, false, false);
            }

            foreach (var c in PathBreaksExtension.Strip(run.Text))
            {
                if (HtmlTree.IsSpace(c))
                {
                    space = true;
                    continue;
                }

                // A space that does not break, or of another width, was written on purpose: it counts, only its look does not.
                shape.Append(space && !atStart ? " " : string.Empty);
                if (look != own && !char.IsWhiteSpace(c))
                {
                    shape.Append(own);
                    look = own;
                }

                shape.Append(c);
                (space, atStart) = (false, false);
            }
        }
    }

    // ---- Reading Markdown ----

    /// <summary>The blocks of <paramref name="markdown"/> as the app shows it.</summary>
    public static IReadOnlyList<MarkdownBlock> Read(string markdown) => ReadBlocks(Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline));

    private static IReadOnlyList<MarkdownBlock> ReadBlocks(ContainerBlock container) => [.. container.Select(ReadBlock)];

    private static MarkdownBlock ReadBlock(Block block) => block switch
    {
        HeadingBlock heading => new(MarkdownBlockKind.Heading, heading.Level) { Runs = ReadRuns(heading) },
        ParagraphBlock paragraph => new(MarkdownBlockKind.Paragraph) { Runs = ReadRuns(paragraph) },
        ListBlock list => new(list.IsOrdered ? MarkdownBlockKind.Numbers : MarkdownBlockKind.Bullets, list.IsOrdered ? FirstNumber(list) : 0)
        {
            Parts = [.. list.OfType<ListItemBlock>().Select(ReadBlocks)],
        },
        QuoteBlock quote => new(MarkdownBlockKind.Quote) { Parts = [ReadBlocks(quote)] },
        FencedCodeBlock { Info: null or "" } code => new(MarkdownBlockKind.Code) { Code = code.Lines.ToString() },
        ThematicBreakBlock => new(MarkdownBlockKind.Rule),
        Table table => new(MarkdownBlockKind.Table) { Parts = [.. table.OfType<TableRow>().Select(row => (IReadOnlyList<MarkdownBlock>)[.. row.OfType<TableCell>().Select(ReadCell)])] },
        // Markdig's blocks, and the shapes a cell can have, are not ours to name.
        _ => new(MarkdownBlockKind.Other),
    };

    private static int FirstNumber(ListBlock list) => int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 1;

    private static MarkdownBlock ReadCell(TableCell cell) => ReadBlocks(cell) switch
    {
        [] => new(MarkdownBlockKind.Paragraph),
        [{ Kind: MarkdownBlockKind.Paragraph } only] => only,
        // Markdig's blocks, and the shapes a cell can have, are not ours to name.
        _ => new(MarkdownBlockKind.Other),
    };

    private static List<TextRun> ReadRuns(LeafBlock block)
    {
        List<TextRun> runs = [];
        ReadInlines(block.Inline, new TextRun(string.Empty), runs);
        return runs;
    }

    private static void ReadInlines(ContainerInline? container, TextRun look, List<TextRun> runs)
    {
        foreach (var inline in container ?? Enumerable.Empty<Inline>())
        {
            switch (inline)
            {
                case LineBreakInline:
                    runs.Add(TextRun.Break);
                    break;
                case EmojiTextInline emoji:
                    runs.Add(look with { Text = emoji.Text });
                    break;
                case Markdig.Extensions.Emoji.EmojiInline:
                    // Its characters were a name: not what was written.
                    runs.Add(look with { Text = "\uFFFD" });
                    break;
                case LiteralInline literal:
                    runs.Add(look with { Text = literal.Content.ToString() });
                    break;
                case CodeInline code:
                    runs.Add(look with { Text = code.Content, IsCode = true });
                    break;
                case EmphasisInline { DelimiterChar: '*' or '_', DelimiterCount: 1 } italic:
                    ReadInlines(italic, look with { IsItalic = true }, runs);
                    break;
                case EmphasisInline { DelimiterChar: '*' or '_', DelimiterCount: 2 } bold:
                    ReadInlines(bold, look with { IsBold = true }, runs);
                    break;
                case EmphasisInline { DelimiterChar: '~', DelimiterCount: 2 } struck:
                    ReadInlines(struck, look with { IsStruck = true }, runs);
                    break;
                case LinkInline { IsImage: true } image:
                    List<TextRun> words = [];
                    ReadInlines(image, new TextRun(string.Empty), words);
                    runs.Add(look with { Text = string.Concat(words.Select(w => w.Text)), Image = image.Url });
                    break;
                case LinkInline { IsAutoLink: false } link:
                    ReadInlines(link, look with { Link = link.Url }, runs);
                    break;
                default:
                    // A mention, a check box, an address made a link: the words were not that.
                    runs.Add(look with { Text = "\uFFFD" });
                    break;
            }
        }
    }

    // ---- Writing Markdown ----

    /// <summary>The blocks as Markdown for a person to go on with: only what would read as something else is escaped.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <param name="italic">What italic text is written with: <c>_</c>, or <c>*</c>, which also works inside a word.</param>
    public static string Write(IReadOnlyList<MarkdownBlock> blocks, char italic)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        return WriteBlocks(blocks, italic, "\n\n");
    }

    private static string WriteBlocks(IReadOnlyList<MarkdownBlock> blocks, char italic, string between)
    {
        var written = new StringBuilder();
        var isOther = false;
        for (var i = 0; i < blocks.Count; i++)
        {
            // Two lists after each other are one, unless their marks differ.
            isOther = i > 0 && blocks[i].Kind == blocks[i - 1].Kind && !isOther;
            written.Append(i == 0 ? string.Empty : between).Append(WriteBlock(blocks[i], italic, isOther));
        }

        return written.ToString();
    }

    private static string WriteBlock(MarkdownBlock block, char italic, bool isOther) => block.Kind switch
    {
        MarkdownBlockKind.Paragraph => string.Join("  \n", Lines(block.Runs).Select(l => AtLineStart(WriteRuns(l, italic).Trim(' ')))),
        MarkdownBlockKind.Heading => $"{new string('#', block.Number)} {WriteRuns(block.Runs, italic).Trim(' ')}",
        MarkdownBlockKind.Bullets => string.Join('\n', block.Parts.Select(p => Item(p, isOther ? "*" : "-", italic))),
        MarkdownBlockKind.Numbers => string.Join('\n', block.Parts.Select((p, i) =>
            Item(p, (block.Number + i).ToString(CultureInfo.InvariantCulture) + (isOther ? ")" : "."), italic))),
        MarkdownBlockKind.Quote => string.Join('\n', WriteBlocks(block.Parts[0], italic, "\n\n").Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l)),
        MarkdownBlockKind.Code => Fenced(block.Code),
        // Not three hyphens: at the top of a text they would start front matter.
        MarkdownBlockKind.Rule => "***",
        MarkdownBlockKind.Table => string.Join('\n', block.Parts.SelectMany((row, i) => i == 0 ? [Row(row, italic), "|" + string.Concat(row.Select(_ => " --- |"))] : new[] { Row(row, italic) })),
        _ => throw new InvalidOperationException($"{block.Kind} is never written."),
    };

    // A row is one line, so a break in a cell is written as the tag that makes one.
    private static string Row(IReadOnlyList<MarkdownBlock> cells, char italic) =>
        "|" + string.Concat(cells.Select(c => $" {string.Join("<br>", Lines(c.Runs).Select(l => WriteRuns(l, italic).Trim(' ')))} |"));

    private static string Item(IReadOnlyList<MarkdownBlock> blocks, string mark, char italic)
    {
        // Text and the lists under it stay together; anything else stands apart.
        var isTight = blocks.Skip(1).All(b => b is { Kind: MarkdownBlockKind.Bullets or MarkdownBlockKind.Numbers, Number: 0 or 1 } && b.Parts[0].Count > 0);
        var lines = WriteBlocks(blocks, italic, isTight ? "\n" : "\n\n").Split('\n');
        var indent = new string(' ', mark.Length + 1);
        return $"{mark} {string.Join('\n', lines.Select((l, i) => i == 0 || l.Length == 0 ? l : indent + l))}".TrimEnd(' ');
    }

    private static string Fenced(string code)
    {
        var fence = new string('`', Math.Max(3, LongestTicks(code) + 1));
        return $"{fence}\n{code}\n{fence}";
    }

    private static int LongestTicks(string text) => Ticks().Matches(text).Select(m => m.Length).DefaultIfEmpty().Max();

    private static List<List<TextRun>> Lines(IReadOnlyList<TextRun> runs)
    {
        List<List<TextRun>> lines = [[]];
        foreach (var run in runs)
        {
            if (run.IsBreak)
            {
                lines.Add([]);
            }
            else
            {
                lines[^1].Add(run);
            }
        }

        return lines;
    }

    private static string WriteRuns(IReadOnlyList<TextRun> runs, char italic)
    {
        var written = new StringBuilder();
        for (var i = 0; i < runs.Count;)
        {
            // The look that lasts longest goes outside, so marks nest.
            var (length, open, close, without) = new (int, string, string, Func<TextRun, TextRun>)[]
            {
                (Same(runs, i, r => r.Link), "[", $"]({Address(runs[i].Link)})", r => r with { Link = null }),
                (Same(runs, i, r => r.IsBold ? "b" : null), "**", "**", r => r with { IsBold = false }),
                (Same(runs, i, r => r.IsItalic ? "i" : null), italic.ToString(), italic.ToString(), r => r with { IsItalic = false }),
                (Same(runs, i, r => r.IsStruck ? "s" : null), "~~", "~~", r => r with { IsStruck = false }),
            }.MaxBy(l => l.Item1);
            if (length == 0)
            {
                written.Append(Leaf(runs[i++]));
                continue;
            }

            // Marks stand against a word, so the spaces go outside them.
            var inner = WriteRuns([.. runs.Skip(i).Take(length).Select(without)], italic);
            var words = inner.Trim();
            var start = words.Length == 0 ? inner.Length : inner.IndexOf(words, StringComparison.Ordinal);
            written.Append(inner, 0, start);
            if (words.Length > 0)
            {
                written.Append(open).Append(words).Append(close).Append(inner, start + words.Length, inner.Length - start - words.Length);
            }

            i += length;
        }

        return written.ToString();
    }

    private static int Same(IReadOnlyList<TextRun> runs, int from, Func<TextRun, string?> look) =>
        look(runs[from]) is { } own ? runs.Skip(from).TakeWhile(r => look(r) == own).Count() : 0;

    private static string Leaf(TextRun run)
    {
        if (run.Image is { } image)
        {
            return $"![{Escape(run.Text)}]({Address(image)})";
        }

        if (!run.IsCode)
        {
            return Escape(run.Text);
        }

        var ticks = new string('`', LongestTicks(run.Text) + 1);
        var pad = run.Text.StartsWith('`') || run.Text.EndsWith('`') ? " " : string.Empty;
        return $"{ticks}{pad}{run.Text}{pad}{ticks}";
    }

    // An address may hold what looks like an entity ("&copy=1"), and parentheses end it unless it is put in angle brackets.
    private static string Address(string? address)
    {
        if (address is null)
        {
            return string.Empty;
        }

        var written = string.Equals(System.Net.WebUtility.HtmlDecode(address), address, StringComparison.Ordinal)
            ? address : address.Replace("&", "&amp;", StringComparison.Ordinal);
        return written.AsSpan().IndexOfAny('(', ')') < 0 ? written : $"<{written}>";
    }

    private static string Escape(string text) => Special().Replace(text, @"\$0");

    private static string AtLineStart(string line) => LineStart().Replace(line, m => $@"{m.Groups[1].Value}\{m.Groups[2].Value}");

    // What Markdown, or what Azure DevOps adds to it, reads as something else: marks, mentions (@, #1, !1), emoji names,
    // entities, comments, and addresses that would become links by themselves.
    [GeneratedRegex(@"[\\`*_\[\]<|~$^@{}#]|!(?=\d|--)|&(?=#?[a-zA-Z0-9]+;)|:(?=[\w+-]+:|//|:)|(?<=\b(?:mailto|tel)):|(?<=\bwww)\.|\+(?=\+)|=(?==)", RegexOptions.CultureInvariant)]
    private static partial Regex Special();

    // A list, a quote, a line that would make the one above a heading, or a definition.
    [GeneratedRegex(@"^(\d{1,9}(?=[.)](?: |$))|(?=[-+=>:]))([-+=>:.)])", RegexOptions.CultureInvariant)]
    private static partial Regex LineStart();

    [GeneratedRegex("`+", RegexOptions.CultureInvariant)]
    private static partial Regex Ticks();
}
