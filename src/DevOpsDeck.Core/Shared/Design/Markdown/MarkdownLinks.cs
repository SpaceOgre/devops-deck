namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Which addresses in Markdown stay links or images, and which link a click may open. Only absolute http and https
/// addresses do: <c>javascript:</c>, <c>file:</c>, <c>mailto:</c>, <c>ms-settings:</c>, <c>data:</c> and relative paths
/// are dropped, so a link shows as its text and an image as its placeholder. A same-document anchor (<c>#heading</c>)
/// is MarkView's own: it scrolls to the heading and never reaches the transform or a command.
/// </summary>
public static class MarkdownLinks
{
    /// <summary>Whether <paramref name="uri"/> is an absolute http or https address.</summary>
    public static bool IsWeb(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    /// <summary>The address a link or image keeps (<paramref name="url"/> itself), or null when it is dropped.</summary>
    public static string? Keep(string? url) => ToWeb(url) is null ? null : url;

    /// <summary>The absolute http(s) address <paramref name="url"/> names, or null for anything else.</summary>
    public static Uri? ToWeb(string? url) =>
        !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && IsWeb(uri) ? uri : null;

    /// <summary>
    /// What a link or image address in Markdown becomes before MarkView sees it, or null when it is dropped (a link shows
    /// as its text, an image as its placeholder). Without <paramref name="bundled"/> (every view of Azure DevOps text): an
    /// absolute http(s) address stays, nothing else does. With it (help topics only): an image is only ever a bundled
    /// picture, named by its plain file name (<see cref="BundledPictures.IsName"/>), which becomes its picture address;
    /// every other image is dropped, so a topic loads nothing from disk or the network. A link stays only when it is one of
    /// the app's own (<see cref="IBundledMarkdown.IsAppLink"/>); an http(s) link is plain text, since nothing in a topic
    /// leads to the web.
    /// </summary>
    /// <param name="url">The address as written.</param>
    /// <param name="isImage">An image's address (else a link's).</param>
    /// <param name="bundled">The help topic's own content, or null.</param>
    public static string? Transform(string? url, bool isImage, IBundledMarkdown? bundled)
    {
        if (bundled is null)
        {
            return Keep(url);
        }

        if (isImage)
        {
            return BundledPictures.IsName(url) ? BundledPictures.AddressOf(url!) : null;
        }

        // Nothing in a help topic leads to the web: an http(s) link is plain text there, as every other address is.
        return AppLink(url, bundled) is not null ? url : null;
    }

    /// <summary>The app's own link <paramref name="url"/> names (<c>help:team-profile</c>), or null; always null without <paramref name="bundled"/>.</summary>
    public static Uri? AppLink(string? url, IBundledMarkdown? bundled) =>
        bundled is not null && !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && !IsWeb(uri) && bundled.IsAppLink(uri)
            ? uri
            : null;
}
