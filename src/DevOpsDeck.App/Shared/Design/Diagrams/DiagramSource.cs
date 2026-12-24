using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// A diagram's text, read before it is drawn. The drawing library leaves out what it does not know without saying so, which
/// is worse than no drawing. So a line is let through only when it is one of the statements known to be drawn right
/// (<see cref="DiagramStatements"/>), and what must be readable in the drawing is noted, for <see cref="Missing"/> to look for.
/// A text is also too large here or not at all: the library is never given one that would keep it busy.
/// </summary>
internal sealed partial class DiagramSource
{
    private const int MaxLength = 20_000;
    private const int MaxLines = 400;
    private const int MaxLineLength = 1_000;

    private readonly List<string> _words = [];

    private DiagramSource(string kind)
    {
        Kind = kind;
    }

    /// <summary>What it is, for people: "Flowchart".</summary>
    public string Kind { get; }

    public string? Title { get; private set; }

    /// <summary>What the drawing lacks and does not show by itself, in a sentence.</summary>
    public string? Lacks { get; private set; }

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

        try
        {
            return ReadLines(Lines(text));
        }
        catch (RegexMatchTimeoutException e)
        {
            throw new DiagramNotDrawnException("It is too large to draw.", e);
        }
    }

    /// <summary>Whether something the text says is not among the words of its drawing.</summary>
    public bool Missing(IEnumerable<string> drawn)
    {
        var shown = Bare(string.Join('\n', drawn));
        return _words.Exists(w => !shown.Contains(w, StringComparison.Ordinal));
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static DiagramSource ReadLines(string[] written)
    {
        var (title, first) = Header(written);
        DiagramStatements? statements = null;
        DiagramSource? source = null;
        var kept = new KeptStatements();
        var named = new HashSet<string>(StringComparer.Ordinal);
        var bare = new HashSet<string>(StringComparer.Ordinal);
        var parts = new Stack<bool>();
        var closing = (string?)null;
        var (lines, links) = (0, 0);
        Func<Match, bool>? further = null;
        for (var i = first; i < written.Length; i++)
        {
            var whole = written[i].Trim();
            if (closing is not null)
            {
                // The words of a note, or an invisible description, over several lines.
                if (whole.Equals(closing, StringComparison.OrdinalIgnoreCase))
                {
                    if (closing != "}")
                    {
                        kept.Add(whole);
                    }

                    closing = null;
                }
                else if (closing != "}")
                {
                    source!.Add(whole);
                    kept.Add(whole);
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

            foreach (var line in statements is null || statements.HasSemicolons ? Statements(whole) : [whole])
            {
                if (statements is null)
                {
                    statements = DiagramStatements.All.FirstOrDefault(k => k.Header.IsMatch(line))
                        ?? throw new DiagramNotDrawnException("The app does not draw this kind of diagram.");
                    source = new DiagramSource(statements.Name) { Title = title, Lacks = statements.Lacks };
                    further = statements.Further?.Invoke();
                    var header = statements.Header.Match(line);
                    source.Add(header.Groups["t"].Value);

                    // Without a direction it goes down.
                    kept.Add(header.Groups["bare"].Success ? $"{line} TD" : line);
                    continue;
                }

                if (Description().Match(line) is { Success: true } description)
                {
                    closing = description.Groups["open"].Success ? "}" : null;
                    continue;
                }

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

                if (statements.Statement.Match(line) is not { Success: true } statement || !IsInPlace(statement, parts) || further?.Invoke(statement) == false)
                {
                    throw Line(i, "something the app does not draw");
                }

                links += Links(statement);
                source!.Lacks = statement.Groups["off"].Success ? null : source.Lacks;

                closing = statement.Groups["note"].Success ? "end note" : null;
                foreach (Capture words in statement.Groups["t"].Captures)
                {
                    source!.Add(words.Value);
                }

                foreach (var word in statement.Groups["w"].Captures.SelectMany(c => Word().Matches(c.Value)))
                {
                    source!.Add(word.Value);
                }

                named.UnionWith(statement.Groups["named"].Captures.Select(c => c.Value.Trim()));
                bare.UnionWith(statement.Groups["id"].Captures.Select(c => c.Value.Trim()));
                kept.Add(line, statement, isOutermost: parts.Count == 0);
            }
        }

        if (source is null || closing is not null || parts.Count > 0)
        {
            throw new DiagramNotDrawnException(source is null ? "It is empty." : "A part of it does not end.");
        }

        if (links > statements!.Most.Links || links - named.Union(bare).Count() > statements.Most.Extra)
        {
            throw new DiagramNotDrawnException("It is too large to draw.");
        }

        // One that no line gives a label shows as its own name.
        bare.ExceptWith(named);
        foreach (var name in bare)
        {
            source.Add(name);
        }

        source.Text = kept.Text();
        return source;
    }

    // Follows the parts that are open (true: one that holds only members), and whether the statement may stand in the last.
    private static bool IsInPlace(Match statement, Stack<bool> parts)
    {
        if (statement.Groups["close"].Success)
        {
            return parts.TryPop(out _);
        }

        if (statement.Groups["member"].Success != (parts.TryPeek(out var isBody) && isBody))
        {
            return false;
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

    private void Add(string words)
    {
        if (Bare(words) is { Length: > 0 } bare)
        {
            _words.Add(bare);
        }
    }

    // The letters alone: a line may be broken, bold or in capitals in the drawing.
    private static string Bare(string words)
    {
        var text = WebUtility.HtmlDecode(Entity().Replace(Tag().Replace(words, string.Empty), "&$1;"));
        var letters = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c) && c is not ('*' or '_' or '`' or '"' or '~' or '<' or '>'))
            {
                letters.Append(char.ToUpperInvariant(c));
            }
        }

        return letters.ToString();
    }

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

    // "graph TD; A-->B; B-->C" is three statements; a semicolon in a label or an entity ("#35;") ends none.
    private static IEnumerable<string> Statements(string line)
    {
        var (depth, start, quoted) = (0, 0, false);
        for (var i = 0; i < line.Length; i++)
        {
            quoted ^= line[i] == '"';
            if (!quoted)
            {
                depth += line[i] is '[' or '(' or '{' ? 1 : line[i] is ']' or ')' or '}' ? -1 : 0;
                if (line[i] == ';' && depth <= 0)
                {
                    if (line[start..i].Trim() is { Length: > 0 } statement)
                    {
                        yield return statement;
                    }

                    start = i + 1;
                }
            }
        }

        if (line[start..].Trim() is { Length: > 0 } last)
        {
            yield return last;
        }
    }

    [GeneratedRegex(@"^(title|config|theme|look|layout|\s+\S+)\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatter();

    // Settings that change what is drawn, not how it looks.
    [GeneratedRegex(@"gitGraph|mainBranch|showCommitLabel|showBranches|rotateCommit|mirrorActors|showSequenceNumbers|hideEmpty|displayMode|topAxis|parallelCommits", RegexOptions.CultureInvariant)]
    private static partial Regex OwnSettings();

    [GeneratedRegex(@"^acc(?:Title\s*:|Descr\s*(?::|(?<open>\{)))", RegexOptions.CultureInvariant)]
    private static partial Regex Description();

    [GeneratedRegex(@"^title(?:\s*:\s*|\s+)(?<t>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TitleLine();

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"</?(?:br|b|i|em|strong|u|s|sub|sup|small)\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[#&](#?\w{1,8});", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();
}
