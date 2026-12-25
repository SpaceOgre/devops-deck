using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>The words of a diagram: as they are shown, and made comparable between the text and its drawing.</summary>
internal static partial class DiagramText
{
    // Stand for "<" and ">" of a type on the way through the drawing library, which reads those itself. No text may have them.
    private const char Opens = '\uE000';
    private const char Closes = '\uE001';

    /// <summary>Whether a text has a character that means something else here.</summary>
    public static bool HasOwnMarks(string text) => text.AsSpan().IndexOfAny(Opens, Closes) >= 0;

    /// <summary>What the drawing library wrote, as it is shown: "&amp;lt;" is read once, as a character and never as HTML.</summary>
    public static string Shown(string drawn) => Read(drawn).Replace(Opens, '<').Replace(Closes, '>');

    /// <summary>Words of the drawing to compare: a line may be broken anywhere in it, so without white space.</summary>
    public static string Drawn(string words) => Close(Shown(words));

    /// <summary>Words of the text to compare. Throws for what is no plain text: an HTML tag, an icon's name, a formula.</summary>
    public static string Said(string words)
    {
        var plain = Tag().Replace(words, string.Empty);
        return Raw().IsMatch(plain) ? throw new DiagramNotDrawnException("The app would leave out a part of it.") : Drawn(plain);
    }

    /// <summary>The words as they are shown, a line for each "&lt;br&gt;". A space that keeps two words together stays.</summary>
    public static IEnumerable<string> Lines(string words) => Break().Split(words).Select(l => string.Join(' ', Shown(Tag().Replace(l, string.Empty)).Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)));

    /// <summary>Shown words in the form the drawing library writes them: <see cref="Shown"/> gives them back.</summary>
    public static string Written(string shown) => shown.Replace("&", "&amp;", StringComparison.Ordinal).Replace("#", "&#35;", StringComparison.Ordinal);

    /// <summary>With a space for each "&lt;br&gt;": the library writes it out in a class diagram's note, and breaks the lines itself.</summary>
    public static string OnOneLine(string words) => Break().Replace(words, " ");

    /// <summary>
    /// A class's member with "List~List~int~~" written as code writes it, or null when a "~" is not around a type. The one
    /// in front of a member means "package" and stays.
    /// </summary>
    public static string? Generic(string member)
    {
        var written = new StringBuilder(member.Length);
        var depth = 0;
        for (var i = 0; i < member.Length; i++)
        {
            var c = member[i];
            if (c == '~' && i > 0)
            {
                var isOpening = char.IsLetterOrDigit(member[i - 1]) && i + 1 < member.Length && char.IsLetter(member[i + 1]);
                depth += isOpening ? 1 : -1;
                if (depth < 0)
                {
                    return null;
                }

                written.Append(isOpening ? Opens : Closes);
            }
            else if (c == ' ' && depth > 0)
            {
                // The library ends a type at a space.
                if (member[i - 1] is not (',' or ' '))
                {
                    return null;
                }
            }
            else
            {
                written.Append(c);
            }
        }

        return depth == 0 ? written.ToString() : null;
    }

    private static string Close(string words)
    {
        var letters = new StringBuilder(words.Length);
        foreach (var c in words)
        {
            if (!char.IsWhiteSpace(c))
            {
                letters.Append(c);
            }
        }

        return letters.ToString();
    }

    // Mermaid writes "#35;" and "#lt;", HTML "&#35;" and "&lt;". One that is not known stays as it is written.
    private static string Read(string words) => Entity().Replace(words, m =>
    {
        var name = m.Groups["name"].Value;
        var entity = $"&{(char.IsAsciiDigit(name[0]) ? "#" : string.Empty)}{name};";
        var read = WebUtility.HtmlDecode(entity);
        return read == entity ? m.Value : read.Length == 1 && char.IsControl(read[0]) ? " " : read;
    });

    [GeneratedRegex(@"</?(?:br|b|i|em|strong|u|s|sub|sup|small)\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Break();

    [GeneratedRegex(@"<\w+\s[^>]*=|</\w|\$\$|\bfa[a-z]?:fa-", RegexOptions.CultureInvariant)]
    private static partial Regex Raw();

    /// <summary>A character's name: its semicolon ends no statement.</summary>
    [GeneratedRegex(@"[#&](?<name>#?\w{1,8});", RegexOptions.CultureInvariant)]
    public static partial Regex Entity();
}
