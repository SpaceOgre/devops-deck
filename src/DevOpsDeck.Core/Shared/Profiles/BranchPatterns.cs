using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// The branches a deploy mode allows (<see cref="DeployMode.Branches"/>): short branch names (<c>main</c>) in which
/// <c>*</c> stands for any text, <c>/</c> included (<c>feature/*</c>). Case counts, as in Git. A branch name comes from
/// Azure DevOps or the keyboard and is only ever matched as plain text: nothing in it is a pattern, and a match takes at
/// most the two lengths multiplied, whatever they hold.
/// </summary>
public static class BranchPatterns
{
    /// <summary>What a pattern uses for "any text".</summary>
    public const char Any = '*';

    // What Git refuses in a ref name, besides white space and control characters.
    private const string Refused = "~^:?[\\*";

    // Characters that show as nothing, or as a gap, though Unicode calls them letters, marks or symbols: the joiners and
    // vowels without a shape, the Hangul fillers, the empty Braille cell and the musical null note head.
    private static readonly HashSet<int> _blank = [0x034F, 0x115F, 0x1160, 0x17B4, 0x17B5, 0x2800, 0x3164, 0xFFA0, 0x1D159];

    /// <summary>Whether one of <paramref name="patterns"/> allows the branch <paramref name="name"/> (its short name).</summary>
    public static bool Allows(IReadOnlyList<string>? patterns, string? name) =>
        IsBranchName(name) && (patterns ?? []).Any(p => Problem(p) is null && Matches(p, name!));

    /// <summary>
    /// Whether <paramref name="name"/> can be a branch's short name: what Git allows, near enough to keep out what no branch is
    /// called (<c>*</c>, white space, <c>..</c>). Git allows characters that cannot be seen (those that turn the writing
    /// direction, blank letters, variation selectors) and text that is no valid Unicode; the app does not, since such a name
    /// would not read as what it is.
    /// </summary>
    public static bool IsBranchName(string? name) =>
        name is { Length: > 0 }
        && !name.EnumerateRunes().Any(IsRefused)
        && !name.Contains("..", StringComparison.Ordinal)
        && !name.Contains("//", StringComparison.Ordinal)
        && !name.Contains("@{", StringComparison.Ordinal)
        && !name.StartsWith('/')
        && !name.EndsWith('/');

    // By rune, not by char: a character beyond U+FFFF has a category of its own. Half of a pair, or a byte that was no text,
    // reads as the replacement character.
    private static bool IsRefused(Rune rune) =>
        Rune.IsWhiteSpace(rune)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
        || rune == Rune.ReplacementChar
        || _blank.Contains(rune.Value)
        || rune.Value is (>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0000 and <= 0xE0FFF)
        || (rune.IsAscii && Refused.Contains((char)rune.Value, StringComparison.Ordinal));

    /// <summary>Whether <paramref name="pattern"/> allows every branch: nothing but <c>*</c>.</summary>
    public static bool IsEveryBranch(string? pattern) => pattern is { Length: > 0 } && pattern.All(c => c == Any);

    /// <summary>Why <paramref name="pattern"/> cannot be an allowed branch, in words that follow it, or null.</summary>
    public static string? Problem(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return "is empty: write a branch, such as main or feature/*";
        }

        if (pattern.StartsWith("refs/", StringComparison.OrdinalIgnoreCase))
        {
            return "is a full ref: write the branch's name alone, such as main or feature/*";
        }

        return IsBranchName(pattern.Replace(Any, 'x'))
            ? null
            : "cannot be a branch's name: write one such as main, or feature/* for every branch that starts so";
    }

    /// <summary>
    /// What every branch the patterns allow starts with, for reading only those: the text before each pattern's first
    /// <c>*</c>, without those another one covers (<c>release/</c> covers <c>release/2</c>). One empty text: every branch.
    /// </summary>
    public static IReadOnlyList<string> Prefixes(IReadOnlyList<string>? patterns)
    {
        var all = (patterns ?? [])
            .Where(p => Problem(p) is null)
            .Select(p => p.IndexOf(Any, StringComparison.Ordinal) is >= 0 and var star ? p[..star] : p)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return [.. all.Where(p => !all.Any(o => o.Length < p.Length && p.StartsWith(o, StringComparison.Ordinal)))];
    }

    // The usual two-pointer match: on a mismatch, the last * takes one character more.
    private static bool Matches(string pattern, string name)
    {
        int p = 0, n = 0, star = -1, from = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == Any)
            {
                star = p++;
                from = n;
            }
            else if (p < pattern.Length && pattern[p] == name[n])
            {
                p++;
                n++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                n = ++from;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == Any)
        {
            p++;
        }

        return p == pattern.Length;
    }
}
