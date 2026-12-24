namespace DevOpsDeck.App.Features.GitTags;

/// <summary>
/// The tags of the same kind as a new one, by their names alone: what they started is most likely what it starts. No
/// convention is known here, so a kind is what a name begins with before its first digit (<c>v</c>, <c>web-</c>,
/// <c>release/</c>), or, without a digit, up to its last separator.
/// </summary>
public static class TagsAlike
{
    private static readonly char[] _separators = ['/', '-', '_', '.'];

    /// <summary>What <paramref name="name"/> begins with, that its kind has in common.</summary>
    public static string Beginning(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var digit = name.AsSpan().IndexOfAnyInRange('0', '9');
        return digit >= 0 ? name[..digit] : name.LastIndexOfAny(_separators) is >= 0 and var at ? name[..(at + 1)] : name;
    }

    /// <summary>Those of <paramref name="tags"/> of the same kind as <paramref name="name"/>, the highest number first; not itself.</summary>
    public static IReadOnlyList<string> Of(string name, IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var beginning = Beginning(name);
        return [.. tags
            .Where(t => !string.Equals(t, name, StringComparison.OrdinalIgnoreCase) && string.Equals(Beginning(t), beginning, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t, Comparer<string>.Create(Compare))];
    }

    // As text, but a number by its value: v2.10.0 is after v2.9.0.
    private static int Compare(string? left, string? right)
    {
        var (a, b) = (left ?? string.Empty, right ?? string.Empty);
        var (i, j) = (0, 0);
        while (i < a.Length && j < b.Length)
        {
            var (x, y) = (Part(a, i), Part(b, j));
            var order = char.IsAsciiDigit(x[0]) && char.IsAsciiDigit(y[0]) ? CompareNumbers(x, y) : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            if (order != 0)
            {
                return order;
            }

            (i, j) = (i + x.Length, j + y.Length);
        }

        return (a.Length - i).CompareTo(b.Length - j);
    }

    // The digits from there, or what is not a digit.
    private static string Part(string text, int from)
    {
        var end = from + 1;
        while (end < text.Length && char.IsAsciiDigit(text[end]) == char.IsAsciiDigit(text[from]))
        {
            end++;
        }

        return text[from..end];
    }

    private static int CompareNumbers(string left, string right)
    {
        var (x, y) = (left.TrimStart('0'), right.TrimStart('0'));
        return x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
    }
}
