using System.Text.RegularExpressions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Links;

/// <summary>The addresses in what another app gave: strangers wrote it, so it is short work whatever it holds, and nothing is asked for.</summary>
internal static partial class LinkText
{
    /// <summary>A longer address is none. A wrapped one is long.</summary>
    internal const int MaxAddress = 8_000;

    /// <summary>How much of a shared text is looked at.</summary>
    internal const int MaxText = 50_000;

    private const int MaxAddresses = 50;

    /// <summary>A tapped link: the whole text is the address.</summary>
    internal static IReadOnlyList<Uri> Tapped(string? text) => text is { Length: <= MaxAddress } && Read(text) is { } address ? [address] : [];

    /// <summary>A shared text: the addresses in it, in their order. A title or a sentence may be around them.</summary>
    internal static IReadOnlyList<Uri> Shared(string? text)
    {
        if (text is null)
        {
            return [];
        }

        // What the end of the look cuts through could be another number.
        var part = text.Length > MaxText ? text[..MaxText] : text;
        return [.. Address().Matches(part)
            .Take(MaxAddresses)
            .Where(m => m.Length <= MaxAddress && (part.Length == text.Length || m.Index + m.Length < part.Length))
            .Select(m => Read(WithoutSentence(part, m.Index, m.Length)))
            .OfType<Uri>()];
    }

    private static Uri? Read(string text) => Uri.TryCreate(text, UriKind.Absolute, out var address) ? Unwrapped(address) : null;

    /// <summary>
    /// The address that Outlook's Safe Links wrapped (<c>https://{region}.safelinks.protection.outlook.com/?url=…</c>), read
    /// from the wrapped one itself; any other address as it is. Null when one has a host that is none.
    /// </summary>
    private static Uri? Unwrapped(Uri address)
    {
        if (AdoOrganization.HostOf(address) is not { } host)
        {
            return null;
        }

        if (address.Scheme != Uri.UriSchemeHttps || !host.EndsWith(".safelinks.protection.outlook.com", StringComparison.OrdinalIgnoreCase))
        {
            return address;
        }

        var inner = address.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("url=", StringComparison.OrdinalIgnoreCase));
        return inner is not null && Uri.TryCreate(Uri.UnescapeDataString(inner[4..]), UriKind.Absolute, out var read)
            && AdoOrganization.HostOf(read) is not null ? read : null;
    }

    // Without what the text around it put at its end: the point after a sentence, a bracket that the address did not open, and
    // the * or _ of bold and slanted text, which then stands before the address too. "/src/__tests__" ends in its own.
    private static string WithoutSentence(string text, int start, int length)
    {
        var address = text.AsSpan(start, length);
        var round = address.Count(')') - address.Count('(');
        var square = address.Count(']') - address.Count('[');
        var curly = address.Count('}') - address.Count('{');
        var marks = text.AsSpan(0, start);
        marks = marks[(marks.LastIndexOfAnyExcept('*', '_') + 1)..];
        var (stars, lines) = (marks.Count('*'), marks.Count('_'));
        var end = length;
        while (end > 0 && address[end - 1] switch
        {
            '.' or ',' or ';' or ':' or '!' or '?' or '\'' => true,
            ')' => round-- > 0,
            ']' => square-- > 0,
            '}' => curly-- > 0,
            '*' => stars-- > 0,
            '_' => lines-- > 0,
            _ => false,
        })
        {
            end--;
        }

        return address[..end].ToString();
    }

    [GeneratedRegex(@"https://[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
