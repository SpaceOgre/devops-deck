using System.Globalization;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>Words of a diagram whose parts the app places itself, broken into lines.</summary>
/// <param name="Width">How wide the widest line is.</param>
internal sealed record BrokenWords(IReadOnlyList<string> Lines, double Width)
{
    /// <summary>
    /// Breaks words where the text does and where a line gets wider than <paramref name="most"/>: between two words, and in one
    /// only when it is too wide by itself.
    /// </summary>
    public static BrokenWords Of(string words, double most, double size, bool isBold)
    {
        var lines = DiagramText.Lines(words).SelectMany(l => Broken(l, most, size, isBold)).ToList();

        // Empty lines between two others are room the text asks for.
        while (lines is [.., { Length: 0 }])
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return new(lines, lines.Select(WidthOf).DefaultIfEmpty(0).Max());

        double WidthOf(string line) => DiagramPlaces.WidthOf(line, size, isBold);
    }

    private static IEnumerable<string> Broken(string line, double most, double size, bool isBold)
    {
        var space = DiagramPlaces.WidthOf(" ", size, isBold);
        var (start, end, width) = (0, 0, 0d);
        foreach (var (at, length, isAfterSpace) in Pieces(line, most, size, isBold))
        {
            var more = DiagramPlaces.WidthOf(line.Substring(at, length), size, isBold);
            if (end > start && width + (isAfterSpace ? space : 0) + more > most)
            {
                yield return line[start..end];
                (start, width) = (at, 0);
            }
            else if (isAfterSpace && end > start)
            {
                width += space;
            }

            (end, width) = (at + length, width + more);
        }

        yield return line[start..end];
    }

    // The words of a line; one that is too wide by itself in its letters, each with its marks.
    private static IEnumerable<(int At, int Length, bool IsAfterSpace)> Pieces(string line, double most, double size, bool isBold)
    {
        var at = 0;
        foreach (var word in line.Split(' '))
        {
            if (DiagramPlaces.WidthOf(word, size, isBold) <= most)
            {
                yield return (at, word.Length, at > 0);
            }
            else
            {
                var starts = StringInfo.ParseCombiningCharacters(word);
                foreach (var (i, start) in starts.Index())
                {
                    yield return (at + start, (i + 1 < starts.Length ? starts[i + 1] : word.Length) - start, at > 0 && i == 0);
                }
            }

            at += word.Length + 1;
        }
    }
}
