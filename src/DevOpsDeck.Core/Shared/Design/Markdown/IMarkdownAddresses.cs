namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// What the addresses written in a text mean where the text stands: a wiki page names other pages and pictures by a path.
/// Asked before <see cref="MarkdownLinks.Transform"/>, whose rule stays the same: only an absolute http(s) address is a
/// link or a picture.
/// </summary>
public interface IMarkdownAddresses
{
    /// <summary>The absolute address <paramref name="url"/> means here, or null when it leads nowhere.</summary>
    /// <param name="url">The address as written.</param>
    /// <param name="isImage">A picture's address (else a link's).</param>
    string? Resolve(string url, bool isImage);
}
