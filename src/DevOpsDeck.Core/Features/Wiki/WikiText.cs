using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A page's text ready for the Markdown view.</summary>
/// <param name="Markdown">What the view renders.</param>
/// <param name="Headings">Its headings, in order.</param>
/// <param name="ListsSubPages">The pages below it are listed in its text.</param>
public sealed record WikiDocument(string Markdown, IReadOnlyList<WikiHeading> Headings, bool ListsSubPages = false);

/// <summary>
/// Turns what only a wiki page has into the Markdown every text of the app is shown as: the page's contents
/// (<c>[[_TOC_]]</c>), the pages below it (<c>[[_TOSP_]]</c>) and a YAML header become a list, a list and a table; a
/// formula, a video and an embedded query become a box with their text, what it is, and a link to the page in
/// the browser. A diagram stays as written, for the view to draw, and so does anything it does not know. It makes Markdown only, so the view's rules hold for its result.
/// </summary>
public static partial class WikiText
{
    private const string Contents = "[[_TOC_]]";
    private const string SubPages = "[[_TOSP_]]";
    private const string Diagram = "Diagram";

    // [text](#heading) on one line, also with a title, and [name]: #heading.
    [GeneratedRegex(@"(?<to>\]\(|^ {0,3}\[[^\]\n]+\]:[ \t]+)#(?<anchor>[^)\s]+)(?=[)\s]|$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex OwnAnchor();

    [GeneratedRegex(@"^(?<name>[^\s:#'""\[\]{}&*!|>%@`,-][^:]*):(?:[ \t]+(?<value>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlPair();

    /// <summary>
    /// The text of a page that was read, with its headings. One that cannot be read for them is given as it is: the view then says
    /// so itself.
    /// </summary>
    public static WikiDocument Of(ActiveConnection connection, WikiPlace place, WikiPageRead read)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            return Read(
                read.Content,
                WikiAddress.Of(connection, place, read.Page.Path).AbsoluteUri,
                read.SubPages,
                path => WikiAddress.Page(connection, place.Wiki.Name, path, place.Branch)?.AbsoluteUri);
        }
#pragma warning disable CA1031 // Any failure of the parser.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new WikiDocument(read.Content, []);
        }
    }

    /// <summary>Reads a page's text. Throws what Markdig throws for a text it cannot parse.</summary>
    /// <param name="content">The Markdown as written.</param>
    /// <param name="webAddress">The page's own address, for the boxes' "Open in browser".</param>
    /// <param name="subPages">The pages directly below it.</param>
    /// <param name="addressOf">The address of a page by its path.</param>
    public static WikiDocument Read(string? content, string webAddress, IReadOnlyList<WikiPageRef> subPages, Func<string, string?> addressOf)
    {
        ArgumentNullException.ThrowIfNull(webAddress);
        ArgumentNullException.ThrowIfNull(subPages);
        ArgumentNullException.ThrowIfNull(addressOf);

        // Comments go first: a heading in one is no heading.
        var written = MarkdownText.Prepare(content?.TrimStart('\uFEFF').ReplaceLineEndings("\n")).Split('\n');
        var lines = new List<string>(written.Length);
        var contentsAt = -1;
        var hasSubPages = false;
        var code = IndentedCode(written);
        for (var i = Header(written, lines); i < written.Length; i++)
        {
            var line = written[i];
            var trimmed = line.Trim();
            if (code.Contains(i))
            {
                lines.Add(line);
            }
            else if (FenceOf(trimmed) is { } fence)
            {
                var end = EndOfFence(written, i + 1, fence);
                var language = trimmed[fence.Length..].Trim();
                if (end < written.Length && WhatIs(language, isFence: true) is { } what and not Diagram)
                {
                    Box(lines, IndentOf(line), what, written[(i + 1)..end], webAddress);
                }
                else
                {
                    lines.AddRange(written[i..Math.Min(end + 1, written.Length)]);
                }

                i = end;
            }
            else if (trimmed.StartsWith(":::", StringComparison.Ordinal)
                && WhatIs(trimmed.TrimStart(':').Trim(), isFence: false) is { } embedded
                && Array.FindIndex(written, i + 1, l => l.Trim().StartsWith(":::", StringComparison.Ordinal)) is var close and > 0)
            {
                if (embedded == Diagram)
                {
                    // The Markdown view draws it, or shows its text.
                    lines.AddRange(written[i..(close + 1)]);
                    i = close;
                    continue;
                }

                var body = written[(i + 1)..close];
                var query = trimmed.TrimStart(':').Trim();
                Box(lines, IndentOf(line), embedded, body.All(string.IsNullOrWhiteSpace) ? [query] : body, webAddress);
                i = close;
            }
            else if (trimmed.StartsWith("$$", StringComparison.Ordinal) && EndOfFormula(written, i) is { } last)
            {
                var formula = string.Join('\n', written[i..(last + 1)]).Trim();
                Box(lines, IndentOf(line), "Formula", formula[2..^2].Trim('\n').Split('\n'), webAddress);
                i = last;
            }
            else if (trimmed == Contents && contentsAt < 0)
            {
                contentsAt = lines.Count;
                lines.Add(string.Empty);
            }
            else if (trimmed == SubPages && !hasSubPages)
            {
                hasSubPages = true;
                AddSubPages(lines, subPages, addressOf);
            }
            else
            {
                lines.Add(line);
            }
        }

        var document = Markdig.Markdown.Parse(string.Join('\n', lines), MarkdownText.Pipeline);
        var headings = WikiHeadings.Of(document);
        var text = Anchors(string.Join('\n', lines), document, headings, webAddress);
        if (contentsAt >= 0)
        {
            var split = text.Split('\n').ToList();
            split.RemoveAt(contentsAt);
            split.InsertRange(contentsAt, ContentsOf(headings, webAddress));
            text = string.Join('\n', split);
        }

        return new WikiDocument(text, headings, hasSubPages);
    }

    /// <summary><paramref name="text"/> as Markdown that shows it as it is.</summary>
    internal static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsAscii(c) && (char.IsPunctuation(c) || char.IsSymbol(c)) && c is not (',' or '\'' or '"' or '/'))
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }

    private static string? WhatIs(string name, bool isFence)
    {
        var word = name.Split(' ', 2)[0];
        return word.ToUpperInvariant() switch
        {
            "MERMAID" => Diagram,
            "MATH" when isFence => "Formula",
            "VIDEO" when !isFence => "Video",
            "QUERY-TABLE" when !isFence => "Work item query",
            _ => null,
        };
    }

    // The lines that are code by standing four spaces in. Only the parser knows them from a line in a list, so it is asked when
    // there is one that would be read as something else.
    private static HashSet<int> IndentedCode(string[] written)
    {
        if (!written.Any(l => (l.StartsWith("    ", StringComparison.Ordinal) || l.TrimStart(' ').StartsWith('\t')) && l.TrimStart() is ['[', '[', ..] or ['$', '$', ..] or [':', ':', ..] or ['`', '`', ..] or ['~', '~', ..]))
        {
            return [];
        }

        return [.. Markdig.Markdown.Parse(string.Join('\n', written), MarkdownText.Pipeline).Descendants<CodeBlock>()
            .Where(b => b is not FencedCodeBlock)
            .SelectMany(b => Enumerable.Range(b.Line, b.Lines.Count))];
    }

    // ``` or ~~~ with what follows, or null. A line such as ```x``` is code in a line, not a fence.
    private static string? FenceOf(string trimmed)
    {
        if (trimmed.Length < 3 || trimmed[0] is not ('`' or '~'))
        {
            return null;
        }

        var mark = trimmed[0];
        var length = trimmed.TakeWhile(c => c == mark).Count();
        return length < 3 || (mark == '`' && trimmed.IndexOf('`', length) >= 0) ? null : trimmed[..length];
    }

    // The closing line's index; the number of lines when it is never closed.
    private static int EndOfFence(string[] lines, int from, string fence)
    {
        for (var i = from; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length >= fence.Length && trimmed.All(c => c == fence[0]))
            {
                return i;
            }
        }

        return lines.Length;
    }

    // The line a formula ends on, or null when it does not end: it is then text.
    private static int? EndOfFormula(string[] lines, int start)
    {
        var first = lines[start].Trim();
        if (first.Length > 4 && first.EndsWith("$$", StringComparison.Ordinal))
        {
            return start;
        }

        if (first.IndexOf("$$", 2, StringComparison.Ordinal) >= 0)
        {
            return null;
        }

        var end = Array.FindIndex(lines, start + 1, l => l.TrimEnd().EndsWith("$$", StringComparison.Ordinal));
        return end < 0 ? null : end;
    }

    private static string IndentOf(string line) => line[..^line.TrimStart().Length];

    private static void Box(List<string> lines, string indent, string what, IReadOnlyList<string> body, string webAddress)
    {
        var fence = new string('`', Math.Max(3, body.Select(LongestTicks).DefaultIfEmpty().Max() + 1));
        lines.Add(string.Empty);
        lines.Add($"{indent}> **{what}.** The app shows its text. [Open in browser]({webAddress})");
        lines.Add($"{indent}>");
        lines.Add($"{indent}> {fence}");
        lines.AddRange(body.Select(l => $"{indent}> {(l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l.TrimStart())}"));
        lines.Add($"{indent}> {fence}");
        lines.Add(string.Empty);
    }

    private static int LongestTicks(string line)
    {
        var (longest, run) = (0, 0);
        foreach (var c in line)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    // A YAML header as Azure DevOps shows it: a table with its names and one row. One that is more than names and values
    // stays as it was written, as code. Returns the first line after it.
    private static int Header(string[] written, List<string> lines)
    {
        if (written[0].TrimEnd() != "---")
        {
            return 0;
        }

        var end = Array.FindIndex(written, 1, l => l.TrimEnd() is "---" or "...");
        if (end < 0)
        {
            return 0;
        }

        var body = written[1..end];
        if (Pairs(body) is { Count: > 0 } pairs)
        {
            lines.Add($"| {string.Join(" | ", pairs.Select(p => Escape(p.Name)))} |");
            lines.Add($"|{string.Concat(pairs.Select(_ => " --- |"))}");
            lines.Add($"| {string.Join(" | ", pairs.Select(p => Escape(p.Value)))} |");
            lines.Add(string.Empty);
        }
        else if (body.Any(l => !string.IsNullOrWhiteSpace(l)))
        {
            var fence = new string('`', Math.Max(3, body.Max(LongestTicks) + 1));
            lines.AddRange([$"{fence}yaml", .. body, fence, string.Empty]);
        }

        return end + 1;
    }

    private static List<(string Name, string Value)>? Pairs(string[] body)
    {
        var pairs = new List<(string Name, string Value)>();
        foreach (var line in body.Where(l => l.Trim() is { Length: > 0 } t && t[0] != '#'))
        {
            if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal) && pairs.Count > 0)
            {
                // An item of the list the name before it holds; one that itself holds names is more than a value.
                var item = line.TrimStart()[2..].Trim();
                if (YamlPair().IsMatch(item))
                {
                    return null;
                }

                var (name, value) = pairs[^1];
                pairs[^1] = (name, value.Length == 0 ? Value(item) : $"{value}, {Value(item)}");
            }
            else if (YamlPair().Match(line) is { Success: true } pair)
            {
                var value = pair.Groups["value"].Value.Trim();
                if (value is "|" or ">" or "|-" or ">-")
                {
                    return null;
                }

                pairs.Add((pair.Groups["name"].Value.Trim(), Value(value)));
            }
            else
            {
                return null;
            }
        }

        return pairs;

        static string Value(string text) =>
            text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')) ? text[1..^1]
            : text.Length >= 2 && text[0] == '[' && text[^1] == ']' ? text[1..^1].Trim()
            : text;
    }

    private static void AddSubPages(List<string> lines, IReadOnlyList<WikiPageRef> subPages, Func<string, string?> addressOf)
    {
        if (subPages.Count == 0)
        {
            return;
        }

        lines.AddRange([string.Empty, "**Child pages**", string.Empty]);
        lines.AddRange(subPages.Select(p => addressOf(p.Path) is { } address ? $"- [{Escape(p.Title)}]({address})" : $"- {Escape(p.Title)}"));
        lines.Add(string.Empty);
    }

    private static List<string> ContentsOf(IReadOnlyList<WikiHeading> headings, string webAddress)
    {
        if (headings.Count == 0)
        {
            return [string.Empty];
        }

        // One step in for each heading above it, however many levels were left out between them.
        var above = new Stack<int>();
        var lines = new List<string> { string.Empty, "**Contents**", string.Empty };
        foreach (var heading in headings)
        {
            while (above.Count > 0 && above.Peek() >= heading.Level)
            {
                above.Pop();
            }

            lines.Add($"{new string(' ', 2 * above.Count)}- [{Escape(heading.Text)}]({HeadingAt(webAddress, heading.Id)})");
            above.Push(heading.Level);
        }

        lines.Add(string.Empty);
        return lines;
    }

    // MarkView keeps "#x" for itself, asks nobody and scrolls a viewer that stands still: the pane around it scrolls. With the
    // page's address the click comes to the page, as one on any other link.
    private static string HeadingAt(string webAddress, string anchor) => $"{webAddress}#{Uri.EscapeDataString(anchor)}";

    // Links to a heading of the page itself, by the id the view gives it. Not in code.
    private static string Anchors(string text, MarkdownDocument document, IReadOnlyList<WikiHeading> headings, string webAddress)
    {
        var code = document.Descendants().Where(n => n is CodeInline or CodeBlock).Select(n => n.Span).ToList();
        return OwnAnchor().Replace(text, link =>
        {
            if (code.Exists(c => c.Start <= link.Index && link.Index <= c.End))
            {
                return link.Value;
            }

            var anchor = Uri.UnescapeDataString(link.Groups["anchor"].Value);
            return link.Groups["to"].Value + HeadingAt(webAddress, WikiHeadings.Find(headings, anchor)?.Id ?? anchor);
        });
    }
}
