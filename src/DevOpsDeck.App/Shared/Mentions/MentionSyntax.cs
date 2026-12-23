using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>An <c>@</c> being typed: where it is and what follows it up to the caret.</summary>
public readonly record struct MentionTrigger(int At, string Query);

/// <summary>
/// Where a mention can be typed in the Markdown of a message. Whether that place is code is asked of the parser the
/// preview renders with. No Avalonia types.
/// </summary>
public static class MentionSyntax
{
    /// <summary>The longest text after an <c>@</c> still read as a name being typed.</summary>
    public const int MaxQuery = 60;

    private const string Openers = "([{<";

    /// <summary>
    /// The mention being typed at <paramref name="caret"/>: the nearest <c>@</c> before it on the same line, at the
    /// start of the text or after white space or an opening bracket, outside code, with no space right after it.
    /// </summary>
    public static MentionTrigger? Find(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (caret <= 0 || caret > text.Length)
        {
            return null;
        }

        for (var i = caret - 1; i >= 0 && caret - i - 1 <= MaxQuery; i--)
        {
            if (text[i] is '\n' or '\r')
            {
                return null;
            }

            if (text[i] != '@')
            {
                continue;
            }

            if (i > 0 && !char.IsWhiteSpace(text[i - 1]) && !Openers.Contains(text[i - 1], StringComparison.Ordinal))
            {
                return null;
            }

            var query = text[(i + 1)..caret];
            return (query.Length > 0 && char.IsWhiteSpace(query[0])) || IsInCode(text, i, caret)
                ? null
                : new MentionTrigger(i, query);
        }

        return null;
    }

    // Whether a mention put where the typed one stands would not show as one (code, a link's text, a comment), or a
    // code span is being typed before it (a backtick the parser left as a character).
    private static bool IsInCode(string text, int at, int caret)
    {
        var probe = new Guid(1, 0x7072, 0x6f62, 0, 0, 0, 0, 0, 0, 0, 1);
        var marked = string.Concat(text.AsSpan(0, at), MarkdownMentions.Written(probe), text.AsSpan(caret));
        try
        {
            var mention = Markdig.Markdown.Parse(MarkdownText.Prepare(marked), MarkdownText.Pipeline)
                .Descendants<PersonMentionInline>()
                .FirstOrDefault(m => m.Id == probe);
            for (Inline? inline = mention; inline is not null; inline = inline.Parent)
            {
                for (var before = inline.PreviousSibling; before is not null; before = before.PreviousSibling)
                {
                    if (before is LiteralInline literal && literal.Content.ToString().Contains('`', StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return mention is null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return true;
        }
    }
}
