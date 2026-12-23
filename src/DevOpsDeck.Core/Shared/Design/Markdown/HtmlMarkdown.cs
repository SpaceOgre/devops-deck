using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Translates HTML (a work item's large text field or comment, as Azure DevOps stores the older ones) into Markdown for
/// <see cref="Controls.MarkdownView"/>, so it is shown with the same pipeline, image rules, link rule and mentions as
/// Markdown, and never rendered as HTML. Our own tolerant parser reads the HTML into a small tree; only the tags of a
/// fixed allow-list mean anything, and of their attributes only <c>href</c> (a link), <c>src</c> and <c>alt</c> (an
/// image) and <c>data-vss-mention</c> (a person mention) are read:
/// <list type="bullet">
/// <item>Blocks: <c>p</c>, <c>div</c> and other block containers (<c>section</c>, <c>article</c>, <c>header</c>,
/// <c>footer</c>, <c>main</c>, <c>nav</c>, <c>aside</c>, <c>figure</c>, <c>figcaption</c>, <c>address</c>,
/// <c>details</c>, <c>summary</c>, <c>center</c>, <c>dl</c>, <c>dt</c>, <c>dd</c>, <c>fieldset</c>, <c>legend</c>,
/// <c>body</c>, <c>html</c>) as paragraphs; <c>h1</c>–<c>h6</c> headings; <c>ul</c>, <c>ol</c>, <c>li</c> lists
/// (nested); <c>blockquote</c>; <c>pre</c> a code block (its text as written, no language); <c>hr</c> a rule;
/// <c>table</c> with <c>caption</c>, <c>thead</c>, <c>tbody</c>, <c>tfoot</c>, <c>tr</c>, <c>th</c>, <c>td</c> a pipe
/// table (the first row is its header, whatever its cells are; blocks in a cell become line breaks).</item>
/// <item>Inline: <c>b</c>/<c>strong</c> bold, <c>i</c>/<c>em</c> italic, <c>s</c>/<c>strike</c>/<c>del</c>
/// strikethrough (written as the inline tags <see cref="InlineHtmlTagsExtension"/> reads, so no Markdown flanking rule
/// can undo them); <c>code</c>, <c>kbd</c>, <c>tt</c>, <c>samp</c> inline code; <c>br</c> a line break; <c>a</c> a link
/// when its <c>href</c> is an absolute http(s) address (else its text alone); <c>img</c> an image when its <c>src</c> is
/// an absolute http(s) address (else its <c>alt</c> text alone).</item>
/// <item>Mentions: an <c>a</c> with <c>data-vss-mention</c> ending in an identity id (<c>version:2.0,&lt;GUID&gt;</c>,
/// assumed from what Azure DevOps writes; not documented) becomes the person mention <c>@&lt;GUID&gt;</c>; an <c>a</c>
/// whose whole text is <c>#123</c> becomes the work item mention <c>#123</c>; <c>#123</c> and <c>!123</c> in text stay
/// mentions as in Markdown.</item>
/// <item>Dropped with everything inside: <c>script</c>, <c>style</c>, <c>head</c>, <c>title</c>, <c>iframe</c>,
/// <c>frame</c>, <c>frameset</c>, <c>object</c>, <c>embed</c>, <c>applet</c>, <c>noscript</c>, <c>template</c>,
/// <c>svg</c>, <c>math</c>, <c>canvas</c>, <c>audio</c>, <c>video</c>, forms and their controls (<c>form</c>,
/// <c>input</c>, <c>select</c>, <c>option</c>, <c>textarea</c>, <c>button</c>), <c>meta</c>, <c>link</c>, <c>base</c>,
/// <c>map</c>, <c>area</c>, comments, <c>&lt;!DOCTYPE&gt;</c>, CDATA and processing instructions.</item>
/// <item>Any other tag (<c>span</c>, <c>font</c>, <c>u</c>, <c>sup</c>, an unknown one) is left out and its content
/// kept, as if the tag were not there. Underline is not shown (Markdown has none).</item>
/// </list>
/// Text is decoded (entities) and then every ASCII punctuation character is escaped with a backslash, except a <c>#</c>
/// or <c>!</c> right before a digit (a mention): so text from the HTML can never become Markdown it was not (a heading, a
/// list, a link, an image, an HTML tag, an emoji shortcode, a comment). Whitespace collapses as in HTML. The input is at
/// most <see cref="MaxLength"/> characters and elements nest at most <see cref="MaxDepth"/> deep (deeper ones lose their
/// tag, not their text); <see cref="TryTranslate"/> gives false for anything longer, and for any failure, so the caller
/// shows the plain text instead (<c>HtmlText.ToPlainText</c>). No address is fetched here: images and links are only
/// written into the Markdown, and the view's own rules decide what loads and what opens.
/// </summary>
public static partial class HtmlMarkdown
{
    /// <summary>The longest HTML translated (characters); a longer text is shown as plain text.</summary>
    public const int MaxLength = 500_000;

    /// <summary>How deep elements nest before further ones lose their tag (their text is kept).</summary>
    public const int MaxDepth = 40;

    /// <summary>The most columns a table keeps; cells past it are left out.</summary>
    public const int MaxColumns = 50;

    private static readonly HashSet<string> _void = new(StringComparer.Ordinal)
    {
        "br", "hr", "img", "input", "meta", "link", "base", "col", "area", "embed", "source", "track", "wbr", "param",
    };

    // Their text is not HTML (or is code): read to their closing tag and dropped.
    private static readonly HashSet<string> _rawText = new(StringComparer.Ordinal)
    {
        "script", "style", "textarea", "title", "xmp", "iframe", "noembed", "noframes", "noscript", "template", "plaintext",
    };

    private static readonly HashSet<string> _dropped = new(StringComparer.Ordinal)
    {
        "script", "style", "head", "title", "iframe", "frame", "frameset", "object", "embed", "applet", "noscript",
        "template", "svg", "math", "canvas", "audio", "video", "form", "input", "select", "option", "optgroup",
        "textarea", "button", "meta", "link", "base", "map", "area", "param", "source", "track", "xmp", "noembed",
        "noframes", "plaintext", "datalist", "output", "dialog",
    };

    private static readonly HashSet<string> _blocks = new(StringComparer.Ordinal)
    {
        "p", "div", "section", "article", "header", "footer", "main", "nav", "aside", "figure", "figcaption", "address",
        "details", "summary", "center", "dl", "dt", "dd", "fieldset", "legend", "body", "html", "hgroup", "search",
        "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "hr", "table", "caption", "thead",
        "tbody", "tfoot", "tr", "td", "th",
    };

    private static readonly HashSet<string> _kept = new(StringComparer.Ordinal) { "href", "src", "alt", "data-vss-mention" };

    [GeneratedRegex(
        @"</?(?:p|div|br|span|b|strong|i|em|u|s|strike|del|ul|ol|li|h[1-6]|table|thead|tbody|tr|td|th|a|img|pre|code|blockquote|hr|font|sup|sub|section|article)(?:\s[^<>]*)?/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KnownTag();

    [GeneratedRegex(@"^#\d{1,9}$", RegexOptions.CultureInvariant)]
    private static partial Regex WorkItemMention();

    [GeneratedRegex(@"[\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    /// <summary>
    /// Whether <paramref name="text"/> reads as HTML: it holds at least one tag of a common HTML element (<c>&lt;div&gt;</c>,
    /// <c>&lt;p&gt;</c>, <c>&lt;br/&gt;</c>, <c>&lt;a href=…&gt;</c>, …). The rule used when Azure DevOps does not say which
    /// format a field is in: a text without one is read as Markdown (where a plain text shows as written, its lines kept).
    /// </summary>
    public static bool LooksLikeHtml(string? text) => text is not null && KnownTag().IsMatch(text);

    /// <summary>Translates <paramref name="html"/>; false (and null) when it is too long or anything fails.</summary>
    public static bool TryTranslate(string? html, out string? markdown)
    {
        markdown = null;
        if (html is null)
        {
            markdown = string.Empty;
            return true;
        }

        if (html.Length > MaxLength)
        {
            return false;
        }

        try
        {
            markdown = Translate(html);
            return true;
        }
#pragma warning disable CA1031 // Any failure falls back to plain text: a field must never break the pane.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>Translates <paramref name="html"/> (at most <see cref="MaxLength"/> characters) by the rules above.</summary>
    public static string Translate(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (html.Length > MaxLength)
        {
            throw new ArgumentException($"The HTML is longer than {MaxLength} characters.", nameof(html));
        }

        var root = Parse(html);
        var blocks = new List<string>();
        RenderBlocks(root.Children, blocks);
        return string.Join("\n\n", blocks);
    }

    /// <summary>Escapes <paramref name="text"/> so Markdown shows it as written (a mention's <c>#</c> or <c>!</c> before a digit stays).</summary>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '#' or '!' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                result.Append(c);
            }
            else if (char.IsAsciiLetterOrDigit(c) || c > 127 || !char.IsPunctuation(c) && !char.IsSymbol(c))
            {
                result.Append(c);
            }
            else
            {
                result.Append('\\').Append(c);
            }
        }

        return result.ToString();
    }

    // ---- The tree ----

    private sealed class Node(string name, Dictionary<string, string>? attributes = null)
    {
        public string Name { get; } = name;

        public Dictionary<string, string>? Attributes { get; } = attributes;

        public List<Node> Children { get; } = [];

        /// <summary>The decoded text of a text node (<see cref="Name"/> empty).</summary>
        public string? Text { get; init; }

        public string? Attribute(string name) => Attributes?.GetValueOrDefault(name);

        public bool IsText => Name.Length == 0;
    }

    private static Node Parse(string html)
    {
        var root = new Node("#root");
        var stack = new List<Node> { root };
        var i = 0;
        var text = new StringBuilder();

        void FlushText()
        {
            if (text.Length > 0)
            {
                stack[^1].Children.Add(new Node(string.Empty) { Text = WebUtility.HtmlDecode(text.ToString()) });
                text.Clear();
            }
        }

        while (i < html.Length)
        {
            var c = html[i];
            if (c != '<')
            {
                var next = html.IndexOf('<', i);
                var end = next < 0 ? html.Length : next;
                text.Append(html, i, end - i);
                i = end;
                continue;
            }

            // Comments, doctype, CDATA and processing instructions: dropped.
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                FlushText();
                var close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = close < 0 ? html.Length : close + 3;
                continue;
            }

            if (i + 1 < html.Length && html[i + 1] is '!' or '?')
            {
                FlushText();
                var close = html.IndexOf('>', i + 2);
                i = close < 0 ? html.Length : close + 1;
                continue;
            }

            var closing = i + 1 < html.Length && html[i + 1] == '/';
            var nameStart = i + (closing ? 2 : 1);
            if (nameStart >= html.Length || !char.IsAsciiLetter(html[nameStart]))
            {
                // A '<' that opens no tag is text.
                text.Append(c);
                i++;
                continue;
            }

            var nameEnd = nameStart;
            while (nameEnd < html.Length && (char.IsAsciiLetterOrDigit(html[nameEnd]) || html[nameEnd] is '-' or ':'))
            {
                nameEnd++;
            }

            var name = html[nameStart..nameEnd].ToLowerInvariant();
            var tagEnd = FindTagEnd(html, nameEnd);
            var attributes = closing ? null : ReadAttributes(html, nameEnd, tagEnd);
            var selfClosing = tagEnd > nameEnd && tagEnd - 1 < html.Length && html[tagEnd - 1] == '/';
            i = Math.Min(tagEnd + 1, html.Length);
            FlushText();

            if (closing)
            {
                Close(stack, name);
                continue;
            }

            if (_rawText.Contains(name))
            {
                // Its content is not HTML: skip to its closing tag (or the end) and drop it all.
                var close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                i = close < 0 ? html.Length : Math.Min(FindTagEnd(html, close + 2 + name.Length) + 1, html.Length);
                continue;
            }

            CloseImplied(stack, name);
            var node = new Node(name, attributes);
            if (stack.Count <= MaxDepth)
            {
                stack[^1].Children.Add(node);
                if (!_void.Contains(name) && !selfClosing)
                {
                    stack.Add(node);
                }
            }
            else if (name == "br")
            {
                // Too deep to keep the tag; a line break still separates its text.
                stack[^1].Children.Add(new Node(string.Empty) { Text = " " });
            }
        }

        FlushText();
        return root;
    }

    // The '>' that ends a tag whose name ended at start, skipping quoted attribute values; the end when there is none.
    private static int FindTagEnd(string html, int start)
    {
        var quote = '\0';
        for (var i = start; i < html.Length; i++)
        {
            var c = html[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return html.Length;
    }

    private static Dictionary<string, string>? ReadAttributes(string html, int start, int end)
    {
        Dictionary<string, string>? attributes = null;
        var i = start;
        while (i < end)
        {
            while (i < end && (char.IsWhiteSpace(html[i]) || html[i] == '/'))
            {
                i++;
            }

            var nameStart = i;
            while (i < end && !char.IsWhiteSpace(html[i]) && html[i] is not '=' and not '/' and not '>')
            {
                i++;
            }

            if (i == nameStart)
            {
                i++;
                continue;
            }

            var name = html[nameStart..i].ToLowerInvariant();
            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            var value = string.Empty;
            if (i < end && html[i] == '=')
            {
                i++;
                while (i < end && char.IsWhiteSpace(html[i]))
                {
                    i++;
                }

                if (i < end && html[i] is '"' or '\'')
                {
                    var quote = html[i];
                    var close = html.IndexOf(quote, i + 1);
                    close = close < 0 || close > end ? end : close;
                    value = html[(i + 1)..close];
                    i = close + 1;
                }
                else
                {
                    var valueStart = i;
                    while (i < end && !char.IsWhiteSpace(html[i]) && html[i] != '>')
                    {
                        i++;
                    }

                    value = html[valueStart..i];
                }
            }

            if (_kept.Contains(name))
            {
                attributes ??= new Dictionary<string, string>(StringComparer.Ordinal);
                attributes.TryAdd(name, WebUtility.HtmlDecode(value));
            }
        }

        return attributes;
    }

    // A closing tag closes the nearest open element of its name, and everything opened inside it; one with no open
    // element of its name is ignored.
    private static void Close(List<Node> stack, string name)
    {
        for (var i = stack.Count - 1; i > 0; i--)
        {
            if (stack[i].Name == name)
            {
                stack.RemoveRange(i, stack.Count - i);
                return;
            }
        }
    }

    // The closings HTML implies: a new li closes the open li of its list, a cell the open cell of its row, a row the open
    // row of its table, and a block an open paragraph.
    private static void CloseImplied(List<Node> stack, string name)
    {
        switch (name)
        {
            case "li":
                CloseUpTo(stack, "li", ["ul", "ol"]);
                break;
            case "td" or "th":
                CloseUpTo(stack, "td", ["tr", "table"]);
                CloseUpTo(stack, "th", ["tr", "table"]);
                break;
            case "tr":
                CloseUpTo(stack, "tr", ["table", "thead", "tbody", "tfoot"]);
                break;
            case "thead" or "tbody" or "tfoot":
                CloseUpTo(stack, "thead", ["table"]);
                CloseUpTo(stack, "tbody", ["table"]);
                CloseUpTo(stack, "tfoot", ["table"]);
                break;
            default:
                if (_blocks.Contains(name) && stack.Count > 1 && stack[^1].Name == "p")
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                break;
        }
    }

    private static void CloseUpTo(List<Node> stack, string name, string[] boundaries)
    {
        for (var i = stack.Count - 1; i > 0; i--)
        {
            if (boundaries.Contains(stack[i].Name))
            {
                return;
            }

            if (stack[i].Name == name)
            {
                stack.RemoveRange(i, stack.Count - i);
                return;
            }
        }
    }

    // ---- Blocks ----

    private static void RenderBlocks(List<Node> nodes, List<string> blocks)
    {
        var inline = new List<Node>();
        foreach (var node in nodes)
        {
            if (!node.IsText && _dropped.Contains(node.Name))
            {
                continue;
            }

            if (node.IsText || !_blocks.Contains(node.Name))
            {
                inline.Add(node);
                continue;
            }

            AddParagraph(inline, blocks);
            RenderBlock(node, blocks);
        }

        AddParagraph(inline, blocks);
    }

    private static void AddParagraph(List<Node> inline, List<string> blocks)
    {
        if (inline.Count == 0)
        {
            return;
        }

        var text = Inline(inline, InlineMode.Paragraph).Trim();
        inline.Clear();
        if (text.Length > 0 && !IsOnlyBreaks(text))
        {
            blocks.Add(text);
        }
    }

    private static bool IsOnlyBreaks(string text) => text.Replace("<br>", string.Empty, StringComparison.Ordinal).Trim().Length == 0;

    private static void RenderBlock(Node node, List<string> blocks)
    {
        switch (node.Name)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                var heading = Inline(node.Children, InlineMode.Heading).Trim();
                if (heading.Length > 0)
                {
                    blocks.Add(new string('#', node.Name[1] - '0') + " " + heading);
                }

                break;
            case "ul" or "ol":
                if (List(node) is { Length: > 0 } list)
                {
                    blocks.Add(list);
                }

                break;
            case "li":
                // A list item outside a list: a list of one.
                if (List(new Node("ul") { Children = { node } }) is { Length: > 0 } item)
                {
                    blocks.Add(item);
                }

                break;
            case "blockquote":
                var inner = new List<string>();
                RenderBlocks(node.Children, inner);
                if (inner.Count > 0)
                {
                    blocks.Add(string.Join('\n', string.Join("\n\n", inner).Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l)));
                }

                break;
            case "pre":
                if (Code(node) is { Length: > 0 } code)
                {
                    blocks.Add(code);
                }

                break;
            case "hr":
                blocks.Add("***");
                break;
            case "table":
                RenderTable(node, blocks);
                break;
            case "caption" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th":
                // Table parts outside a table: their content, as paragraphs.
                RenderBlocks(node.Children, blocks);
                break;
            default:
                RenderBlocks(node.Children, blocks);
                break;
        }
    }

    private static string List(Node list)
    {
        var ordered = list.Name == "ol";
        var items = new List<List<string>>();
        var loose = new List<Node>();

        void AddLoose()
        {
            if (loose.Count > 0)
            {
                var blocks = new List<string>();
                RenderBlocks([.. loose], blocks);
                loose.Clear();
                if (blocks.Count > 0)
                {
                    items.Add(blocks);
                }
            }
        }

        foreach (var child in list.Children)
        {
            if (child.Name == "li")
            {
                AddLoose();
                var blocks = new List<string>();
                RenderBlocks(child.Children, blocks);
                if (blocks.Count > 0)
                {
                    items.Add(blocks);
                }
            }
            else if (child.Name is "ul" or "ol" && items.Count > 0)
            {
                // A list written straight inside a list (not in an item) belongs to the item before it.
                AddLoose();
                if (List(child) is { Length: > 0 } nested)
                {
                    items[^1].Add(nested);
                }
            }
            else
            {
                loose.Add(child);
            }
        }

        AddLoose();
        var result = new StringBuilder();
        for (var n = 0; n < items.Count; n++)
        {
            var marker = ordered ? (n + 1).ToString(CultureInfo.InvariantCulture) + ". " : "- ";
            var indent = new string(' ', marker.Length);
            var lines = string.Join("\n\n", items[n]).Split('\n');
            if (n > 0)
            {
                result.Append('\n');
            }

            result.Append(marker).Append(lines[0]);
            foreach (var line in lines.Skip(1))
            {
                result.Append('\n');
                if (line.Length > 0)
                {
                    result.Append(indent).Append(line);
                }
            }
        }

        return result.ToString();
    }

    private static string Code(Node pre)
    {
        var text = new StringBuilder();
        RawText(pre, text);
        var code = text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (code.StartsWith('\n'))
        {
            code = code[1..];
        }

        code = code.TrimEnd('\n', ' ', '\t');
        if (code.Trim().Length == 0)
        {
            return string.Empty;
        }

        var longest = 0;
        var run = 0;
        foreach (var c in code)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        var fence = new string('`', Math.Max(3, longest + 1));
        return fence + "\n" + code + "\n" + fence;
    }

    // The text of a code block as written: line breaks kept, br a line break, tags left out.
    private static void RawText(Node node, StringBuilder text)
    {
        foreach (var child in node.Children)
        {
            if (child.IsText)
            {
                text.Append(child.Text);
            }
            else if (child.Name == "br")
            {
                text.Append('\n');
            }
            else if (!_dropped.Contains(child.Name))
            {
                if (child.Name is "p" or "div" or "li" or "tr" && text.Length > 0 && text[^1] != '\n')
                {
                    text.Append('\n');
                }

                RawText(child, text);
            }
        }
    }

    private static void RenderTable(Node table, List<string> blocks)
    {
        var rows = new List<List<string>>();
        foreach (var child in table.Children)
        {
            switch (child.Name)
            {
                case "caption":
                    var caption = Inline(child.Children, InlineMode.Paragraph).Trim();
                    if (caption.Length > 0)
                    {
                        blocks.Add(caption);
                    }

                    break;
                case "thead" or "tbody" or "tfoot":
                    rows.AddRange(child.Children.Where(r => r.Name == "tr").Select(Row));
                    break;
                case "tr":
                    rows.Add(Row(child));
                    break;
            }
        }

        rows.RemoveAll(r => r.Count == 0);
        if (rows.Count == 0)
        {
            return;
        }

        var columns = Math.Min(MaxColumns, rows.Max(r => r.Count));
        var result = new StringBuilder();
        for (var r = 0; r < rows.Count; r++)
        {
            result.Append('|');
            for (var c = 0; c < columns; c++)
            {
                var cell = c < rows[r].Count ? rows[r][c] : string.Empty;
                result.Append(' ').Append(cell.Length == 0 ? " " : cell).Append(" |");
            }

            result.Append('\n');
            if (r == 0)
            {
                result.Append('|');
                for (var c = 0; c < columns; c++)
                {
                    result.Append(" --- |");
                }

                result.Append('\n');
            }
        }

        blocks.Add(result.ToString().TrimEnd('\n'));
    }

    private static List<string> Row(Node row) =>
        [.. row.Children.Where(c => c.Name is "td" or "th").Select(c => Inline(c.Children, InlineMode.Cell).Trim())];

    // ---- Inline ----

    private enum InlineMode
    {
        /// <summary>A paragraph: line breaks as <c>&lt;br&gt;</c>, blocks inside are not expected.</summary>
        Paragraph,

        /// <summary>A heading: one line, line breaks as spaces.</summary>
        Heading,

        /// <summary>A table cell: one line, blocks inside separated by <c>&lt;br&gt;</c>.</summary>
        Cell,

        /// <summary>A link's text: no links inside.</summary>
        LinkText,
    }

    private static string Inline(IEnumerable<Node> nodes, InlineMode mode)
    {
        var result = new StringBuilder();
        foreach (var node in nodes)
        {
            AppendInline(node, mode, result);
        }

        return result.ToString();
    }

    private static void AppendInline(Node node, InlineMode mode, StringBuilder result)
    {
        if (node.IsText)
        {
            var text = Whitespace().Replace(node.Text ?? string.Empty, " ");
            if (text.StartsWith(' ') && (result.Length == 0 || result[^1] == ' ' || EndsWithBreak(result)))
            {
                text = text.TrimStart(' ');
            }

            result.Append(Escape(text));
            return;
        }

        if (_dropped.Contains(node.Name))
        {
            return;
        }

        switch (node.Name)
        {
            case "br":
                result.Append(mode is InlineMode.Heading or InlineMode.LinkText ? " " : "<br>");
                return;
            case "b" or "strong":
                Wrap(node, mode, result, "b");
                return;
            case "i" or "em":
                Wrap(node, mode, result, "i");
                return;
            case "s" or "strike" or "del":
                Wrap(node, mode, result, "s");
                return;
            case "code" or "kbd" or "tt" or "samp":
                var code = new StringBuilder();
                RawText(node, code);
                var codeText = Whitespace().Replace(code.ToString(), " ");
                if (codeText.Trim().Length > 0)
                {
                    result.Append("<code>").Append(WebUtility.HtmlEncode(codeText)).Append("</code>");
                }

                return;
            case "a":
                AppendLink(node, mode, result);
                return;
            case "img":
                AppendImage(node, mode, result);
                return;
        }

        if (_blocks.Contains(node.Name) && mode is InlineMode.Cell or InlineMode.Heading or InlineMode.LinkText)
        {
            // A block inside a cell (or a heading, or a link's text) keeps its text, separated from what came before.
            if (result.Length > 0 && !EndsWithBreak(result))
            {
                result.Append(mode == InlineMode.Cell ? "<br>" : " ");
            }

            if (node.Name == "li" && mode == InlineMode.Cell)
            {
                result.Append("• ");
            }

            if (node.Name == "hr")
            {
                return;
            }
        }

        foreach (var child in node.Children)
        {
            AppendInline(child, mode, result);
        }
    }

    private static bool EndsWithBreak(StringBuilder result) =>
        result.Length >= 4 && result[^1] == '>' && result.ToString(result.Length - 4, 4) == "<br>";

    private static void Wrap(Node node, InlineMode mode, StringBuilder result, string tag)
    {
        var inner = Inline(node.Children, mode);
        if (inner.Trim().Length == 0)
        {
            result.Append(inner);
            return;
        }

        result.Append('<').Append(tag).Append('>').Append(inner).Append("</").Append(tag).Append('>');
    }

    private static void AppendLink(Node node, InlineMode mode, StringBuilder result)
    {
        if (node.Attribute("data-vss-mention") is { } mention && PersonOf(mention) is { } person)
        {
            SeparateFromWord(result);
            result.Append(MarkdownMentions.Written(person));
            return;
        }

        var text = Inline(node.Children, InlineMode.LinkText).Trim();
        var plain = WebUtility.HtmlDecode(PlainText(node)).Trim();
        if (WorkItemMention().IsMatch(plain))
        {
            SeparateFromWord(result);
            result.Append(plain);
            return;
        }

        var address = mode == InlineMode.LinkText ? null : WebAddress(node.Attribute("href"));
        if (address is null)
        {
            result.Append(text);
            return;
        }

        result.Append('[').Append(text.Length > 0 ? text : Escape(address)).Append("](<").Append(address).Append(">)");
    }

    private static void AppendImage(Node node, InlineMode mode, StringBuilder result)
    {
        var alt = Escape(Whitespace().Replace(node.Attribute("alt") ?? string.Empty, " ").Trim());
        var address = mode == InlineMode.LinkText ? null : WebAddress(node.Attribute("src"));
        if (address is null)
        {
            result.Append(alt);
            return;
        }

        result.Append("![").Append(alt).Append("](<").Append(address).Append(">)");
    }

    // A person or work item mention needs a space or punctuation before it (MarkdownMentions' rule).
    private static void SeparateFromWord(StringBuilder result)
    {
        if (result.Length > 0 && (char.IsLetterOrDigit(result[^1]) || result[^1] == '_'))
        {
            result.Append(' ');
        }
    }

    private static string PlainText(Node node)
    {
        var text = new StringBuilder();
        RawText(node, text);
        return text.ToString();
    }

    /// <summary>
    /// An absolute http(s) address as Markdown may hold it between angle brackets (escaped by .NET: no space, no
    /// <c>&lt;</c> or <c>&gt;</c>), or null for anything else (<c>javascript:</c>, <c>data:</c>, <c>file:</c>, a relative
    /// path, <c>#</c>, and an address with a user name or password in it, which can pass for another host).
    /// </summary>
    public static string? WebAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || !MarkdownLinks.IsWeb(uri)
            || uri.UserInfo.Length > 0)
        {
            return null;
        }

        var address = uri.AbsoluteUri;
        return address.IndexOfAny(['<', '>', ' ', '\n', '\r', '\\']) >= 0 ? null : address;
    }

    // The identity id at the end of a data-vss-mention value ("version:2.0,{guid}"), or null.
    private static Guid? PersonOf(string value)
    {
        var last = value.Split(',').LastOrDefault()?.Trim().Trim('{', '}');
        return Guid.TryParseExact(last, "D", out var id) && id != Guid.Empty ? id : null;
    }
}
