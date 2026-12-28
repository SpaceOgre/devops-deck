using System.Globalization;

namespace DevOpsDeck.Phone.Connection;

/// <summary>
/// The two letters on a project's button: the first ones of its name's first two parts ("Sample Project": SP), or the first two of a name
/// with one ("Billing": BI). No two projects of the phone have the same.
/// </summary>
internal static class ProjectLetters
{
    /// <param name="name">The project's name.</param>
    /// <param name="taken">What the other projects have.</param>
    internal static string Of(string name, IReadOnlyCollection<string> taken)
    {
        var parts = PartsOf(name);
        var signs = parts.SelectMany(p => p).ToList();
        if (signs.Count == 0)
        {
            signs = ["?"];
        }

        // As it is said: then the first with each other one of the name, and then with a number.
        var first = signs[0];
        IEnumerable<string> wanted =
        [
            parts.Count > 1 ? first + parts[1][0] : string.Concat(signs.Take(2)),
            .. parts.Skip(2).Select(p => first + p[0]),
            .. signs.Skip(1).Select(s => first + s),
            .. Enumerable.Range(2, 8).Select(n => first + n.ToString(CultureInfo.InvariantCulture)),
        ];
        return wanted.First(w => !taken.Contains(w));
    }

    // Letters and digits as a person sees them, in capitals: a name can be in any script. "PortalTeam" has two parts, as "portal-team" has.
    private static List<List<string>> PartsOf(string name)
    {
        List<List<string>> parts = [];
        var isIn = false;
        var wasSmall = false;
        for (var signs = StringInfo.GetTextElementEnumerator(name); signs.MoveNext();)
        {
            var sign = signs.GetTextElement();
            if (!IsWord(sign))
            {
                (isIn, wasSmall) = (false, false);
                continue;
            }

            if (!isIn || wasSmall && char.IsUpper(sign, 0))
            {
                parts.Add([]);
            }

            parts[^1].Add(sign.ToUpperInvariant());
            (isIn, wasSmall) = (true, char.IsLower(sign, 0));
        }

        return parts;
    }

    private static bool IsWord(string sign) => char.IsLetterOrDigit(sign, 0);
}
