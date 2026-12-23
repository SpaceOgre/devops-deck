namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Loads the images of a Markdown text for <see cref="Controls.MarkdownView"/>: every image goes through one, never
/// through MarkView's own HTTP client (which keeps cookies). It is only asked for absolute http(s) addresses
/// (<see cref="MarkdownLinks"/>). A view model holds one (it has no Avalonia type), built for its connection.
/// </summary>
public interface IMarkdownImages
{
    /// <summary>
    /// The image's bytes. Throws when it cannot be loaded (refused, missing, too large, too slow); the view then
    /// shows the image's placeholder with its alt text. Called from the UI thread; the work runs off it.
    /// </summary>
    Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken);
}
