using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A diagram's text, read before it is drawn. The drawing library leaves out what it does not know without saying so, which
/// is worse than no drawing. So a line is let through only when it is one of the statements known to be drawn right
/// (<see cref="DiagramStatements"/>), and what it says is noted (<see cref="Facts"/>), to be compared with the drawing.
/// A text is also too large here or not at all: the library is never given one that would keep it busy.
/// </summary>
internal sealed partial class DiagramSource
{
    private const int MaxLength = 20_000;
    private const int MaxLines = 400;
    private const int MaxLineLength = 1_000;
    private const string NoSetting = "a setting the app does not have";

    // What the app does another way than the text asks, by the group that catches it.
    private static readonly (string Group, string Sentence)[] _notFollowed =
    [
        ("look", "Its own colours are not used."),
        ("axis", "The axis is not written the way the text asks for."),
        ("comment", "The comments on its columns are left out."),
        ("unsaid", "The message of a commit that has a name is left out."),
        ("turned", "The names of commits are not turned."),
        ("parallel", "Commits stand in the order of the text, not beside each other."),
        ("inner", "A direction inside a group is not followed."),
    ];

    private readonly List<string> _lacks = [];
    private readonly DiagramSaid _said;

    private DiagramSource(string kind, DiagramSaid said)
    {
        Kind = kind;
        _said = said;
        Facts = said.Facts;
        Places = said.Places;
    }

    /// <summary>What it is, for people: "Flowchart".</summary>
    public string Kind { get; }

    public string? Title { get; private set; }

    /// <summary>What the drawing lacks or does another way, and does not show by itself, in sentences.</summary>
    public string? Lacks => _lacks.Count == 0 ? null : string.Join(' ', _lacks);

    /// <summary>All that the drawing must show, and nothing else.</summary>
    public DiagramFacts Facts { get; }

    /// <summary>What the places of it mean: what is in which group, and what comes after what.</summary>
    public DiagramFacts Places { get; }

    /// <summary>What is handed to the drawing library: without titles, comments, links and settings.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>The drawing of a kind the app places itself, or null for one the library places from <see cref="Text"/>.</summary>
    public XElement? Draw(DiagramColours colours, CancellationToken cancellationToken) => _said.Draw(colours, cancellationToken);

    /// <summary>How the days of a Gantt chart's axis are to be written, or null.</summary>
    public string? AxisFormat => _said.AxisFormat;

    /// <summary>The kind a text says it is, or null: also for one that is not drawn.</summary>
    public static string? KindOf(string text) =>
        HeaderLine(text) is { } header ? DiagramStatements.All.FirstOrDefault(k => k.Header.IsMatch(header.Split(';')[0].Trim()))?.Name : null;

    /// <summary>The line that says what kind it is, or null.</summary>
    public static string? HeaderLine(string text)
    {
        var lines = Lines(text);
        return lines.Skip(HeaderOf(lines) is var (start, end) && end > start ? end + 1 : 0).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("%%", StringComparison.Ordinal));
    }

    /// <summary>Reads a text; throws <see cref="DiagramNotDrawnException"/> with the reason when it is not one the app draws whole.</summary>
    public static DiagramSource Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxLength)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        if (DiagramText.HasOwnMarks(text))
        {
            throw new DiagramNotDrawnException("It has a character the app does not draw.");
        }

        try
        {
            return ReadLines(Lines(text));
        }
        catch (RegexMatchTimeoutException e)
        {
            throw new DiagramNotDrawnException("It is too large to draw.", e);
        }
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static DiagramSource ReadLines(string[] written)
    {
        var (title, first, hasLook) = Header(written);
        DiagramStatements? statements = null;
        DiagramSource? source = null;
        DiagramSaid? said = null;
        var kept = new KeptStatements();
        var named = new HashSet<string>(StringComparer.Ordinal);

        // The parts that are open: true for one that holds only members.
        var parts = new Stack<bool>();
        var note = (List<string>?)null;
        var isDescription = false;

        // Read once it is known of what kind they are.
        var settings = new Queue<(int Line, string Text)>();
        var (lines, links) = (0, 0);
        for (var i = first; i < written.Length; i++)
        {
            var whole = written[i].Trim();
            if (isDescription)
            {
                // It ends at the first bracket, on a line of its own or not.
                isDescription = !whole.Contains('}', StringComparison.Ordinal);
                if (!isDescription && !whole.EndsWith('}'))
                {
                    throw Line(i, "something the app does not draw");
                }

                continue;
            }

            if (note is not null)
            {
                kept.Add(whole);
                if (whole.Equals("end note", StringComparison.OrdinalIgnoreCase))
                {
                    said!.TakeNote(string.Join('\n', note));
                    note = null;
                }
                else
                {
                    note.Add(whole);
                }

                continue;
            }

            if (whole.Length == 0 || (whole.StartsWith("%%", StringComparison.Ordinal) && !whole.StartsWith("%%{", StringComparison.Ordinal)))
            {
                continue;
            }

            if (whole.StartsWith("%%{", StringComparison.Ordinal))
            {
                if (!whole.EndsWith("}%%", StringComparison.Ordinal))
                {
                    throw Line(i, NoSetting);
                }

                if (OwnSettings().IsMatch(whole))
                {
                    settings.Enqueue((i, whole));
                    Settle(said, settings);
                    continue;
                }

                hasLook = true;
                source?.Lack("look");
                continue;
            }

            if (whole.Length > MaxLineLength || ++lines > MaxLines)
            {
                throw new DiagramNotDrawnException("It is too large to draw.");
            }

            var isBody = parts.TryPeek(out var holdsMembers) && holdsMembers;
            if (statements is not null && !isBody && Description().Match(whole) is { Success: true } description)
            {
                isDescription = description.Groups["open"].Success && !description.Groups["end"].Success;
                continue;
            }

            foreach (var line in Statements(whole, isBody ? Semicolon.IsText : statements?.Semicolon ?? Semicolon.EndsStatement))
            {
                if (statements is null)
                {
                    statements = DiagramStatements.All.FirstOrDefault(k => k.Header.IsMatch(line))
                        ?? throw new DiagramNotDrawnException("The app does not draw this kind of diagram.");
                    said = statements.Said();
                    source = new DiagramSource(statements.Name, said) { Title = title };
                    var header = statements.Header.Match(line);
                    source._lacks.AddRange(statements.Lacks is { } always ? [always] : []);
                    source.Lack(hasLook ? "look" : null);
                    said.TakeHeader(header);
                    Settle(said, settings);
                    kept.Add(line);
                    continue;
                }

                var statement = (isBody ? statements.Member : statements.Statement).Match(line);
                if (!statement.Success && !isBody)
                {
                    if (statements.Left.Match(line) is { Success: true } left)
                    {
                        source!.Lack(left.Groups["look"].Success ? "look" : null);
                        continue;
                    }

                    if (statements.TitleIsLost && TitleLine().Match(line) is { Success: true } own)
                    {
                        source!.Title = own.Groups["t"].Value;
                        continue;
                    }
                }

                // Counted before they are made: a short line can mean thousands.
                links += statement.Success ? Links(statement) : 0;
                if (links > statements.Most.Links)
                {
                    throw new DiagramNotDrawnException("It is too large to draw.");
                }

                if (!statement.Success || !Follow(statement, parts) || !said!.Takes(statement))
                {
                    throw Line(i, said?.Refusal ?? "something the app does not draw");
                }

                source!.Lack(_notFollowed.FirstOrDefault(n => statement.Groups[n.Group].Success && (n.Group != "inner" || parts.Count > 0)).Group);
                if (statement.Groups["off"].Success)
                {
                    source._lacks.Remove(statements.Lacks!);
                }

                note = statement.Groups["note"].Success ? [] : null;
                named.UnionWith(statement.Groups["named"].Captures.Concat(statement.Groups["id"].Captures).Select(c => c.Value.Trim()));
                said.Keep(kept, line, statement, isOutermost: parts.Count == 0);
            }
        }

        if (source is null || note is not null || isDescription || parts.Count > 0)
        {
            throw new DiagramNotDrawnException(source is null ? "It is empty." : "A part of it does not end.");
        }

        if (links - named.Count > statements!.Most.Extra)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        said!.End();
        foreach (var lack in said.NotFollowed)
        {
            source.Lack(lack);
        }

        source.Text = kept.Text();
        return source;
    }

    private static void Settle(DiagramSaid? said, Queue<(int Line, string Text)> settings)
    {
        while (said is not null && settings.TryDequeue(out var setting))
        {
            if (!said.TakesSettings(setting.Text))
            {
                throw Line(setting.Line, NoSetting);
            }
        }
    }

    private void Lack(string? group)
    {
        if (group is not null && Array.Find(_notFollowed, n => n.Group == group).Sentence is var sentence && !_lacks.Contains(sentence))
        {
            _lacks.Add(sentence);
        }
    }

    // Follows the parts that are open; false for the end of none.
    private static bool Follow(Match statement, Stack<bool> parts)
    {
        if (statement.Groups["close"].Success)
        {
            return parts.TryPop(out _);
        }

        if (statement.Groups["open"].Success || statement.Groups["body"].Success)
        {
            parts.Push(statement.Groups["body"].Success);
        }

        return true;
    }

    // "A & B --> C & D" has four: each node before a link to each after it.
    private static int Links(Match statement)
    {
        var nodes = statement.Groups["id"].Captures.Concat(statement.Groups["named"].Captures).Select(c => c.Index).ToList();
        var links = 0;
        var from = 0;
        var all = statement.Groups["link"].Captures.Select(c => c.Index).Append(int.MaxValue).ToList();
        for (var i = 0; i < all.Count - 1; i++)
        {
            links += nodes.Count(n => n >= from && n < all[i]) * nodes.Count(n => n > all[i] && n < all[i + 1]);
            from = all[i];
        }

        return links;
    }

    // The line's number, for the person to find it; never the line.
    private static DiagramNotDrawnException Line(int index, string what) => new($"Line {index + 1} has {what}.");

    // "---", names and values, "---": only a title is read, and other settings than its look are refused.
    private static (string? Title, int First, bool HasLook) Header(string[] written)
    {
        var (start, end) = HeaderOf(written);
        if (start < 0)
        {
            return (null, 0, false);
        }

        if (end < 0)
        {
            throw Line(start, "a header that does not end");
        }

        string? title = null;
        var indent = written[(start + 1)..end].Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        written = [.. written.Select((l, i) => i > start && i < end ? l[Math.Min(indent, l.Length)..] : l)];
        for (var i = start + 1; i < end; i++)
        {
            if (written[i].StartsWith("title", StringComparison.Ordinal))
            {
                // One value on one line, as YAML writes it: plain, or in either quotes.
                var value = HeaderTitle().Match(written[i]);
                if (!value.Success || (written[i + 1].Length > 0 && char.IsWhiteSpace(written[i + 1][0]) && !string.IsNullOrWhiteSpace(written[i + 1])))
                {
                    throw Line(i, "a title the app cannot read");
                }

                title = value.Groups["single"].Success ? value.Groups["single"].Value.Replace("''", "'", StringComparison.Ordinal) : value.Groups["t"].Value;
            }
            else if (OwnSettings().IsMatch(written[i]))
            {
                throw Line(i, NoSetting);
            }
        }

        var hasLook = written[(start + 1)..end].Any(l => !string.IsNullOrWhiteSpace(l) && l[0] != '#' && !l.StartsWith("title", StringComparison.Ordinal));
        return (string.IsNullOrWhiteSpace(title) ? null : title, end + 1, hasLook);
    }

    // The lines "---" of the header, or -1.
    private static (int Start, int End) HeaderOf(string[] written)
    {
        var start = Array.FindIndex(written, l => !string.IsNullOrWhiteSpace(l));
        return start < 0 || written[start].Trim() != "---" ? (-1, -1) : (start, Array.FindIndex(written, start + 1, l => l.Trim() == "---"));
    }

    // "graph TD; A-->B; B-->C" is three statements. Where Mermaid reads no semicolon, one makes the line unlike any statement.
    private static IEnumerable<string> Statements(string line, Semicolon semicolon)
    {
        if (semicolon == Semicolon.IsText || !line.Contains(';', StringComparison.Ordinal))
        {
            return [line];
        }

        var names = DiagramText.Entity().Matches(line).Select(m => m.Index + m.Length - 1).ToHashSet();
        var statements = new List<string>();
        var (depth, start, isQuoted) = (0, 0, false);
        for (var i = 0; i < line.Length; i++)
        {
            isQuoted ^= line[i] == '"' && semicolon != Semicolon.EndsStatementAnywhere;
            if (!isQuoted && semicolon == Semicolon.EndsStatement)
            {
                depth += line[i] is '[' or '(' or '{' ? 1 : line[i] is ']' or ')' or '}' ? -1 : 0;
            }

            if (line[i] == ';' && !isQuoted && depth <= 0 && !names.Contains(i))
            {
                if (semicolon == Semicolon.IsRefused)
                {
                    return [string.Empty];
                }

                statements.Add(line[start..i].Trim());
                start = i + 1;
            }
        }

        statements.Add(line[start..].Trim());
        return statements.Where(s => s.Length > 0);
    }

    [GeneratedRegex(@"^title\s*:(?:\s+(?:""(?<t>[^""\\]*)""|'(?<single>(?:[^']|'')*)'|(?<t>(?![-?:]\s)[^\s""'#&*!|>%@`{}\[\],](?:(?!\s\#|:\s|:$).)*?)))?(?:\s+\#.*|\s*)$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex HeaderTitle();

    // Settings that change what is drawn, not how it looks.
    [GeneratedRegex(@"gitGraph|mainBranch|showCommitLabel|showBranches|rotateCommit|mirrorActors|showSequenceNumbers|hideEmpty|displayMode|topAxis|parallelCommits", RegexOptions.CultureInvariant)]
    private static partial Regex OwnSettings();

    [GeneratedRegex(@"^acc(?:Title\s*:|Descr\s*(?::|(?<open>\{)(?:[^}]*(?<end>\})\s*$|[^}]*$)))", RegexOptions.CultureInvariant)]
    private static partial Regex Description();

    [GeneratedRegex(@"^title(?:\s*:\s*|\s+)(?<t>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TitleLine();
}
