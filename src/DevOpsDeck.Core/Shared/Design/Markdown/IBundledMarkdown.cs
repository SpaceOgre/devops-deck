using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// The app's own content for a <see cref="Controls.MarkdownView"/> that shows text the app ships (help topics), never text
/// from Azure DevOps: pictures bundled in the app, named by a plain file name, and links to the app's own places. Only the
/// help topic view sets it (<see cref="Controls.MarkdownView.Bundled"/>); every other view leaves it null, so a
/// description, comment or work item text that names such a picture or link shows nothing more than before.
/// </summary>
public interface IBundledMarkdown
{
    /// <summary>
    /// The bundled picture <paramref name="name"/> (a name <see cref="BundledPictures.IsName"/> accepts, such as
    /// <c>deploy-dialog.png</c>), read from the app's own resources; null when the app has none by that name. Never a file
    /// on disk, never an address.
    /// </summary>
    Stream? OpenPicture(string name);

    /// <summary>Whether <paramref name="uri"/> is one of the app's own links (<c>help:team-profile</c>), which a click runs.</summary>
    bool IsAppLink(Uri uri);
}

/// <summary>
/// The one form a bundled picture is named by in Markdown, and the address the view gives it on its way to the resolver.
/// A name is lower-case letters, digits and single hyphens, ending <c>.png</c>: no folder, no <c>..</c>, no scheme, no
/// drive, no backslash, so it can only ever name a picture in the app's own resources.
/// </summary>
public static partial class BundledPictures
{
    /// <summary>The scheme of the address a bundled picture's name becomes inside the view (never written in Markdown).</summary>
    public const string Scheme = "devopsdeck-picture";

    /// <summary>Whether <paramref name="text"/> is a bundled picture's name: <c>deploy-dialog.png</c>, nothing else.</summary>
    public static bool IsName(string? text) => text is { Length: <= 80 } && NamePattern().IsMatch(text);

    /// <summary>The view's address for the picture <paramref name="name"/> (<c>devopsdeck-picture:deploy-dialog.png</c>).</summary>
    public static string AddressOf(string name) => $"{Scheme}:{name}";

    /// <summary>The picture's name an address of <see cref="AddressOf"/> holds, or null for any other address.</summary>
    public static string? NameOf(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == Scheme && IsName(uri.OriginalString[(Scheme.Length + 1)..])
            ? uri.OriginalString[(Scheme.Length + 1)..]
            : null;

    [GeneratedRegex("\\A[a-z0-9]+(-[a-z0-9]+)*\\.png\\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
