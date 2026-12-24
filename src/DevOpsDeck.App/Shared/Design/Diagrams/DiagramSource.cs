using System.Text.RegularExpressions;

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

    private DiagramSource(string kind, DiagramFacts facts)
    {
        Kind = kind;
        Facts = facts;
    }

    /// <summary>What it is, for people: "Flowchart".</summary>
    public string Kind { get; }

    public string? Title { get; private set; }

    /// <summary>What the drawing lacks and does not show by itself, in a sentence.</summary>
    public string? Lacks { get; private set; }

    /// <summary>All that the drawing must show, and nothing else.</summary>
    public DiagramFacts Facts { get; }

    /// <summary>What is handed to the drawing library: without titles, comments, links and settings.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>The kind a text says it is, or null: also for one that is not drawn.</summary>
    public static string? KindOf(string text) => Lines(text).Select(l => l.Trim()).SkipWhile(l => l == "---" || FrontMatter().IsMatch(l) || l.StartsWith("%%", StringComparison.Ordinal) || l.Length == 0)
        .Select(l => DiagramStatements.All.FirstOrDefault(k => k.Header.IsMatch(l))?.Name).FirstOrDefault();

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
        var (title, first) = Header(written);
        DiagramStatements? statements = null;
        DiagramSource? source = null;
        DiagramSaid? said = null;
        var kept = new KeptStatements();
        var named = new HashSet<string>(StringComparer.Ordinal);

        // The parts that are open: true for one that holds only members.
        var parts = new Stack<bool>();
        var note = (List<string>?)null;
        var isDescription = false;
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
                if (!whole.EndsWith("}%%", StringComparison.Ordinal) || OwnSettings().IsMatch(whole))
                {
                    throw Line(i, "a setting the app does not have");
                }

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
                    source = new DiagramSource(statements.Name, said.Facts) { Title = title, Lacks = statements.Lacks };
                    var header = statements.Header.Match(line);
                    said.TakeTitle(header);

                    // Without a direction it goes down.
                    kept.Add(header.Groups["bare"].Success ? $"{line} TD" : line);
                    continue;
                }

                var statement = (isBody ? statements.Member : statements.Statement).Match(line);
                if (!statement.Success && !isBody)
                {
                    if (statements.Left.Match(line) is { Success: true } left)
                    {
                        source!.Lacks = left.Groups["look"].Success ? "Its own colours are not used." : source.Lacks;
                        continue;
                    }

                    if (statements.TitleIsLost && TitleLine().Match(line) is { Success: true } own)
                    {
                        source!.Title = own.Groups["t"].Value;
                        continue;
                    }
                }

                if (!statement.Success || !Follow(statement, parts) || !said!.Takes(statement))
                {
                    throw Line(i, "something the app does not draw");
                }

                links += Links(statement);
                source!.Lacks = statement.Groups["off"].Success ? null : source.Lacks;
                note = statement.Groups["note"].Success ? [] : null;
                named.UnionWith(statement.Groups["named"].Captures.Concat(statement.Groups["id"].Captures).Select(c => c.Value.Trim()));
                said.Keep(kept, line, statement, isOutermost: parts.Count == 0);
            }
        }

        if (source is null || note is not null || isDescription || parts.Count > 0)
        {
            throw new DiagramNotDrawnException(source is null ? "It is empty." : "A part of it does not end.");
        }

        if (links > statements!.Most.Links || links - named.Count > statements.Most.Extra)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        said!.End();
        source.Text = kept.Text();
        return source;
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
    private static (string? Title, int First) Header(string[] written)
    {
        var start = Array.FindIndex(written, l => !string.IsNullOrWhiteSpace(l));
        if (start < 0 || written[start].Trim() != "---")
        {
            return (null, 0);
        }

        var end = Array.FindIndex(written, start + 1, l => l.Trim() == "---");
        if (end < 0)
        {
            throw Line(start, "a header that does not end");
        }

        string? title = null;
        for (var i = start + 1; i < end; i++)
        {
            if (written[i].StartsWith("title:", StringComparison.Ordinal))
            {
                title = written[i][6..].Trim().Trim('"', '\'');
            }
            else if (OwnSettings().IsMatch(written[i]))
            {
                throw Line(i, "a setting the app does not have");
            }
        }

        return (string.IsNullOrWhiteSpace(title) ? null : title, end + 1);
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

    [GeneratedRegex(@"^(title|config|theme|look|layout|\s+\S+)\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatter();

    // Settings that change what is drawn, not how it looks.
    [GeneratedRegex(@"gitGraph|mainBranch|showCommitLabel|showBranches|rotateCommit|mirrorActors|showSequenceNumbers|hideEmpty|displayMode|topAxis|parallelCommits", RegexOptions.CultureInvariant)]
    private static partial Regex OwnSettings();

    [GeneratedRegex(@"^acc(?:Title\s*:|Descr\s*(?::|(?<open>\{)(?:[^}]*(?<end>\})\s*$|[^}]*$)))", RegexOptions.CultureInvariant)]
    private static partial Regex Description();

    [GeneratedRegex(@"^title(?:\s*:\s*|\s+)(?<t>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TitleLine();
}
