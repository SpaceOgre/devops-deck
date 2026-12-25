using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>What a button over a Markdown text does.</summary>
public enum MarkdownFormat
{
    Bold,
    Italic,
    Heading,
    Bullets,
    Numbers,
    Checks,
    Link,
    Table,
    Code,
}

/// <summary>One change of a text: a part of it replaced, and what is selected then.</summary>
/// <param name="Start">Where the part starts.</param>
/// <param name="Length">How long it is.</param>
/// <param name="With">What takes its place.</param>
/// <param name="SelectStart">Where the selection starts afterwards.</param>
/// <param name="SelectEnd">Where it ends; the same: only the caret.</param>
public sealed record TextEdit(int Start, int Length, string With, int SelectStart, int SelectEnd);

/// <summary>
/// The buttons over a Markdown text: each gives the one change it makes to what is selected, for the box to make as typing would.
/// Pressed again, bold, italic, code and the lists take away what they added.
/// </summary>
public static partial class MarkdownEdits
{
    private const string Table = "| Heading | Heading |\n| --- | --- |\n| Text | Text |";

    // What a list line starts with, after its indent.
    [GeneratedRegex(@"^(?<indent>[ \t]*)(?<mark>[-*+] \[[ xX]\] |[-*+] |\d+[.)] )?", RegexOptions.CultureInvariant)]
    private static partial Regex ListMark();

    // - - - and its like: a line drawn across the page.
    [GeneratedRegex(@"^ {0,3}([-*_])(?:[ \t]*\1){2,}[ \t\r]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Rule();

    [GeneratedRegex("^(?<marks>#{1,6}) +", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingMark();

    public static TextEdit Apply(MarkdownFormat format, string text, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(text);
        (start, end) = (Math.Clamp(Math.Min(start, end), 0, text.Length), Math.Clamp(Math.Max(start, end), 0, text.Length));
#pragma warning disable CS8524 // A number that is none of the names.
        return format switch
        {
            MarkdownFormat.Bold => Around(text, start, end, "**"),
            MarkdownFormat.Italic => Around(text, start, end, "_"),
            MarkdownFormat.Heading => Lines(text, start, end, Heading),
            MarkdownFormat.Bullets => List(text, start, end, _ => "- ", m => m is ['-' or '*' or '+', ' ']),
            MarkdownFormat.Numbers => List(text, start, end, n => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{n}. "), m => char.IsAsciiDigit(m[0])),
            MarkdownFormat.Checks => List(text, start, end, _ => "- [ ] ", m => m.Contains('[', StringComparison.Ordinal)),
            MarkdownFormat.Link => Link(text, start, end),
            MarkdownFormat.Table => Block(text, start, end, Table, "Heading"),
            MarkdownFormat.Code => text.AsSpan(start, end - start).Contains('\n') ? Fence(text, start, end) : Around(text, start, end, "`"),
        };
#pragma warning restore CS8524
    }

    /// <summary>
    /// Tab and Shift+Tab: the list lines selected go one level in, or out. Null when the selection is not of list lines alone, there is
    /// none, or none of them can go out: the key then means what it does in any box.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">One end of the selection.</param>
    /// <param name="end">The other.</param>
    /// <param name="isOut">One level out.</param>
    public static TextEdit? Indent(string text, int start, int end, bool isOut)
    {
        ArgumentNullException.ThrowIfNull(text);
        (start, end) = (Math.Clamp(Math.Min(start, end), 0, text.Length), Math.Clamp(Math.Max(start, end), 0, text.Length));
        if (start == end)
        {
            return null;
        }

        var (from, to) = WholeLines(text, start, end);
        var marks = text[from..to].Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).Select(MarkOf).ToList();
        if (marks.Count == 0 || marks.Any(m => m.Length == 0))
        {
            return null;
        }

        // A line belongs to the one above once it starts where that one's text does: after "- ", after "10. ".
        var step = marks.Max(m => char.IsAsciiDigit(m[0]) ? m.Length : 2);
        var edit = Lines(text, start, end, (line, _) => !isOut ? new string(' ', step) + line
            : line.StartsWith('\t') ? line[1..]
            : line[Math.Min(step, line.Length - line.TrimStart(' ').Length)..]);
        return edit.With == text[from..to] ? null : edit;
    }

    // What makes the line one of a list; empty when it is none.
    private static string MarkOf(string line) => Rule().IsMatch(line) ? string.Empty : ListMark().Match(line).Groups["mark"].Value;

    // Spaces at the ends stay outside: "** word **" is not bold.
    private static TextEdit Around(string text, int start, int end, string mark)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        var selected = text[start..end];
        if (selected.Length >= 2 * mark.Length && selected.StartsWith(mark, StringComparison.Ordinal) && selected.EndsWith(mark, StringComparison.Ordinal))
        {
            var inner = selected[mark.Length..^mark.Length];
            return new(start, end - start, inner, start, start + inner.Length);
        }

        if (start >= mark.Length && end + mark.Length <= text.Length
            && string.CompareOrdinal(text, start - mark.Length, mark, 0, mark.Length) == 0 && string.CompareOrdinal(text, end, mark, 0, mark.Length) == 0)
        {
            return new(start - mark.Length, selected.Length + (2 * mark.Length), selected, start - mark.Length, end - mark.Length);
        }

        return new(start, end - start, mark + selected + mark, start + mark.Length, end + mark.Length);
    }

    // None, ##, ###, none: the page's title is its #.
    private static string Heading(string line, int number) => HeadingMark().Match(line) is { Success: true } match
        ? match.Groups["marks"].Length switch
        {
            1 => "## " + line[match.Length..],
            2 => "### " + line[match.Length..],
            _ => line[match.Length..],
        }
        : "## " + line;

    private static TextEdit List(string text, int start, int end, Func<int, string> mark, Func<string, bool> isIt)
    {
        var (from, to) = WholeLines(text, start, end);
        var isAll = text[from..to].Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).Select(MarkOf).ToList()
            is { Count: > 0 } marks && marks.All(m => m.Length > 0 && isIt(m));
        return Lines(text, start, end, (line, number) =>
        {
            var indent = ListMark().Match(line).Groups["indent"].Length;
            return line[..indent] + (isAll ? string.Empty : mark(number)) + line[(indent + MarkOf(line).Length)..];
        });
    }

    // Every line the selection is on, but an empty one among others.
    private static TextEdit Lines(string text, int start, int end, Func<string, int, string> change)
    {
        var (from, to) = WholeLines(text, start, end);
        var lines = text[from..to].Split('\n');
        var number = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines.Length == 1 || !string.IsNullOrWhiteSpace(lines[i]))
            {
                lines[i] = change(lines[i], ++number);
            }
        }

        var with = string.Join('\n', lines);
        var caret = from + with.Length;
        return new(from, to - from, with, start == end ? caret : from, caret);
    }

    private static (int From, int To) WholeLines(string text, int start, int end)
    {
        var from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;

        // A selection that ends right after a line break does not mean the line below it.
        var last = end > start && text[end - 1] == '\n' ? end - 1 : end;
        var to = text.IndexOf('\n', last);
        to = to < 0 ? text.Length : to;
        return (from, to > from && text[to - 1] == '\r' ? to - 1 : to);
    }

    private static TextEdit Link(string text, int start, int end)
    {
        var selected = text[start..end];
        if (Uri.TryCreate(selected, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
        {
            return new(start, end - start, $"[text]({selected})", start + 1, start + 5);
        }

        var name = selected.Length == 0 ? "text" : selected;
        var with = $"[{name}](address)";
        return selected.Length == 0
            ? new(start, 0, with, start + 1, start + 1 + name.Length)
            : new(start, end - start, with, start + name.Length + 3, start + name.Length + 10);
    }

    private static TextEdit Fence(string text, int start, int end)
    {
        var (from, to) = WholeLines(text, start, end);
        var with = $"```\n{text[from..to]}\n```";
        return new(from, to - from, with, from + 3, from + 3);
    }

    // After what is selected, with an empty line on both sides.
    private static TextEdit Block(string text, int start, int end, string block, string select)
    {
        _ = start;
        var before = text.AsSpan(0, end).TrimEnd(" \t\r");
        var after = text.AsSpan(end).TrimStart(" \t\r");
        var gapBefore = before.IsEmpty || before.EndsWith("\n\n") ? string.Empty : before.EndsWith("\n") ? "\n" : "\n\n";
        var gapAfter = after.IsEmpty ? "\n" : after.StartsWith("\n\n") ? string.Empty : after.StartsWith("\n") ? "\n" : "\n\n";
        var at = end + gapBefore.Length + block.IndexOf(select, StringComparison.Ordinal);
        return new(end, 0, gapBefore + block + gapAfter, at, at + select.Length);
    }
}
