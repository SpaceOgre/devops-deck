namespace DevOpsDeck.Phone.Reading;

/// <summary>Numbers of pull requests in a text that breaks over lines.</summary>
public static class NumberText
{
    // No line breaks here, and nothing is drawn (U+2060).
    private const char WordJoiner = '\u2060';

    /// <summary><paramref name="text"/> with each <c>!4821</c> kept on one line.</summary>
    public static string KeepTogether(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.Select((c, i) => c == '!' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]) ? $"!{WordJoiner}" : c.ToString()));
    }
}
