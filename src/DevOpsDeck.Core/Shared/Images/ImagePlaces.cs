using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>Where a text shows one of its images.</summary>
/// <param name="Name">The image's name.</param>
/// <param name="Start">Where <c>![</c> stands.</param>
/// <param name="Length">Up to and with the closing parenthesis.</param>
/// <param name="AddressStart">Where the name stands in it.</param>
public readonly record struct ImagePlace(string Name, int Start, int Length, int AddressStart)
{
    public int End => Start + Length;
}

/// <summary>
/// The images of a text by their names: only where the parser of the preview sees an image, so a name in code, in a link or
/// in a sentence is text and stays as written.
/// </summary>
public static partial class ImagePlaces
{
    // An address nothing else has, so the parsed text says which of the candidates it read as an image.
    private const string StandIn = "https://image.invalid/";

    /// <summary>The places of the images named <paramref name="names"/> in <paramref name="markdown"/>, in its order.</summary>
    public static IReadOnlyList<ImagePlace> Find(string? markdown, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (string.IsNullOrEmpty(markdown) || names.Count == 0)
        {
            return [];
        }

        List<ImagePlace> candidates = [];
        foreach (var name in names)
        {
            var written = $"]({name}";
            for (var at = markdown.IndexOf(written, StringComparison.Ordinal); at >= 0; at = markdown.IndexOf(written, at + 1, StringComparison.Ordinal))
            {
                var after = at + written.Length;
                var start = at == 0 ? -1 : markdown.LastIndexOf("![", at - 1, StringComparison.Ordinal);
                var end = EndOf(markdown, after);
                if (start >= 0 && end >= 0 && markdown[after] is ')' or ' ' && !markdown.AsSpan(start, end - start).ContainsAny('\r', '\n'))
                {
                    candidates.Add(new ImagePlace(name, start, end + 1 - start, at + 2));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        candidates.Sort((a, b) => a.Start.CompareTo(b.Start));
        var shown = Shown(Write(markdown, candidates, (_, i) => StandIn + i.ToString(CultureInfo.InvariantCulture)));
        return [.. candidates.Where((_, i) => shown.Contains(StandIn + i.ToString(CultureInfo.InvariantCulture)))];
    }

    /// <summary>
    /// The image files <paramref name="markdown"/> shows by a bare name that is none of <paramref name="names"/>, once each:
    /// nothing is at such an address.
    /// </summary>
    public static IReadOnlyList<string> Others(string? markdown, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        List<string> named = [.. BareName().Matches(markdown ?? string.Empty).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).Where(n => !names.Contains(n))];
        return [.. Find(markdown, named).Select(p => p.Name).Distinct(StringComparer.Ordinal)];
    }

    [GeneratedRegex("""\]\(([^\s()<>/\\:?#]+\.(?:png|jpe?g|gif|webp))[ )]""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareName();

    // The parenthesis that closes the image: not one in its title ("…", '…' or (…)), where a backslash takes the next as it is.
    private static int EndOf(string markdown, int after)
    {
        var at = after;
        while (at < markdown.Length && markdown[at] == ' ')
        {
            at++;
        }

        if (at > after && at < markdown.Length && markdown[at] is '"' or '\'' or '(')
        {
            var close = markdown[at] == '(' ? ')' : markdown[at];
            for (at++; at < markdown.Length && markdown[at] != close; at++)
            {
                at += markdown[at] == '\\' ? 1 : 0;
            }

            at++;
        }

        return at < markdown.Length ? markdown.IndexOf(')', at) : -1;
    }

    /// <summary>The addresses of all images <paramref name="markdown"/> shows, as they are written.</summary>
    public static IReadOnlySet<string> Addresses(string? markdown) => string.IsNullOrEmpty(markdown) ? new HashSet<string>() : Shown(markdown);

    /// <summary>
    /// <paramref name="markdown"/> with the address of each image in <paramref name="addresses"/> (by name) in its places;
    /// everything else stays as written.
    /// </summary>
    public static string Replace(string markdown, IReadOnlyDictionary<string, string> addresses)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(addresses);
        return Write(markdown, Find(markdown, [.. addresses.Keys]), (place, _) => addresses[place.Name]);
    }

    /// <summary>
    /// The part of the text to take away with the image at <paramref name="place"/>: its whole line, line break included, when
    /// nothing else is on it, else the image alone.
    /// </summary>
    public static (int Start, int Length) ToRemove(string markdown, ImagePlace place)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lineStart = place.Start == 0 ? 0 : markdown.LastIndexOf('\n', place.Start - 1) + 1;
        var lineBreak = markdown.IndexOf('\n', place.End);
        var lineEnd = lineBreak < 0 ? markdown.Length : lineBreak + 1;
        return markdown.AsSpan(lineStart, place.Start - lineStart).IsWhiteSpace() && markdown.AsSpan(place.End, lineEnd - place.End).IsWhiteSpace()
            ? (lineStart, lineEnd - lineStart)
            : (place.Start, place.Length);
    }

    private static string Write(string markdown, IReadOnlyList<ImagePlace> places, Func<ImagePlace, int, string> address)
    {
        var written = new StringBuilder(markdown.Length);
        var from = 0;
        for (var i = 0; i < places.Count; i++)
        {
            written.Append(markdown, from, places[i].AddressStart - from).Append(address(places[i], i));
            from = places[i].AddressStart + places[i].Name.Length;
        }

        return written.Append(markdown, from, markdown.Length - from).ToString();
    }

    private static HashSet<string> Shown(string markdown)
    {
        try
        {
            return [.. Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline)
                .Descendants<LinkInline>()
                .Where(l => l.IsImage && l.Url is not null)
                .Select(l => l.Url!)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Text the parser gives up on (nested too deep): the preview shows no image either.
            return [];
        }
    }
}
