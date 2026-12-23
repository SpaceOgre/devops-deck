using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Shared.Design.TextFind;

/// <summary>
/// The matching word: the identifier under the caret or selected, and where else it appears. An identifier is a run of
/// letters, digits, combining marks and underscores (any script: <c>größe</c>, <c>naïve</c>, <c>π_r</c>; a letter outside
/// the Basic Multilingual Plane counts as one), at least <see cref="MinLength"/> characters long. Occurrences are whole
/// words, compared ordinally, so case counts (<c>value</c> is not <c>Value</c>). Whitespace, punctuation and a selection
/// over more than one word or line give no word. Pure; tests call it.
/// </summary>
public static class WordMatch
{
    /// <summary>The shortest word that is highlighted: one letter would mark half the file.</summary>
    public const int MinLength = 2;

    /// <summary>Whether the character at <paramref name="index"/> is part of an identifier (a surrogate pair counts by its letter).</summary>
    public static bool IsWordChar(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (index < 0 || index >= text.Length)
        {
            return false;
        }

        var c = text[index];
        if (char.IsHighSurrogate(c))
        {
            return index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) && IsWordRune(new Rune(c, text[index + 1]));
        }

        if (char.IsLowSurrogate(c))
        {
            return index > 0 && char.IsHighSurrogate(text[index - 1]) && IsWordRune(new Rune(text[index - 1], c));
        }

        return c == '_' || IsWordRune(new Rune(c));
    }

    /// <summary>
    /// The identifier the caret at <paramref name="column"/> is in or right after (between two characters: the one on its
    /// left counts when the one on its right is not part of a word), or null.
    /// </summary>
    public static string? WordAt(string line, int column)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (column < 0 || column > line.Length)
        {
            return null;
        }

        var at = IsWordChar(line, column) ? column : IsWordChar(line, column - 1) ? column - 1 : -1;
        if (at < 0)
        {
            return null;
        }

        var start = at;
        while (IsWordChar(line, start - 1))
        {
            start--;
        }

        var end = at + 1;
        while (IsWordChar(line, end))
        {
            end++;
        }

        return end - start >= MinLength ? line[start..end] : null;
    }

    /// <summary>The selected text when it is exactly one identifier (one line, nothing else in it), else null.</summary>
    public static string? WordOf(string? selected)
    {
        if (selected is null || selected.Length < MinLength)
        {
            return null;
        }

        for (var i = 0; i < selected.Length; i++)
        {
            if (!IsWordChar(selected, i))
            {
                return null;
            }
        }

        return selected;
    }

    /// <summary>Adds every whole-word, case-sensitive place of <paramref name="word"/> in <paramref name="line"/> to <paramref name="into"/>.</summary>
    public static void FindIn(string line, string word, List<CharRange> into, int max = TextSearch.MaxMatches)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(into);
        if (word.Length == 0)
        {
            return;
        }

        var at = 0;
        while (at <= line.Length - word.Length && into.Count < max)
        {
            var found = line.IndexOf(word, at, StringComparison.Ordinal);
            if (found < 0)
            {
                return;
            }

            if (!IsWordChar(line, found - 1) && !IsWordChar(line, found + word.Length))
            {
                into.Add(new CharRange(found, word.Length));
            }

            at = found + word.Length;
        }
    }

    private static bool IsWordRune(Rune rune) =>
        Rune.IsLetterOrDigit(rune)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation;
}
