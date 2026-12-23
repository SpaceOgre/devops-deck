using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Emoji in Markdown draw in colour. Avalonia picks a font for each grapheme from the text's font family list
/// (<c>Font.Ui</c>: Inter, then the colour emoji fonts, then the system's) by the characters it holds and leaves the
/// variation selector out, so a symbol Inter has, such as <c>❤️</c>, <c>⚠️</c>, <c>▶️</c> or <c>©️</c> (the symbol
/// and U+FE0F), was drawn by Inter as a monochrome outline. In text outside code, every emoji grapheme
/// (<see cref="IsEmoji"/>) becomes an <see cref="EmojiTextInline"/>, which the view draws in <c>Font.Emoji</c> (Segoe UI
/// Emoji, Apple Color Emoji, Noto Color Emoji: the system's own, nothing bundled; <see cref="EmojiTextRenderer"/>), so
/// every emoji takes the colour font whatever the platform's fallback would pick. <c>:shortcode:</c>s are the same
/// (Markdig's <see cref="Markdig.Extensions.Emoji.EmojiInline"/> is a literal). The text is unchanged, so it copies as
/// written.
/// </summary>
public sealed class EmojiPresentationExtension : IMarkdownExtension
{
    private const char Presentation = '\uFE0F';
    private const char Keycap = '\u20E3';
    private const char TextPresentation = '\uFE0E';

    // A quick look before splitting into graphemes: a surrogate (above U+FFFF), U+FE0F, U+20E3 or a symbol block.
    private static bool MayHaveEmoji(string text)
    {
        foreach (var c in text)
        {
            if (char.IsSurrogate(c) || c is Presentation or Keycap || c is >= '\u2300' and <= '\u2BFF')
            {
                return true;
            }
        }

        return false;
    }

    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        pipeline.DocumentProcessed -= Split;
        pipeline.DocumentProcessed += Split;
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }

    // Unicode's Emoji_Presentation characters in the Basic Multilingual Plane (emoji-data.txt): drawn as emoji without
    // U+FE0F. Every other BMP symbol is text unless U+FE0F asks for an emoji.
    private static readonly (int First, int Last)[] _bmpPresentation =
    [
        (0x231A, 0x231B), (0x23E9, 0x23EC), (0x23F0, 0x23F0), (0x23F3, 0x23F3), (0x25FD, 0x25FE), (0x2614, 0x2615),
        (0x2648, 0x2653), (0x267F, 0x267F), (0x2693, 0x2693), (0x26A1, 0x26A1), (0x26AA, 0x26AB), (0x26BD, 0x26BE),
        (0x26C4, 0x26C5), (0x26CE, 0x26CE), (0x26D4, 0x26D4), (0x26EA, 0x26EA), (0x26F2, 0x26F3), (0x26F5, 0x26F5),
        (0x26FA, 0x26FA), (0x26FD, 0x26FD), (0x2705, 0x2705), (0x270A, 0x270B), (0x2728, 0x2728), (0x274C, 0x274C),
        (0x274E, 0x274E), (0x2753, 0x2755), (0x2757, 0x2757), (0x2795, 0x2797), (0x27B0, 0x27B0), (0x27BF, 0x27BF),
        (0x2B1B, 0x2B1C), (0x2B50, 0x2B50), (0x2B55, 0x2B55),
    ];

    /// <summary>
    /// Whether one grapheme is an emoji drawn as one: it asks for emoji presentation (U+FE0F) or is a keycap (U+20E3), or
    /// it starts with a character drawn as an emoji by default (U+1F000 to U+1FAFF: faces, objects, flags, skin tones and
    /// ZWJ sequences; or a BMP Emoji_Presentation character such as ✅ or ⭐), and does not ask for text presentation
    /// (U+FE0E).
    /// </summary>
    public static bool IsEmoji(ReadOnlySpan<char> grapheme)
    {
        if (grapheme.IsEmpty || grapheme.Contains(TextPresentation))
        {
            return false;
        }

        if (grapheme.IndexOfAny(Presentation, Keycap) >= 0)
        {
            return true;
        }

        if (Rune.DecodeFromUtf16(grapheme, out var first, out _) != System.Buffers.OperationStatus.Done)
        {
            return false;
        }

        var value = first.Value;
        return value is >= 0x1F000 and <= 0x1FAFF || _bmpPresentation.Any(r => value >= r.First && value <= r.Last);
    }

    /// <summary>
    /// <paramref name="text"/> in parts, in order: each a run of plain text or of emoji graphemes (<see cref="IsEmoji"/>).
    /// One plain part when there are none.
    /// </summary>
    public static IReadOnlyList<(string Text, bool IsEmoji)> Parts(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!MayHaveEmoji(text))
        {
            return [(text, false)];
        }

        var parts = new List<(string Text, bool IsEmoji)>();
        var start = 0;
        var emoji = false;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            var isEmoji = IsEmoji(element);
            var at = elements.ElementIndex;
            if (isEmoji != emoji && at > start)
            {
                parts.Add((text[start..at], emoji));
                start = at;
            }

            emoji = isEmoji;
        }

        parts.Add((text[start..], emoji));
        return parts.Count == 1 && !parts[0].IsEmoji ? [(text, false)] : parts;
    }

    private static void Split(MarkdownDocument document)
    {
        foreach (var literal in document.Descendants<LiteralInline>().ToList())
        {
            var parts = Parts(literal.Content.ToString());
            if (parts.Count == 1 && !parts[0].IsEmoji)
            {
                continue;
            }

            Inline last = literal;
            foreach (var (text, isEmoji) in parts)
            {
                Inline part = isEmoji
                    ? new EmojiTextInline(text) { Span = literal.Span }
                    : new LiteralInline(text) { Span = literal.Span };
                last.InsertAfter(part);
                last = part;
            }

            literal.Remove();
        }
    }
}

/// <summary>Emoji asking for emoji presentation, drawn in <c>Font.Emoji</c> (see <see cref="EmojiPresentationExtension"/>).</summary>
public sealed class EmojiTextInline(string text) : LeafInline
{
    /// <summary>The emoji as written.</summary>
    public string Text { get; } = text;

    public override string ToString() => Text;
}
