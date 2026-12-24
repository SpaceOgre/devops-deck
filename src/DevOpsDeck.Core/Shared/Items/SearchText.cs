using System.Text;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>What the desktop's palette and the phone's search share: what is sent, a result's text as plain text, and the web's search page.</summary>
public static class SearchText
{
    /// <summary>The most characters of a text that are searched for.</summary>
    public const int MaxLength = 300;

    /// <summary>What is sent for <paramref name="text"/>: one line, at most <see cref="MaxLength"/> characters.</summary>
    public static string Searched(string text) => Cut(OneLine(text), MaxLength);

    /// <summary>Whether only the start of <paramref name="text"/> is searched for.</summary>
    public static bool IsCut(string text) => OneLine(text).Length > MaxLength;

    /// <summary>The first <paramref name="length"/> characters, never between the two halves of one.</summary>
    public static string Cut(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    private static string OneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.ReplaceLineEndings(" ").Trim();
    }

    /// <summary>
    /// <paramref name="text"/> as plain text on one line: the Search API's <c>&lt;highlighthit&gt;</c> marks are taken out
    /// (nothing is ever rendered as HTML; any other <c>&lt;…&gt;</c> is part of the text). Null or blank: empty.
    /// </summary>
    public static string Plain(string? text) =>
        (text ?? string.Empty)
            .Replace("<highlighthit>", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("</highlighthit>", string.Empty, StringComparison.OrdinalIgnoreCase)
            .ReplaceLineEndings(" ")
            .Trim();

    /// <summary>
    /// <paramref name="text"/> as plain text on one line, each run of white space as one space, and where in it the Search API's
    /// <c>&lt;highlighthit&gt;</c> marks were.
    /// </summary>
    public static (string Text, IReadOnlyList<CharRange> Hits) Marked(string? text)
    {
        const string Begins = "<highlighthit>";
        const string Ends = "</highlighthit>";
        var plain = new StringBuilder();
        var hits = new List<CharRange>();
        int? open = null;
        var written = (text ?? string.Empty).AsSpan().Trim();
        while (written.Length > 0)
        {
            if (written.StartsWith(Begins, StringComparison.OrdinalIgnoreCase))
            {
                open ??= plain.Length;
                written = written[Begins.Length..];
            }
            else if (written.StartsWith(Ends, StringComparison.OrdinalIgnoreCase))
            {
                if (open is { } start && plain.Length > start)
                {
                    hits.Add(new CharRange(start, plain.Length - start));
                }

                open = null;
                written = written[Ends.Length..];
            }
            else
            {
                if (!char.IsWhiteSpace(written[0]))
                {
                    plain.Append(written[0]);
                }
                else if (plain.Length > 0 && plain[^1] != ' ')
                {
                    plain.Append(' ');
                }

                written = written[1..];
            }
        }

        return (plain.ToString(), hits);
    }

    /// <summary>What a group with no result says, from the answer's <c>infoCode</c> (0: nothing to add).</summary>
    public static string? Note(int? infoCode) => infoCode switch
    {
        1 or 2 or 6 or 7 or 9 => "No results yet: Azure DevOps is still indexing.",
        4 => "No results: a wildcard at the start of a word is not supported.",
        11 => "No results: these work items are not accessible.",
        _ => null,
    };

    /// <summary>The web's search page for <paramref name="text"/>: <c>{organisation}/{project}/_search?text=…&amp;type=…</c>.</summary>
    public static Uri Page(ActiveConnection connection, string text, string type) =>
        new($"{connection.ProjectUrl}_search?text={Uri.EscapeDataString(text)}&type={type}");
}
