using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.Phone.Code;

/// <summary>What a code search looked for, and where it stands in a file that it found.</summary>
public static class CodeWords
{
    private static readonly char[] _between = [' ', '\t', '"', '(', ')', '*', '?', ',', ';', '{', '}', '[', ']'];

    /// <summary>
    /// The words of a search, the longest first: without the operators, and without the name of a filter
    /// (<c>class:Order</c> looks for <c>Order</c>; <c>path:src</c> and the like are not in the text at all).
    /// </summary>
    public static IReadOnlyList<string> In(string searched)
    {
        ArgumentNullException.ThrowIfNull(searched);
        return [.. searched.Split(_between, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("AND" or "OR" or "NOT"))
            .Select(w => w.Split(':', 2) is [var name, var value] ? IsPlace(name) ? string.Empty : value : w)
            .Where(w => w.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(w => w.Length)];
    }

    /// <summary>
    /// Where a hit is: at <paramref name="offset"/> when a searched word really stands there, else in the
    /// <paramref name="line"/> the answer named, else the first place of a searched word. Null when none is in the text.
    /// </summary>
    /// <returns>The word, and its line from 1.</returns>
    public static (string Word, int Line)? Find(DiffText text, IReadOnlyList<string> words, int? offset, int? line)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(words);
        if (offset is { } wanted)
        {
            var lineEnd = text.Endings == LineEndings.CrLf ? 2 : 1;
            var start = 0;
            for (var i = 0; i < text.Lines.Count && start <= wanted; start += text.Lines[i++].Length + lineEnd)
            {
                var at = wanted - start;
                if (at < text.Lines[i].Length && words.FirstOrDefault(w => string.Compare(text.Lines[i], at, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0) is { } there)
                {
                    return (there, i + 1);
                }
            }
        }

        if (line is { } named && named <= text.Lines.Count && words.FirstOrDefault(w => Has(text.Lines[named - 1], w)) is { } inLine)
        {
            return (inLine, named);
        }

        foreach (var word in words)
        {
            for (var i = 0; i < text.Lines.Count; i++)
            {
                if (Has(text.Lines[i], word))
                {
                    return (word, i + 1);
                }
            }
        }

        return null;
    }

    private static bool Has(string line, string word) => line.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static bool IsPlace(string filter) => filter.ToUpperInvariant() is "PATH" or "FILE" or "EXT" or "REPO" or "PROJ" or "BRANCH";
}
