using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>A mark being typed: where it is, what follows it up to the caret, and which it is (<c>@</c>, <c>#</c> or <c>!</c>).</summary>
public readonly record struct MentionTrigger(int At, string Query, char Mark = '@')
{
    /// <summary>What a <c>#</c> or <c>!</c> names; null for a person.</summary>
    public MentionKind? Kind => Mark switch
    {
        '#' => MentionKind.WorkItem,
        '!' => MentionKind.PullRequest,
        _ => null,
    };
}

/// <summary>
/// Where a mention can be typed in the Markdown of a message. Whether that place is code is asked of the parser the
/// preview renders with. No Avalonia types.
/// </summary>
public static class MentionSyntax
{
    /// <summary>The longest text after an <c>@</c> still read as a name being typed.</summary>
    public const int MaxQuery = 60;

    /// <summary>The marks of a message that suggests work items and pull requests too.</summary>
    public const string AllMarks = "@#!";

    private const string Openers = "([{<";

    // As long as an id can be, so that no digit after it makes another number of it.
    private const int ProbeId = 999_999_937;

    /// <summary>
    /// The mention being typed at <paramref name="caret"/>: the nearest <c>@</c> before it on the same line, at the
    /// start of the text or after white space or an opening bracket, outside code, with no space right after it. With
    /// <c>#</c> and <c>!</c> among <paramref name="marks"/> also those, by the same rules and with a letter or a digit
    /// right after them: not <c>## </c>, <c>![</c> or the end of a sentence, which are read over. None in the address of a
    /// link that is being typed (<c>[text](#part</c>).
    /// </summary>
    public static MentionTrigger? Find(string text, int caret, string marks = "@")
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

            if (!marks.Contains(text[i], StringComparison.Ordinal))
            {
                continue;
            }

            var isOpen = i == 0 || char.IsWhiteSpace(text[i - 1]) || Openers.Contains(text[i - 1], StringComparison.Ordinal);
            var trigger = new MentionTrigger(i, text[(i + 1)..caret], text[i]);
            if (trigger.Kind is null)
            {
                return !isOpen || (trigger.Query.Length > 0 && char.IsWhiteSpace(trigger.Query[0])) || IsInAddress(text, i) || IsInCode(text, trigger, caret) ? null : trigger;
            }

            // Not one of a number or a title: a sentence's end, a heading. What is before it may still be a name.
            if (isOpen && (trigger.Query.Length == 0 || char.IsLetterOrDigit(trigger.Query[0])))
            {
                return IsInAddress(text, i) || IsInCode(text, trigger, caret) ? null : trigger;
            }
        }

        return null;
    }

    // Whether it begins a link's address. The parser cannot say: without its closing bracket there is no link yet.
    private static bool IsInAddress(string text, int at)
    {
        var before = text.AsSpan(0, at).TrimEnd(" \t<");
        return before.EndsWith("](", StringComparison.Ordinal);
    }

    // Whether a mention put where the typed one stands would not show as one (code, a link's text, a comment), or a
    // code span is being typed before it (a backtick the parser left as a character).
    private static bool IsInCode(string text, MentionTrigger typed, int caret)
    {
        var probe = new Guid(1, 0x7072, 0x6f62, 0, 0, 0, 0, 0, 0, 0, 1);
        var end = caret;
        while (typed.Kind is not null && end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
        {
            end++;
        }

        var written = typed.Kind is { } kind ? MarkdownMentions.Written(kind, ProbeId) : MarkdownMentions.Written(probe);
        var marked = string.Concat(text.AsSpan(0, typed.At), written, text.AsSpan(end));
        try
        {
            var mention = Markdig.Markdown.Parse(MarkdownText.Prepare(marked), MarkdownText.Pipeline)
                .Descendants<LeafInline>()
                .FirstOrDefault(m => m is PersonMentionInline person ? person.Id == probe : m is MentionInline { Id: ProbeId } item && item.Kind == typed.Kind);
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
