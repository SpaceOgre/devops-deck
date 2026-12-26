using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.Phone;

/// <summary>
/// How a work item or pull request named in a text (<c>#4102</c>, <c>!4817</c>) sits in its line: what is written right
/// after it stays with it, and what gives way when the line is short.
/// </summary>
public static class MentionLine
{
    private const string Closing = ".,;:!?)]}…”»\"";

    /// <summary>The marks right after <paramref name="mention"/>, which would begin the next line without it: <c>).</c>; often none.</summary>
    public static string After(MentionInline mention)
    {
        ArgumentNullException.ThrowIfNull(mention);
        return string.Concat(Pieces(mention).Select(p => p.Literal.Content.ToString()[..p.Length]));
    }

    /// <summary>
    /// How many characters at the start of <paramref name="literal"/> are drawn with the mention before it, and so not
    /// again. None when that mention stays as written.
    /// </summary>
    public static int DrawnBefore(LiteralInline literal, Func<MentionInline, bool> isLink)
    {
        ArgumentNullException.ThrowIfNull(literal);
        ArgumentNullException.ThrowIfNull(isLink);
        var before = Previous(literal);
        while (before is LiteralInline { Content: var text } && Marks(text.ToString()) == text.Length)
        {
            before = Previous(before);
        }

        return before is MentionInline mention && isLink(mention)
            ? Pieces(mention).FirstOrDefault(p => ReferenceEquals(p.Literal, literal)).Length
            : 0;
    }

    /// <summary>
    /// How wide the title and the state are in <paramref name="room"/>, what they have together. The title gives way first,
    /// down to <paramref name="least"/>; then the state does.
    /// </summary>
    public static (double Title, double State) Share(double room, double title, double state, double least)
    {
        room = Math.Max(0, room);
        var shownState = Math.Min(state, Math.Max(0, room - Math.Min(title, least)));
        return (Math.Min(title, room - shownState), shownState);
    }

    // A mark that was escaped is a literal of its own, so there can be several.
    private static IEnumerable<(LiteralInline Literal, int Length)> Pieces(MentionInline mention)
    {
        var next = Next(mention);
        while (next is LiteralInline literal)
        {
            var text = literal.Content.ToString();
            var marks = Marks(text);
            if (marks > 0)
            {
                yield return (literal, marks);
            }

            if (marks < text.Length)
            {
                yield break;
            }

            next = Next(literal);
        }
    }

    private static int Marks(string text) => text.TakeWhile(c => Closing.Contains(c, StringComparison.Ordinal)).Count();

    // What is read next, also out of bold, italic or colour. Never into it: a mark cannot open either right after a number.
    private static Inline? Next(Inline inline)
    {
        while (inline.NextSibling is null && inline.Parent is { } outer and (EmphasisInline or ColourSpanInline))
        {
            inline = outer;
        }

        return inline.NextSibling;
    }

    private static Inline? Previous(Inline inline)
    {
        while (inline.PreviousSibling is null && inline.Parent is { } outer and (EmphasisInline or ColourSpanInline))
        {
            inline = outer;
        }

        var previous = inline.PreviousSibling;
        while (previous is ContainerInline { LastChild: { } last } and (EmphasisInline or ColourSpanInline))
        {
            previous = last;
        }

        return previous;
    }
}
