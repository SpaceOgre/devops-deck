using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.About;

/// <summary>One part of the licences: the app's own, or one heading of the notices with the packages under it.</summary>
/// <param name="Title">"DevOpsDeck", "Avalonia", …</param>
/// <param name="Packages">"Avalonia 12.2.1 · MIT", one a package; empty where none is named.</param>
/// <param name="Texts">What it says and the licence texts, in pieces short enough to be drawn one at a time.</param>
public sealed record LicenceSection(string Title, IReadOnlyList<string> Packages, IReadOnlyList<string> Texts);

/// <summary>
/// The app's LICENSE and its third-party notices as plain text in pieces, for the two apps' licence views. The notices are
/// long (300 KB), so a view draws the pieces it shows, not the whole. Links in them are plain text.
/// </summary>
public static partial class LicenceText
{
    /// <summary>The embedded resources' names, in both apps.</summary>
    public const string LicenceResource = "licences/LICENSE";

    public const string NoticesResource = "licences/THIRD-PARTY-NOTICES.md";

    /// <summary>The most lines in one piece: about what a tall window shows.</summary>
    public const int PieceLines = 30;

    private const string Fence = "~~~~";

    // The shortest line that was broken because it was full: licences break between 65 and 80 characters.
    private const int Full = 55;

    /// <summary>What <paramref name="app"/> carries (its embedded LICENSE and notices), read when asked for.</summary>
    public static IReadOnlyList<LicenceSection> Of(Assembly app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return Read(Text(app, LicenceResource), Text(app, NoticesResource));
    }

    public static IReadOnlyList<LicenceSection> Read(string licence, string notices)
    {
        ArgumentNullException.ThrowIfNull(licence);
        ArgumentNullException.ThrowIfNull(notices);
        var lines = notices.ReplaceLineEndings("\n").Split('\n');

        // The table's rows, by the heading each names in its last cell.
        var packages = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var line in lines.SkipWhile(l => !l.StartsWith("|---", StringComparison.Ordinal)).Skip(1).TakeWhile(l => l.StartsWith('|')))
        {
            var cells = line.Trim('|', ' ').Split(" | ");
            if (cells.Length == 4)
            {
                var title = Plain(cells[3]);
                if (!packages.TryGetValue(title, out var list))
                {
                    packages[title] = list = [];
                }

                list.Add($"{cells[0]} {cells[1]} · {cells[2]}");
            }
        }

        List<LicenceSection> sections = [new(AboutWords.Name, [], Pieces(Joined(licence.ReplaceLineEndings("\n").Split('\n'))))];
        string? heading = null;
        List<string> body = [];
        List<string>? fenced = null;
        foreach (var line in lines)
        {
            if (line.StartsWith(Fence, StringComparison.Ordinal))
            {
                // Each fence is a text of its own: a blank line keeps two of them apart.
                body.Add(string.Empty);
                if (fenced is null)
                {
                    fenced = [];
                }
                else
                {
                    body.AddRange(Joined(fenced));
                    fenced = null;
                }
            }
            else if (fenced is null && line.StartsWith("## ", StringComparison.Ordinal))
            {
                End();
                heading = line[3..];
                body = [];
            }
            else if (fenced is null)
            {
                body.Add(Plain(line));
            }
            else
            {
                fenced.Add(line);
            }
        }

        End();
        return sections;

        void End()
        {
            if (heading is not null)
            {
                sections.Add(new(heading, packages.GetValueOrDefault(heading) ?? [], Pieces(body)));
            }
        }
    }

    // A licence text is broken at a width that no pane or phone has, and breaks again where it wraps. A line that is full is
    // joined with the next one of the same indentation: only spaces take the place of line breaks, no word changes. Short
    // lines (a copyright, a heading), lists and rules stay as they are.
    private static List<string> Joined(IReadOnlyList<string> lines)
    {
        List<string> joined = [];
        var previous = string.Empty;
        foreach (var line in lines)
        {
            if (joined.Count > 0 && previous.TrimEnd().Length >= Full && Continues(previous, line))
            {
                joined[^1] = $"{joined[^1].TrimEnd()} {line.Trim()}";
            }
            else
            {
                joined.Add(line);
            }

            previous = line;
        }

        return joined;

        static bool Continues(string before, string line) =>
            !string.IsNullOrWhiteSpace(line)
            && Indentation(before) == Indentation(line)
            && !ListOrRule().IsMatch(line)
            && !ListOrRule().IsMatch(before.TrimEnd()[^1..]);

        static int Indentation(string line) => line.Length - line.TrimStart().Length;
    }

    // Cut at a blank line where there is one in the second half of a piece, else where the piece is full.
    private static List<string> Pieces(IReadOnlyList<string> lines)
    {
        List<string> pieces = [];
        var piece = new List<string>(PieceLines);
        foreach (var line in lines)
        {
            var isBlank = string.IsNullOrWhiteSpace(line);
            if (piece.Count >= PieceLines || isBlank && piece.Count >= PieceLines / 2)
            {
                Take();
            }

            if (piece.Count > 0 || !isBlank)
            {
                piece.Add(line);
            }
        }

        Take();
        return pieces;

        void Take()
        {
            var text = new StringBuilder().AppendJoin('\n', piece).ToString().TrimEnd();
            if (text.Length > 0)
            {
                pieces.Add(text);
            }

            piece.Clear();
        }
    }

    // The notices' own words (never a licence text) without Markdown's marks: a link is its words.
    private static string Plain(string line) => Link().Replace(line, "$1").Replace("`", string.Empty, StringComparison.Ordinal);

    // A bullet, a number or letter of a list, or a line of signs.
    [GeneratedRegex(@"^\s*([-*•+]\s|\(?([0-9]{1,2}|[a-z]|[ivx]{1,4})[.)]\s|[-=_*~#]{3,})")]
    private static partial Regex ListOrRule();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    private static string Text(Assembly app, string resource)
    {
        using var stream = app.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The app holds no {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
