using System.Net;
using System.Text;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Turns a work item description (HTML in Azure DevOps) into readable plain text: tags are dropped, block elements and
/// <c>&lt;br&gt;</c> become line breaks, list items get a bullet, entities are decoded, and the contents of
/// <c>script</c>, <c>style</c> and comments are left out. Nothing is ever rendered as HTML: images, links and
/// formatting are lost (the browser has them).
/// </summary>
public static class HtmlText
{
    private static readonly HashSet<string> _blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "tr", "table", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "pre", "blockquote", "hr",
    };

    private static readonly HashSet<string> _skipped = new(StringComparer.OrdinalIgnoreCase) { "script", "style", "head", "title" };

    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var text = new StringBuilder(html.Length);
        var i = 0;
        string? skipUntil = null;
        while (i < html.Length)
        {
            if (html[i] != '<')
            {
                var next = html.IndexOf('<', i);
                var end = next < 0 ? html.Length : next;
                if (skipUntil is null)
                {
                    text.Append(html, i, end - i);
                }

                i = end;
                continue;
            }

            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                var close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = close < 0 ? html.Length : close + 3;
                continue;
            }

            var tagEnd = html.IndexOf('>', i);
            if (tagEnd < 0)
            {
                break;
            }

            var (name, closing) = TagName(html, i + 1, tagEnd);
            i = tagEnd + 1;
            if (skipUntil is not null)
            {
                if (closing && string.Equals(name, skipUntil, StringComparison.OrdinalIgnoreCase))
                {
                    skipUntil = null;
                }

                continue;
            }

            if (!closing && _skipped.Contains(name))
            {
                skipUntil = name;
            }
            else if (!closing && string.Equals(name, "li", StringComparison.OrdinalIgnoreCase))
            {
                text.Append("\n• ");
            }
            else if (_blocks.Contains(name))
            {
                text.Append('\n');
            }
            else if (!closing && string.Equals(name, "td", StringComparison.OrdinalIgnoreCase))
            {
                text.Append(' ');
            }
        }

        return Tidy(WebUtility.HtmlDecode(text.ToString()));
    }

    private static (string Name, bool Closing) TagName(string html, int start, int end)
    {
        var closing = start < end && html[start] == '/';
        var from = closing ? start + 1 : start;
        var to = from;
        while (to < end && char.IsLetterOrDigit(html[to]))
        {
            to++;
        }

        return (html[from..to], closing);
    }

    // Spaces inside a line collapse to one, blank lines to one, and the ends are trimmed.
    private static string Tidy(string text)
    {
        var lines = text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\u00a0', ' ').Split('\n');
        var result = new StringBuilder(text.Length);
        var blank = false;
        foreach (var raw in lines)
        {
            var line = string.Join(' ', raw.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
            if (line.Length == 0)
            {
                blank = result.Length > 0;
                continue;
            }

            if (result.Length > 0)
            {
                result.Append(blank ? "\n\n" : "\n");
            }

            result.Append(line);
            blank = false;
        }

        return result.ToString();
    }
}
