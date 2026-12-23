using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Shared.Design.TextFind;

/// <summary>
/// The find box's search, shared by the job log (<c>LogSearch</c>), the diff viewer (<c>DiffMatches</c>) and the phone's files: every
/// place a text appears in a line, ignoring case unless asked, at most <see cref="MaxMatches"/> in all; and the count
/// beside the box. Pure; tests call it.
/// </summary>
public static class TextSearch
{
    /// <summary>The most places a search finds; the count says "10000+" past it.</summary>
    public const int MaxMatches = 10_000;

    /// <summary>
    /// Adds every place <paramref name="query"/> appears in <paramref name="text"/> to <paramref name="into"/>, from the
    /// left, not overlapping, while <paramref name="into"/> holds fewer than <paramref name="max"/>; nothing for an empty
    /// query. Ordinal, so "ß" never matches "ss" and the places are the text's own characters.
    /// </summary>
    public static void FindIn(string text, string? query, bool matchCase, List<CharRange> into, int max = MaxMatches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(into);
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var at = 0;
        while (at <= text.Length - query.Length && into.Count < max)
        {
            var found = text.IndexOf(query, at, comparison);
            if (found < 0)
            {
                return;
            }

            into.Add(new CharRange(found, query.Length));
            at = found + query.Length;
        }
    }

    /// <summary>The count beside the find box: <c>3 of 12</c>, <c>12 matches</c> (none current yet), <c>No matches</c>, <c>1 of 10000+</c>; empty without a query.</summary>
    public static string CountText(int current, int count, bool hasQuery)
    {
        if (!hasQuery)
        {
            return string.Empty;
        }

        if (count == 0)
        {
            return "No matches";
        }

        var total = count.ToString(CultureInfo.InvariantCulture) + (count >= MaxMatches ? "+" : string.Empty);
        return current < 0
            ? $"{total} {(count == 1 ? "match" : "matches")}"
            : $"{(current + 1).ToString(CultureInfo.InvariantCulture)} of {total}";
    }
}
