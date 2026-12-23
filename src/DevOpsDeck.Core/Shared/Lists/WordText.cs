using System.Globalization;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>What a sentence writes the same way everywhere: names in a row, a count with its noun, a capital first letter.</summary>
public static class WordText
{
    /// <summary>
    /// Names in a sentence: <c>a</c>, <c>a and b</c>, <c>a, b and c</c> (<paramref name="last"/> stands before the last
    /// one); empty without any.
    /// </summary>
    public static string Join(IReadOnlyList<string> names, string last = "and")
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count switch
        {
            0 => string.Empty,
            1 => names[0],
            _ => $"{string.Join(", ", names.Take(names.Count - 1))} {last} {names[^1]}",
        };
    }

    /// <summary>A count with its noun: <c>1 target</c>, <c>3 targets</c>.</summary>
    public static string Count(int count, string noun) => Count(count, noun, noun + "s");

    /// <summary>A count with the noun's two forms: <c>1 repository</c>, <c>0 repositories</c>.</summary>
    public static string Count(int count, string one, string many) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";

    /// <summary>A text's first line, trimmed (a commit message's title); empty without any.</summary>
    public static string FirstLine(string? text)
    {
        var trimmed = (text ?? string.Empty).Trim();
        var end = trimmed.IndexOfAny(['\r', '\n']);
        return end < 0 ? trimmed : trimmed[..end].TrimEnd();
    }

    /// <summary>The text with a capital first letter; empty stays empty.</summary>
    public static string Capital(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
