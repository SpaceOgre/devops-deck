using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Design.LogText;

/// <summary>What a log line is, from its Azure Pipelines prefix (<c>##[error]</c>, …): it picks the line's style.</summary>
public enum LogLineKind
{
    /// <summary>Output with no prefix.</summary>
    Plain,

    /// <summary><c>##[error]</c>.</summary>
    Error,

    /// <summary><c>##[warning]</c>.</summary>
    Warning,

    /// <summary><c>##[section]</c>: a step starting or finishing.</summary>
    Section,

    /// <summary><c>##[command]</c>: a command the step runs.</summary>
    Command,

    /// <summary><c>##[group]</c>: the title of a group of lines that folds.</summary>
    Group,

    /// <summary><c>##[endgroup]</c>: the end of a group (not shown).</summary>
    EndGroup,

    /// <summary><c>##[debug]</c>.</summary>
    Debug,
}

/// <summary>One line of a log as shown: its number, its compact time, its kind and its text without prefix or colour codes.</summary>
/// <param name="Number">Its line number in the whole log, from 1.</param>
/// <param name="Time">The time Azure Pipelines wrote before it, as <c>09:41:07</c> in local time; null when it had none.</param>
/// <param name="Kind">Its kind, from its prefix.</param>
/// <param name="Text">Its text, without the timestamp, the prefix and ANSI colour codes; tabs as four spaces.</param>
/// <param name="Group">The index of the group it belongs to (<see cref="LogDocument.Groups"/>; a group's title belongs to it), or -1.</param>
public readonly record struct LogLine(long Number, string? Time, LogLineKind Kind, string Text, int Group);

/// <summary>A group of lines (<c>##[group]</c> … <c>##[endgroup]</c>): its title line and its last line, as indexes into the lines.</summary>
/// <param name="Start">The title line's index.</param>
/// <param name="End">The last line's index (the end line, or the log's last line for a group never closed).</param>
/// <param name="HasProblem">An error or a warning is inside: it starts open.</param>
/// <param name="Closed">False for a group still open at the end of the log (a running step's latest output: it starts open).</param>
public readonly record struct LogGroup(int Start, int End, bool HasProblem, bool Closed = true);

/// <summary>
/// A log read for showing (<see cref="LogParser.Parse"/>): its lines, its groups, where its first error is, and how many
/// lines before it were left out. Plain data, built off the UI thread; holds no Avalonia types.
/// </summary>
public sealed class LogDocument
{
    internal LogDocument(string key, IReadOnlyList<LogLine> lines, IReadOnlyList<LogGroup> groups, long leftOut, int maxLength)
    {
        Key = key;
        Lines = lines;
        Groups = groups;
        LeftOut = leftOut;
        MaxLength = maxLength;
        FirstError = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            HasTimes |= lines[i].Time is not null;
            switch (lines[i].Kind)
            {
                case LogLineKind.Error:
                    ErrorCount++;
                    if (FirstError < 0)
                    {
                        FirstError = i;
                    }

                    break;
                case LogLineKind.Warning:
                    WarningCount++;
                    break;
            }
        }
    }

    /// <summary>What it is a log of (a step's id): a document with the same key is the same log read again, so the view keeps its place.</summary>
    public string Key { get; }

    public IReadOnlyList<LogLine> Lines { get; }

    public IReadOnlyList<LogGroup> Groups { get; }

    /// <summary>How many lines before the first kept one were left out (the cap keeps the tail).</summary>
    public long LeftOut { get; }

    /// <summary>The longest line's length in characters (the horizontal scroll's extent).</summary>
    public int MaxLength { get; }

    /// <summary>The index of the first <c>##[error]</c> line, or -1.</summary>
    public int FirstError { get; }

    public int ErrorCount { get; }

    public int WarningCount { get; }

    /// <summary>Whether any line has a time (the time column shows only then).</summary>
    public bool HasTimes { get; }

    /// <summary>An empty log.</summary>
    public static LogDocument Empty { get; } = new(string.Empty, [], [], 0, 0);

    /// <summary>The text of lines <paramref name="first"/> to <paramref name="last"/> (indexes), one per line; with times when <paramref name="withTimes"/>.</summary>
    public string TextOf(int first, int last, bool withTimes = false)
    {
        if (Lines.Count == 0)
        {
            return string.Empty;
        }

        first = Math.Clamp(first, 0, Lines.Count - 1);
        last = Math.Clamp(last, first, Lines.Count - 1);
        var text = new StringBuilder();
        for (var i = first; i <= last; i++)
        {
            var line = Lines[i];
            if (line.Kind == LogLineKind.EndGroup)
            {
                continue;
            }

            if (text.Length > 0)
            {
                text.Append('\n');
            }

            if (withTimes && line.Time is { } time)
            {
                text.Append(time).Append(' ');
            }

            text.Append(line.Text);
        }

        return text.ToString();
    }

    /// <summary>Every line's text, one per line (Copy all).</summary>
    public string AllText(bool withTimes = false) => TextOf(0, Lines.Count - 1, withTimes);
}

/// <summary>
/// Reads the lines of an Azure Pipelines log: the timestamp it writes before each line
/// (<c>2026-12-14T09:31:02.1234567Z </c>) becomes a compact local time, a <c>##[error]</c>, <c>##[warning]</c>,
/// <c>##[section]</c>, <c>##[command]</c>, <c>##[group]</c>, <c>##[endgroup]</c> or <c>##[debug]</c> prefix becomes the
/// line's kind, ANSI escape codes (colours, cursor moves) are taken out, and tabs become four spaces. Nothing is
/// interpreted: no Markdown, no HTML, no links. Pure; tests call it.
/// </summary>
public static class LogParser
{
    private static readonly (string Prefix, LogLineKind Kind)[] _prefixes =
    [
        ("##[error]", LogLineKind.Error),
        ("##[warning]", LogLineKind.Warning),
        ("##[section]", LogLineKind.Section),
        ("##[command]", LogLineKind.Command),
        ("##[group]", LogLineKind.Group),
        ("##[endgroup]", LogLineKind.EndGroup),
        ("##[debug]", LogLineKind.Debug),
    ];

    /// <summary>Reads <paramref name="lines"/>, the first of which is line <paramref name="firstNumber"/> of the whole log.</summary>
    /// <param name="key">What it is a log of (<see cref="LogDocument.Key"/>).</param>
    /// <param name="lines">The raw lines, without line breaks.</param>
    /// <param name="firstNumber">The first line's number (lines before it were left out).</param>
    /// <param name="zone">The zone times are shown in; the local one when null.</param>
    public static LogDocument Parse(string key, IReadOnlyList<string> lines, long firstNumber = 1, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(firstNumber, 1);
        zone ??= TimeZoneInfo.Local;
        var parsed = new LogLine[lines.Count];
        var groups = new List<LogGroup>();
        var open = -1;
        var openProblem = false;
        var maxLength = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var text = StripAnsi(lines[i]);
            var time = ReadTime(ref text, zone);
            var kind = LogLineKind.Plain;
            foreach (var (prefix, k) in _prefixes)
            {
                if (text.StartsWith(prefix, StringComparison.Ordinal))
                {
                    kind = k;
                    text = text[prefix.Length..];
                    break;
                }
            }

            if (text.Contains('\t', StringComparison.Ordinal))
            {
                text = text.Replace("\t", "    ", StringComparison.Ordinal);
            }

            if (kind == LogLineKind.Group)
            {
                // Groups do not nest in Azure Pipelines: a new one closes the one before.
                if (open >= 0)
                {
                    groups.Add(new LogGroup(open, i - 1, openProblem));
                }

                open = i;
                openProblem = false;
            }

            var group = open >= 0 ? groups.Count : -1;
            if (kind is LogLineKind.Error or LogLineKind.Warning)
            {
                openProblem = true;
            }

            parsed[i] = new LogLine(firstNumber + i, time, kind, text, group);
            maxLength = Math.Max(maxLength, text.Length);
            if (kind == LogLineKind.EndGroup && open >= 0)
            {
                groups.Add(new LogGroup(open, i, openProblem));
                open = -1;
            }
        }

        if (open >= 0)
        {
            groups.Add(new LogGroup(open, lines.Count - 1, openProblem, Closed: false));
        }

        return new LogDocument(key, parsed, groups, firstNumber - 1, maxLength);
    }

    /// <summary>
    /// Takes ANSI escape sequences out of <paramref name="text"/>: CSI sequences (<c>ESC [</c> … a final byte, such as
    /// colours <c>ESC[31m</c>), OSC sequences (<c>ESC ]</c> … BEL or <c>ESC \</c>) and two-character escapes. Returns the
    /// same string when it has none.
    /// </summary>
    public static string StripAnsi(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var escape = text.IndexOf('\u001b', StringComparison.Ordinal);
        if (escape < 0)
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        result.Append(text, 0, escape);
        var i = escape;
        while (i < text.Length)
        {
            var c = text[i];
            if (c != '\u001b')
            {
                result.Append(c);
                i++;
                continue;
            }

            if (i + 1 >= text.Length)
            {
                break;
            }

            var next = text[i + 1];
            if (next == '[')
            {
                // CSI: parameters and intermediates (0x20–0x3F), then one final byte (0x40–0x7E).
                i += 2;
                while (i < text.Length && text[i] is >= ' ' and <= '?')
                {
                    i++;
                }

                i = Math.Min(i + 1, text.Length);
            }
            else if (next == ']')
            {
                // OSC: up to BEL or ESC \.
                i += 2;
                while (i < text.Length && text[i] != '\u0007' && !(text[i] == '\u001b' && i + 1 < text.Length && text[i + 1] == '\\'))
                {
                    i++;
                }

                i = i < text.Length && text[i] == '\u0007' ? i + 1 : Math.Min(i + 2, text.Length);
            }
            else if (next is '(' or ')' or '*' or '+' or '#' or '%')
            {
                // A character set or line size choice: ESC, the intermediate and one more character (ESC ( B).
                i = Math.Min(i + 3, text.Length);
            }
            else
            {
                i += 2;
            }
        }

        return result.ToString();
    }

    // "2026-12-14T09:31:02.1234567Z " at the start: taken off, and shown as a local time.
    private static string? ReadTime(ref string text, TimeZoneInfo zone)
    {
        if (text.Length < 21 || text[4] != '-' || text[7] != '-' || text[10] != 'T' || !char.IsAsciiDigit(text[0]))
        {
            return null;
        }

        var end = text.IndexOf('Z', 19);
        if (end is < 0 or > 34)
        {
            return null;
        }

        if (!DateTimeOffset.TryParse(text.AsSpan(0, end + 1), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
        {
            return null;
        }

        var rest = end + 1 < text.Length && text[end + 1] == ' ' ? end + 2 : end + 1;
        text = text[rest..];
        return TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
