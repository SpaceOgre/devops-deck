using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The pictures of a comment's preview: those that were added to it, from the phone. No request is made for any: another address,
/// of the web or of Azure DevOps, stays a place while a text is being written.
/// </summary>
/// <param name="images">The comment's images.</param>
public sealed class CommentPictures(CommentImages images) : IMarkdownImages, IMarkdownAddresses
{
    // An address of no host (RFC 2606), another for each image, so nothing that was drawn for one is shown for another.
    private const string Base = "https://image.invalid/";

    public string? Resolve(string url, bool isImage) =>
        isImage && images.All.FirstOrDefault(i => string.Equals(i.Name, url, StringComparison.Ordinal)) is { Content: not null } image ? AddressOf(image) : null;

    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return images.All.FirstOrDefault(i => string.Equals(AddressOf(i), uri.AbsoluteUri, StringComparison.Ordinal)) is { Content: { } content }
            ? Task.FromResult<Stream>(new MemoryStream(content.ToArray(), writable: false))
            : Task.FromException<Stream>(new NotSupportedException("A preview loads nothing."));
    }

    private static string AddressOf(CommentImage image) => $"{Base}{image.Kept.Id:N}/{image.Name}";
}
