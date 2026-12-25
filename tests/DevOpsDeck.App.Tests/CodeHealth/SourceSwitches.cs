using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// Finds, by reading C# source, the switches that pick by an enum and have an arm that takes whatever is left: such a
/// switch says nothing when the enum gets another member. It reads no more of the language than that needs.
/// </summary>
internal static partial class SourceSwitches
{
    /// <summary>The enums declared in <paramref name="code"/>, each with its members' names.</summary>
    public static IEnumerable<(string Name, IReadOnlyList<string> Members)> Enums(string code) =>
        EnumDeclaration().Matches(Code(code)).Select(m => (
            m.Groups["name"].Value,
            (IReadOnlyList<string>)[.. Split(Attribute().Replace(m.Groups["body"].Value, string.Empty))
                .Select(part => part.Split('=')[0].Trim())
                .Where(part => part.Length > 0)]));

    /// <summary>
    /// How many switches in <paramref name="code"/> name a member of one of <paramref name="enums"/> and also have an arm
    /// for the rest: a switch expression with <c>_</c> or <c>var x</c>, or a statement whose <c>default:</c> does not throw.
    /// </summary>
    public static int CountWithRest(string code, IReadOnlyDictionary<string, HashSet<string>> enums)
    {
        var text = Code(code);
        bool Names(string pattern) =>
            MemberAccess().Matches(pattern).Any(m => enums.TryGetValue(m.Groups["type"].Value, out var members) && members.Contains(m.Groups["member"].Value));

        var expressions = SwitchExpression().Matches(text).Count(m =>
        {
            var patterns = Split(Block(text, m.Index + m.Length - 1)).Select(Pattern).OfType<string>().ToList();
            return patterns.Any(p => Rest().IsMatch(p)) && patterns.Any(Names);
        });

        var statements = SwitchStatement().Matches(text).Count(m =>
        {
            var open = text.IndexOf('{', Closing(text, m.Index + m.Length - 1));
            if (open < 0)
            {
                return false;
            }

            var block = Block(text, open);
            var labels = TopLevel(block, Label()).ToList();
            return labels.Any(l => l.Value.StartsWith("case", StringComparison.Ordinal) && Names(l.Value))
                && labels.Any(l => l.Value.StartsWith("default", StringComparison.Ordinal) && !block[(l.Index + l.Length)..].TrimStart(' ', '\n', '{').StartsWith("throw ", StringComparison.Ordinal));
        });

        return expressions + statements;
    }

    // An arm's pattern: what is before its arrow.
    private static string? Pattern(string arm)
    {
        var depth = 0;
        for (var i = 0; i < arm.Length - 1; i++)
        {
            depth += Depth(arm[i]);
            if (depth == 0 && arm[i] == '=' && arm[i + 1] == '>')
            {
                return arm[..i].Trim();
            }
        }

        return null;
    }

    private static int Depth(char c) => c is '(' or '[' or '{' ? 1 : c is ')' or ']' or '}' ? -1 : 0;

    // The parts of a list, split at the commas that are in no brackets.
    private static IEnumerable<string> Split(string list)
    {
        var (depth, start) = (0, 0);
        for (var i = 0; i < list.Length; i++)
        {
            depth += Depth(list[i]);
            if (depth == 0 && list[i] == ',')
            {
                yield return list[start..i];
                start = i + 1;
            }
        }

        yield return list[start..];
    }

    // The bracket that closes the one at open.
    private static int Closing(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            depth += Depth(text[i]);
            if (depth == 0)
            {
                return i;
            }
        }

        return text.Length - 1;
    }

    private static string Block(string text, int open) => text[(open + 1)..Closing(text, open)];

    // The matches that are not inside brackets of their own, so not those of a switch within this one.
    private static IEnumerable<Match> TopLevel(string block, Regex pattern)
    {
        var (depth, at) = (0, 0);
        foreach (Match match in pattern.Matches(block))
        {
            for (; at < match.Index; at++)
            {
                depth += Depth(block[at]);
            }

            if (depth == 0)
            {
                yield return match;
            }
        }
    }

    // The source without its comments and without the text of its strings and characters. What stands in an
    // interpolation's braces is code, and stays.
    private static string Code(string source)
    {
        var code = new StringBuilder(source.Length);
        Read(source, 0, code, untilBrace: false);
        return code.ToString();
    }

    // Copies code from at, up to the end, or up to the brace that closes an interpolation; returns where it stopped.
    private static int Read(string s, int at, StringBuilder code, bool untilBrace)
    {
        var braces = 0;
        while (at < s.Length)
        {
            var c = s[at];
            var next = at + 1 < s.Length ? s[at + 1] : '\0';
            if (c == '/' && next == '/')
            {
                var end = s.IndexOf('\n', at);
                at = end < 0 ? s.Length : end;
            }
            else if (c == '/' && next == '*')
            {
                var end = s.IndexOf("*/", at + 2, StringComparison.Ordinal);
                at = end < 0 ? s.Length : end + 2;
            }
            else if (c is '"' or '$' or '@' && Literal(s, at, code) is var after && after > at)
            {
                at = after;
            }
            else if (c == '\'')
            {
                for (at++; at < s.Length && s[at] != '\''; at++)
                {
                    at += s[at] == '\\' ? 1 : 0;
                }

                at++;
                code.Append("' '");
            }
            else
            {
                if (untilBrace && c == '}' && braces == 0)
                {
                    return at;
                }

                braces += c == '{' ? 1 : c == '}' ? -1 : 0;
                code.Append(c);
                at++;
            }
        }

        return at;
    }

    // A string that starts at at, of any kind: where it ends, or at when none starts there.
    private static int Literal(string s, int at, StringBuilder code)
    {
        var (i, dollars, verbatim) = (at, 0, false);
        for (; i < s.Length && s[i] is '$' or '@'; i++)
        {
            dollars += s[i] == '$' ? 1 : 0;
            verbatim |= s[i] == '@';
        }

        if (i >= s.Length || s[i] != '"')
        {
            return at;
        }

        var quotes = 1;
        while (i + quotes < s.Length && s[i + quotes] == '"')
        {
            quotes++;
        }

        code.Append("\"\"");

        // Raw: three quotes or more, closed by as many. Its holes are left out with its text.
        if (quotes >= 3)
        {
            var end = s.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
            return end < 0 ? s.Length : end + quotes;
        }

        for (i++; i < s.Length; i++)
        {
            if (!verbatim && s[i] == '\\')
            {
                i++;
            }
            else if (s[i] == '"')
            {
                if (!verbatim || i + 1 >= s.Length || s[i + 1] != '"')
                {
                    return i + 1;
                }

                i++;
            }
            else if (dollars > 0 && s[i] is '{')
            {
                if (i + 1 < s.Length && s[i + 1] == '{')
                {
                    i++;
                }
                else
                {
                    code.Append('(');
                    i = Read(s, i + 1, code, untilBrace: true);
                    code.Append(')');
                }
            }
        }

        return s.Length;
    }

    [GeneratedRegex(@"\benum\s+(?<name>\w+)\s*(:\s*\w+\s*)?\{(?<body>[^{}]*)\}")]
    private static partial Regex EnumDeclaration();

    [GeneratedRegex(@"\[[^\[\]]*\]")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"\b(?<type>\w+)\.(?<member>\w+)")]
    private static partial Regex MemberAccess();

    [GeneratedRegex(@"\bswitch\s*\{")]
    private static partial Regex SwitchExpression();

    [GeneratedRegex(@"\bswitch\s*\(")]
    private static partial Regex SwitchStatement();

    // _, (_, _), var x and (var a, var b): without a condition, whatever is left.
    [GeneratedRegex(@"^(_|var \w+|\(\s*(_|var \w+)(\s*,\s*(_|var \w+))*\s*\))$")]
    private static partial Regex Rest();

    [GeneratedRegex(@"\bcase\b[^:;]*:|\bdefault\s*:")]
    private static partial Regex Label();
}
