using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.Phone.Search;

/// <summary>The line of text under something a search found, and the words under them all.</summary>
internal static class HitText
{
    /// <summary>The line as a phone has room for it: when the first word is far in it, it begins a little before that word.</summary>
    internal static (string? Line, IReadOnlyList<CharRange> Marked) Near(string? line, IReadOnlyList<CharRange> marked)
    {
        const int Far = 24;
        const int Before = 8;
        if (line is null || marked is not [var first, ..] || first.Start <= Far)
        {
            return (line, marked);
        }

        // Never in the middle of a character of two halves.
        var cut = first.Start - Before;
        cut = char.IsLowSurrogate(line[cut]) ? cut + 1 : cut;
        return ("\u2026" + line[cut..], [.. marked.Select(m => m with { Start = m.Start - cut + 1 })]);
    }

    /// <summary>What to say under <paramref name="shown"/> results, or instead of them.</summary>
    internal static string? WordsFor(string none, int total, int received, int shown, bool hasMore) =>
        shown == 0 ? none
        : hasMore || total <= received ? null
        : string.Create(CultureInfo.InvariantCulture, $"The first {shown} of {total} are shown.");
}
