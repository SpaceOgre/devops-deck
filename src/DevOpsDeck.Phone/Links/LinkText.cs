using System.Text.RegularExpressions;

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
            .Select(m => Read(WithoutSentence(m.Value)))
            .OfType<Uri>()];
    }

    private static Uri? Read(string text) => Uri.TryCreate(text, UriKind.Absolute, out var address) ? Unwrapped(address) : null;

    /// <summary>
    /// The address that Outlook's Safe Links wrapped (<c>https://{region}.safelinks.protection.outlook.com/?url=…</c>), read
    /// from the wrapped one itself; any other address as it is.
    /// </summary>
    private static Uri? Unwrapped(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttps || !address.IdnHost.EndsWith(".safelinks.protection.outlook.com", StringComparison.OrdinalIgnoreCase))
        {
            return address;
        }

        var inner = address.Query.TrimStart('?').Split('&').FirstOrDefault(p => p.StartsWith("url=", StringComparison.OrdinalIgnoreCase));
        return inner is not null && Uri.TryCreate(Uri.UnescapeDataString(inner[4..]), UriKind.Absolute, out var read) ? read : null;
    }

    // The point after a sentence, and the bracket around an address, unless the address opened it.
    private static string WithoutSentence(string address)
    {
        while (address.Length > 0 && (".,;:!?'*_]}".Contains(address[^1], StringComparison.Ordinal)
            || address[^1] == ')' && address.Count(c => c == ')') > address.Count(c => c == '(')))
        {
            address = address[..^1];
        }

        return address;
    }

    [GeneratedRegex(@"https://[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
