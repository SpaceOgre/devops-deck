using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// A page's text on its way through a text box and back: a byte order mark and the line endings of what was not changed stay as
/// they were, so a save changes only what the person changed.
/// </summary>
public static class WikiContent
{
    private const char Mark = '\uFEFF';

    /// <summary>The text to type in: without a byte order mark, which a box would show as nothing and a cut could take away.</summary>
    public static string ToType(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return LineBreaks.Normalize(content.StartsWith(Mark) ? content[1..] : content);
    }

    /// <summary><paramref name="typed"/> as it is sent in place of <paramref name="before"/>.</summary>
    public static string ToSend(string typed, string before)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(before);
        var hasMark = before.StartsWith(Mark);
        var text = TextChanges.WithEndingsOf(typed, hasMark ? before[1..] : before);
        return hasMark ? Mark + text : text;
    }

    /// <summary>Whether two contents say the same: but for the byte order mark and how their lines end.</summary>
    public static bool AreSame(string a, string b) => string.Equals(ToType(a), ToType(b), StringComparison.Ordinal);
}
