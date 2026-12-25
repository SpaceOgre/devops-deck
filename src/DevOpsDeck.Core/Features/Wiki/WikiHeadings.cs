using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Extensions.Emoji;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A heading of a page.</summary>
/// <param name="Level">1 to 6.</param>
/// <param name="Text">Its text without formatting.</param>
/// <param name="Id">What a link on the page names it by: the id the Markdown view gives it.</param>
public sealed record WikiHeading(int Level, string Text, string Id);

/// <summary>One line of "On this page".</summary>
/// <param name="Text">The heading.</param>
/// <param name="Depth">How far in it stands: 0 for the page's highest level, at most 3.</param>
/// <param name="Index">Which of the page's headings it is, counted from the first.</param>
public sealed record WikiOutlineLine(string Text, int Depth, int Index);

/// <summary>The headings of a page: for its contents, for "On this page" and for links that lead to one.</summary>
public static class WikiHeadings
{
    /// <summary>The headings of <paramref name="document"/>, in order, with the ids the Markdown view gives them.</summary>
    public static IReadOnlyList<WikiHeading> Of(MarkdownDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        var headings = new List<WikiHeading>();
        foreach (var block in document.Descendants<HeadingBlock>())
        {
            var text = PathBreaksExtension.Strip(TextOf(block.Inline));
            headings.Add(new WikiHeading(block.Level, text.Trim(), IdOf(text, used)));
        }

        return headings;
    }

    /// <summary>
    /// The heading <paramref name="anchor"/> names, or null: by its id, else by its letters and digits alone, since Azure
    /// DevOps writes other marks into an anchor than the Markdown view.
    /// </summary>
    public static WikiHeading? Find(IReadOnlyList<WikiHeading> headings, string? anchor)
    {
        ArgumentNullException.ThrowIfNull(headings);
        if (string.IsNullOrWhiteSpace(anchor))
        {
            return null;
        }

        var named = anchor.TrimStart('#');
        var plain = Plain(named);
        return headings.FirstOrDefault(h => string.Equals(h.Id, named, StringComparison.OrdinalIgnoreCase))
            ?? (plain.Length == 0 ? null : headings.FirstOrDefault(h => Plain(h.Text) == plain));
    }

    /// <summary>The lines of "On this page"; none for a page with fewer than two headings.</summary>
    public static IReadOnlyList<WikiOutlineLine> Outline(IReadOnlyList<WikiHeading> headings)
    {
        ArgumentNullException.ThrowIfNull(headings);
        var top = headings.Count == 0 ? 0 : headings.Min(h => h.Level);
        return headings.Count < 2 ? [] : [.. headings.Select((h, i) => new WikiOutlineLine(h.Text, Math.Min(h.Level - top, 3), i))];
    }

    /// <summary>Which heading <paramref name="anchor"/> names (<see cref="Find"/>), counted from the first, or null.</summary>
    public static int? IndexOf(IReadOnlyList<WikiHeading> headings, string? anchor) =>
        Find(headings, anchor) is { } heading ? Enumerable.Range(0, headings.Count).First(i => ReferenceEquals(headings[i], heading)) : null;

    // The rule of MarkView's SlugGenerator (WikiTextTests compares the two).
    internal static string IdOf(string text, Dictionary<string, int> used)
    {
        var id = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                id.Append(char.ToLowerInvariant(c));
            }
            else if (c == ' ')
            {
                id.Append('-');
            }
        }

        var name = id.Length == 0 ? "section" : id.ToString();
        if (!used.TryGetValue(name, out var count))
        {
            used[name] = 0;
            return name;
        }

        string next;
        do
        {
            next = string.Create(CultureInfo.InvariantCulture, $"{name}-{++count}");
        }
        while (used.ContainsKey(next));
        used[name] = count;
        used[next] = 0;
        return next;
    }

    private static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string TextOf(ContainerInline? inlines)
    {
        var text = new StringBuilder();
        foreach (var inline in inlines?.Descendants() ?? [])
        {
            text.Append(inline switch
            {
                EmojiInline emoji => emoji.Content.ToString(),
                LiteralInline literal => literal.Content.ToString(),
                CodeInline code => code.Content,
                HtmlEntityInline entity => entity.Transcoded.ToString(),
                AutolinkInline link => link.Url,
                LineBreakInline => " ",
                _ => string.Empty,
            });
        }

        return text.ToString();
    }
}
