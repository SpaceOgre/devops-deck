using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// An HTML text of a work item as Markdown to save, or why it cannot be: saving is for good, so everything the HTML holds has
/// to be known here. Every element, attribute and style that is not named below is a loss, also when it may mean nothing, and
/// the Markdown is read back with the parser the app shows it with: unless its words, look and structure are the HTML's, that
/// is a loss too. What is named and left out is listed with its reason in <c>docs/agents/edit-work-item.md</c>.
/// </summary>
/// <param name="Markdown">The text as Markdown; null when something would be lost.</param>
/// <param name="Losses">What Markdown cannot carry, in plain words (<c>coloured text</c>), each once.</param>
public sealed partial record HtmlConversion(string? Markdown, IReadOnlyList<string> Losses)
{
    /// <summary>The longest HTML converted, in characters.</summary>
    public const int MaxLength = 100_000;

    private const string Broken = "HTML with mistakes in it, such as a tag that is not closed";
    private const string Layout = "a layout Markdown cannot repeat";

    public static HtmlConversion Of(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (html.Length > MaxLength)
        {
            return new(null, ["its length"]);
        }

        if (HtmlTree.Read(html) is not { } tree)
        {
            return new(null, [Broken]);
        }

        var reader = new Reader();
        var blocks = reader.Blocks(tree, new TextRun(string.Empty));
        if (reader.Losses.Count > 0)
        {
            return new(null, reader.Losses);
        }

        if (!string.Equals(Contents(tree), Contents(blocks), StringComparison.Ordinal))
        {
            return new(null, [Layout]);
        }

        var shape = MarkdownBlocks.Shape(blocks);
        foreach (var italic in "_*")
        {
            var markdown = MarkdownBlocks.Write(blocks, italic);
            if (ReadsAs(markdown, shape))
            {
                return new(markdown, []);
            }
        }

        return new(null, [Layout]);
    }

    private static bool ReadsAs(string markdown, string shape)
    {
        try
        {
            return string.Equals(MarkdownBlocks.Shape(MarkdownBlocks.Read(markdown)), shape, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Markdig cannot read it (lists too deep, say): then it is not known to read the same.
            return false;
        }
    }

    // The tree as blocks, with everything it holds that they cannot.
    private sealed partial class Reader
    {
        private static readonly HashSet<string> _blockNames = new(StringComparer.Ordinal)
        {
            "p", "div", "ul", "ol", "li", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "hr", "table",
        };

        // Inside a heading, whose own size and weight the text has.
        private bool _isHeading;

        // The list whose items are read now: an item's own mark is compared with it.
        private string _list = string.Empty;

        public List<string> Losses { get; } = [];

        public List<MarkdownBlock> Blocks(HtmlTree parent, TextRun look)
        {
            var flow = new Flow();
            foreach (var child in parent.Children)
            {
                Take(child, look, flow);
            }

            flow.EndParagraph();
            return flow.Blocks;
        }

        private void Take(HtmlTree node, TextRun look, Flow flow)
        {
            if (node.IsText)
            {
                flow.Add(look with { Text = node.Text });
                return;
            }

            look = Look(node, look);
            switch (node.Name)
            {
                case "br":
                    flow.Break();
                    return;
                case "div":
                    flow.EndLine();
                    TakeAll(node, look, flow);
                    flow.EndLine();
                    return;
                case "p":
                    if (node.Children.Any(HasBlock))
                    {
                        Lose(Broken);
                    }

                    flow.EndParagraph();
                    TakeAll(node, look, flow);
                    flow.EndParagraph();
                    return;
                case "span" or "font" or "b" or "strong" or "i" or "em" or "s" or "strike" or "del":
                    TakeAll(node, look, flow);
                    return;
                case "a":
                    if (!HasContent(node))
                    {
                        Lose("a link without any text");
                    }

                    TakeAll(node, look, flow);
                    return;
                case "code":
                    var inline = CodeOf(node, isBlock: false);
                    if (inline.Length > 0 && string.IsNullOrWhiteSpace(inline))
                    {
                        Lose("code with nothing but spaces in it");
                    }

                    flow.Add(look with { Text = inline, IsCode = true });
                    return;
                case "img":
                    flow.Add(look with { Text = node.Attributes.GetValueOrDefault("alt") ?? string.Empty, Image = ImageOf(node) });
                    return;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    flow.EndParagraph();
                    if (OneLine(node, look, "a heading with several lines") is { Count: > 0 } heading)
                    {
                        flow.Blocks.Add(new(MarkdownBlockKind.Heading, node.Name[1] - '0') { Runs = heading });
                    }

                    return;
                case "ul" or "ol":
                    flow.EndParagraph();
                    if (List(node, look) is { } list)
                    {
                        flow.Blocks.Add(list);
                    }

                    return;
                case "blockquote":
                    flow.EndParagraph();
                    if (Blocks(node, look) is { Count: > 0 } quoted)
                    {
                        flow.Blocks.Add(new(MarkdownBlockKind.Quote) { Parts = [quoted] });
                    }

                    return;
                case "pre":
                    flow.EndParagraph();
                    if (look != new TextRun(string.Empty))
                    {
                        Lose("formatting inside code");
                    }

                    if (CodeOf(node, isBlock: true) is { Length: > 0 } code)
                    {
                        flow.Blocks.Add(new(MarkdownBlockKind.Code) { Code = code });
                    }

                    return;
                case "hr":
                    flow.EndParagraph();
                    flow.Blocks.Add(new(MarkdownBlockKind.Rule));
                    return;
                case "table":
                    flow.EndParagraph();
                    if (Table(node, look) is { } table)
                    {
                        flow.Blocks.Add(table);
                    }

                    return;
                case "!":
                    Lose("a hidden comment");
                    return;
                case "u" or "ins":
                    Lose("underlined text");
                    return;
                case "sup" or "sub":
                    Lose("raised or lowered text");
                    return;
                case "li" or "thead" or "tbody" or "tr" or "td" or "th":
                    Lose(Broken);
                    return;
                default:
                    LoseUnknown(node.Name);
                    return;
            }
        }

        private void TakeAll(HtmlTree node, TextRun look, Flow flow)
        {
            foreach (var child in node.Children)
            {
                Take(child, look, flow);
            }
        }

        private static bool HasBlock(HtmlTree node) => _blockNames.Contains(node.Name) || node.Children.Any(HasBlock);

        private static bool HasContent(HtmlTree node) => node.Name == "img" || !string.IsNullOrWhiteSpace(node.Text) || node.Children.Any(HasContent);

        // The text of something that has one line in Markdown: a heading, a table's cell.
        private IReadOnlyList<TextRun> OneLine(HtmlTree node, TextRun look, string otherwise)
        {
            _isHeading = node.Name != "td";
            var blocks = Blocks(node, look);
            _isHeading = false;
            switch (blocks)
            {
                case []:
                    return [];
                case [{ Kind: MarkdownBlockKind.Paragraph } only] when !only.Runs.Any(r => r.IsBreak):
                    return only.Runs;
                default:
                    Lose(otherwise);
                    return [];
            }
        }

        private MarkdownBlock? List(HtmlTree list, TextRun look)
        {
            List<List<MarkdownBlock>> items = [];
            foreach (var child in list.Children.Where(c => !c.IsBlankText))
            {
                _list = list.Name;
                if (child.Name == "li")
                {
                    items.Add([.. Blocks(child, Look(child, look))]);
                }
                else if (child.Name is "ul" or "ol" && items.Count > 0)
                {
                    // A list straight inside a list, as editors write one step in: it belongs to the item before it.
                    if (List(child, Look(child, look)) is { } nested)
                    {
                        items[^1].Add(nested);
                    }
                }
                else
                {
                    Lose(child.Name == "!" ? "a hidden comment" : Broken);
                }
            }

            var isNumbered = list.Name == "ol";
            var first = 1;
            if (isNumbered && list.Attributes.TryGetValue("start", out var start)
                && (!int.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out first) || first > 9_999_999))
            {
                Lose(OtherList);
            }

            return items.Count == 0 ? null : new(isNumbered ? MarkdownBlockKind.Numbers : MarkdownBlockKind.Bullets, isNumbered ? first : 0) { Parts = items };
        }

        private MarkdownBlock? Table(HtmlTree table, TextRun look)
        {
            List<IReadOnlyList<MarkdownBlock>> rows = [];
            var parts = table.Children.Where(c => !c.IsBlankText).ToList();
            foreach (var part in parts)
            {
                if (part.Name is "thead" or "tbody")
                {
                    var own = Look(part, look);
                    foreach (var row in part.Children.Where(c => !c.IsBlankText))
                    {
                        Row(row, own);
                    }
                }
                else
                {
                    Row(part, look);
                }
            }

            if (rows.Any(r => r.Count != rows[0].Count))
            {
                Lose("a table whose rows differ in length");
            }

            return rows.Count == 0 || rows[0].Count == 0 ? null : new(MarkdownBlockKind.Table) { Parts = rows };

            void Row(HtmlTree row, TextRun above)
            {
                if (row.Name != "tr")
                {
                    Lose(row.Name switch { "!" => "a hidden comment", "" => Broken, _ => "a table with a caption, a foot or columns of its own" });
                    return;
                }

                var own = Look(row, above);
                List<MarkdownBlock> cells = [];
                foreach (var cell in row.Children.Where(c => !c.IsBlankText))
                {
                    if (cell.Name is not ("td" or "th"))
                    {
                        Lose(cell.Name == "!" ? "a hidden comment" : Broken);
                        continue;
                    }

                    // Markdown has one heading row, the first, and no other heading cells.
                    if (cell.Name == "th" != (rows.Count == 0))
                    {
                        Lose(rows.Count == 0 ? "a table without a heading row" : "a table with headings beside its rows");
                    }

                    cells.Add(new(MarkdownBlockKind.Paragraph) { Runs = OneLine(cell, Look(cell, own), "a table cell with more than one line of text") });
                }

                rows.Add(cells);
            }
        }

        private string CodeOf(HtmlTree node, bool isBlock)
        {
            var text = string.Concat(node.Children.Select(Text)).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (!isBlock)
            {
                return text.Replace('\n', ' ');
            }

            // HTML leaves out one line feed after <pre>.
            text = node.Children is [{ IsText: true }, ..] && text.StartsWith('\n') ? text[1..] : text;
            return text.Trim().Length == 0 ? string.Empty : text.TrimEnd('\n');

            string Text(HtmlTree child)
            {
                switch (child.Name)
                {
                    case "":
                        return child.Text;
                    case "br" when isBlock:
                        return "\n";
                    case "span" or "code" when isBlock || child.Name == "span":
                        var look = new TextRun(string.Empty);
                        if (Look(child, look) != look)
                        {
                            Lose("formatting inside code");
                        }

                        return string.Concat(child.Children.Select(Text));
                    default:
                        Lose("formatting inside code");
                        return string.Empty;
                }
            }
        }

        private string ImageOf(HtmlTree node)
        {
            var source = node.Attributes.GetValueOrDefault("src") ?? string.Empty;
            if (Address(source) is { } address)
            {
                return address;
            }

            Lose(source.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "an image stored in the text itself" : "an image without a web address");
            return string.Empty;
        }

        // As written, not as .NET would write it: the same address has to come back.
        private static string? Address(string written)
        {
            var address = written.Trim();
            return HtmlMarkdown.WebAddress(address) is null || address.Any(c => char.IsWhiteSpace(c) || c is '<' or '>' or '\\') ? null : address;
        }

        private void Lose(string what)
        {
            if (!Losses.Contains(what))
            {
                Losses.Add(what);
            }
        }

        private void LoseUnknown(string name) => Lose($"formatting the app does not know ({name})");
    }

    // Lines and paragraphs as a browser breaks them: a div and a br end a line, a p and an empty line end the paragraph. A line
    // of nothing but no-break spaces is an empty line too, as editors write one; no run ever moves to another line.
    private sealed class Flow
    {
        private readonly List<TextRun> _runs = [];
        private readonly List<TextRun> _line = [];

        public List<MarkdownBlock> Blocks { get; } = [];

        public void Add(TextRun run)
        {
            if (!run.IsCode && run.Image is null)
            {
                run = run with { Text = Spaces().Replace(run.Text, " ") };
            }

            if (run.Text.Length > 0 || run.Image is not null)
            {
                _line.Add(run);
            }
        }

        public void Break()
        {
            if (!TakeLine())
            {
                EndParagraph();
            }
        }

        public void EndLine()
        {
            var isEmptyLine = _line.Any(r => !r.Text.All(HtmlTree.IsSpace));
            if (!TakeLine() && isEmptyLine)
            {
                EndParagraph();
            }
        }

        public void EndParagraph()
        {
            TakeLine();
            if (_runs.Count > 0)
            {
                // The last line's break ends nothing.
                Blocks.Add(new(MarkdownBlockKind.Paragraph) { Runs = [.. _runs.SkipLast(1)] });
            }

            _runs.Clear();
        }

        // Whether the line had anything to read; its spaces go with it when not.
        private bool TakeLine()
        {
            var hasWords = _line.Any(r => r.Image is not null || !string.IsNullOrWhiteSpace(r.Text));
            if (hasWords)
            {
                _runs.AddRange(_line);
                _runs.Add(TextRun.Break);
            }

            _line.Clear();
            return hasWords;
        }
    }

    // What there is to read, in order, with the link each part leads by and the images: nothing of it may go on the way to blocks.
    private static string Contents(HtmlTree tree)
    {
        var contents = new ContentText();
        Walk(tree, null);
        return contents.ToString();

        void Walk(HtmlTree node, string? link)
        {
            link = node.Name == "a" ? node.Attributes.GetValueOrDefault("href")?.Trim() : link;
            contents.Add(node.Text, link, node.Name == "img" ? node.Attributes.GetValueOrDefault("src")?.Trim() : null);
            foreach (var child in node.Children)
            {
                Walk(child, link);
            }
        }
    }

    private static string Contents(IEnumerable<MarkdownBlock> blocks)
    {
        var contents = new ContentText();
        Walk(blocks);
        return contents.ToString();

        void Walk(IEnumerable<MarkdownBlock> some)
        {
            foreach (var block in some)
            {
                foreach (var run in block.Runs)
                {
                    contents.Add(run.Image is null ? run.Text : string.Empty, run.Link, run.Image);
                }

                contents.Add(block.Code, null, null);
                foreach (var part in block.Parts)
                {
                    Walk(part);
                }
            }
        }
    }

    [GeneratedRegex(@"[ \t\r\n\f]+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    private sealed class ContentText
    {
        private readonly StringBuilder _text = new();
        private string? _link;

        public void Add(string text, string? link, string? image)
        {
            var words = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
            if (words.Length == 0 && image is null)
            {
                return;
            }

            if (link != _link)
            {
                _text.Append('\u0001').Append(link).Append('\u0002');
                _link = link;
            }

            _text.Append(words).Append(image is null ? string.Empty : $"\u0003{image}\u0002");
        }

        public override string ToString() => _text.ToString();
    }
}
