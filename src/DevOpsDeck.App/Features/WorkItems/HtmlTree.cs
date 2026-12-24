using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// HTML read for a conversion that may lose nothing: every element, attribute and character is in the tree, and anything a
/// browser would have to guess about (a tag that is not closed, one closed twice, an entity it does not know) makes the
/// whole text unreadable (<see cref="Read"/> gives null). <see cref="Shared.Design.Markdown.HtmlMarkdown"/>, which only shows
/// a text, forgives all of that.
/// </summary>
/// <param name="Name">The element in small letters; empty for text, <c>!</c> for a comment.</param>
/// <param name="Text">A text's characters, its entities read.</param>
/// <param name="Attributes">The element's attributes, in small letters, their entities read.</param>
internal sealed partial record HtmlTree(string Name, string Text, IReadOnlyDictionary<string, string> Attributes)
{
    /// <summary>How deep elements may nest.</summary>
    private const int MaxDepth = 60;

    private static readonly IReadOnlyDictionary<string, string> _none = new Dictionary<string, string>();

    private static readonly HashSet<string> _void = new(StringComparer.Ordinal)
    {
        "br", "hr", "img", "input", "meta", "link", "base", "col", "area", "embed", "source", "track", "wbr", "param",
    };

    public List<HtmlTree> Children { get; } = [];

    public bool IsText => Name.Length == 0;

    public bool IsBlankText => IsText && Text.All(IsSpace);

    /// <summary>What HTML treats as a space between words; a no-break space is a character.</summary>
    public static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    [GeneratedRegex(@"\G<([a-zA-Z][a-zA-Z0-9:-]*)((?:\s+[^\s""'<>/=]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s""'=<>`]+))?)*)\s*(/?)>", RegexOptions.CultureInvariant)]
    private static partial Regex Opening();

    [GeneratedRegex(@"\G</([a-zA-Z][a-zA-Z0-9:-]*)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex Closing();

    [GeneratedRegex(@"([^\s""'<>/=]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?", RegexOptions.CultureInvariant)]
    private static partial Regex OneAttribute();

    [GeneratedRegex(@"&#?[a-zA-Z0-9]+;?", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    /// <summary>The text's tree under a root of its own, or null when it cannot be read without a guess.</summary>
    public static HtmlTree? Read(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var root = new HtmlTree("#root", string.Empty, _none);
        var open = new Stack<HtmlTree>([root]);
        var text = new StringBuilder();
        var at = 0;
        while (at < html.Length)
        {
            var next = html.IndexOf('<', at);
            if (next != at)
            {
                next = next < 0 ? html.Length : next;
                text.Append(html, at, next - at);
                at = next;
                continue;
            }

            var after = at + 1 < html.Length ? html[at + 1] : ' ';
            if (!char.IsAsciiLetter(after) && after is not ('/' or '!' or '?'))
            {
                // "a < b" and "<3" are text.
                text.Append('<');
                at++;
                continue;
            }

            if (!TakeText(open.Peek(), text))
            {
                return null;
            }

            if (html.AsSpan(at).StartsWith("<!--", StringComparison.Ordinal))
            {
                var end = html.IndexOf("-->", at + 4, StringComparison.Ordinal);
                if (end < 0)
                {
                    return null;
                }

                open.Peek().Children.Add(new HtmlTree("!", string.Empty, _none));
                at = end + 3;
            }
            else if (Closing().Match(html, at) is { Success: true } closing)
            {
                if (!string.Equals(open.Pop().Name, closing.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                at += closing.Length;
            }
            else if (Opening().Match(html, at) is { Success: true } opening && AttributesOf(opening.Groups[2].Value) is { } attributes)
            {
                var node = new HtmlTree(opening.Groups[1].Value.ToLowerInvariant(), string.Empty, attributes);
                var isVoid = _void.Contains(node.Name);
                if ((opening.Groups[3].Length > 0 && !isVoid) || open.Count > MaxDepth)
                {
                    return null;
                }

                open.Peek().Children.Add(node);
                if (!isVoid)
                {
                    open.Push(node);
                }

                at += opening.Length;
            }
            else
            {
                return null;
            }
        }

        return TakeText(open.Peek(), text) && open.Count == 1 ? root : null;
    }

    private static bool TakeText(HtmlTree parent, StringBuilder text)
    {
        if (text.Length == 0)
        {
            return true;
        }

        var decoded = Decode(text.ToString());
        text.Clear();
        if (decoded is not null)
        {
            parent.Children.Add(new HtmlTree(string.Empty, decoded, _none));
        }

        return decoded is not null;
    }

    private static Dictionary<string, string>? AttributesOf(string written)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in OneAttribute().Matches(written))
        {
            if (Decode(string.Concat(match.Groups[2].Value, match.Groups[3].Value, match.Groups[4].Value)) is not { } value
                || !attributes.TryAdd(match.Groups[1].Value.ToLowerInvariant(), value))
            {
                return null;
            }
        }

        return attributes;
    }

    // Null for an entity .NET does not know, one without its semicolon (which a browser may still read), and a control character.
    private static string? Decode(string text)
    {
        foreach (Match match in Entity().Matches(text))
        {
            var isWhole = match.Value.EndsWith(';');
            var written = isWhole ? match.Value : match.Value + ";";
            if (isWhole == string.Equals(WebUtility.HtmlDecode(written), written, StringComparison.Ordinal))
            {
                return null;
            }
        }

        var decoded = WebUtility.HtmlDecode(text);
        return decoded.Any(c => (char.IsControl(c) && !IsSpace(c)) || c == '\uFFFD') ? null : decoded;
    }
}
