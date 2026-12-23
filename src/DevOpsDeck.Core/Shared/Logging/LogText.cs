using System.Text.RegularExpressions;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Logging;

/// <summary>
/// What a log line may say, worked out in one place: one line, at most <see cref="MaxLength"/> characters, credentials
/// that look like an <c>Authorization</c> value and query strings of addresses taken out (a second line of defence: the
/// callers already never pass them), and the words for an Azure DevOps failure.
/// </summary>
public static partial class LogText
{
    /// <summary>The longest message kept.</summary>
    public const int MaxLength = 500;

    /// <summary><paramref name="message"/> made fit for the log.</summary>
    public static string Clean(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var text = message.ReplaceLineEndings(" ");
        text = Credential().Replace(text, "$1 [redacted]");
        text = AddressQuery().Replace(text, "$1?[query left out]");
        return text.Length > MaxLength ? text[..MaxLength] + "…" : text;
    }

    /// <summary>
    /// A failed Azure DevOps request as the log keeps it: method and path (without query, as
    /// <see cref="AdoApiException.RequestPath"/> holds it), status and kind, and the error's type key when Azure DevOps
    /// sent one. Never the message: a server message can quote what was sent.
    /// </summary>
    public static string Failure(AdoApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var path = exception.RequestPath is { } requestPath ? WithoutQuery(requestPath) : "(no request)";
        var status = exception.StatusCode is { } code ? $"HTTP {(int)code}" : "no answer";
        var type = exception.TypeKey is { Length: > 0 } key ? $" ({key})" : string.Empty;
        return Clean($"{path}: {status}, {exception.Kind}{type}");
    }

    private static string WithoutQuery(string path)
    {
        var query = path.IndexOf('?', StringComparison.Ordinal);
        return query < 0 ? path : path[..query];
    }

    [GeneratedRegex(@"\b(Basic|Bearer)\s+[A-Za-z0-9+/=._~-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Credential();

    [GeneratedRegex(@"(https?://[^\s?#]+)\?[^\s#]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressQuery();
}
