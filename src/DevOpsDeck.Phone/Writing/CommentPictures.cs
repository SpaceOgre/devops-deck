using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The pictures of a comment's preview: those that were added to it, from the phone, and of a comment that is changed those it shows
/// in Azure DevOps already, read as the discussion reads them. No request is made for any other: an address that was typed or pasted,
/// of the web or of Azure DevOps, stays a place while a text is being written.
/// </summary>
/// <param name="images">The comment's images.</param>
/// <param name="discussion">Reads a picture that the organisation itself hosts, and no other.</param>
public sealed class CommentPictures(CommentImages images, IMarkdownImages discussion) : IMarkdownImages, IMarkdownAddresses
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
            : images.StoodThere(uri) ? discussion.OpenAsync(uri, cancellationToken)
            : Task.FromException<Stream>(new NotSupportedException("A preview loads no picture that is new in the text."));
    }

    private static string AddressOf(CommentImage image) => $"{Base}{image.Kept.Id:N}/{image.Name}";
}
