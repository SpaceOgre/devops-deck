using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>
/// The images of a preview: those of its text's list, from memory. No request is made for any image: another address, of the
/// web or of Azure DevOps, stays the placeholder it always was while a text is being written.
/// </summary>
public sealed class LocalImages(TextImages images) : IMarkdownImages, IMarkdownAddresses
{
    // An address of no host (RFC 2606), another for each list, so nothing kept for one image is shown for another.
    private readonly string _base = $"https://image.invalid/{Guid.NewGuid():N}/";

    public string? Resolve(string url, bool isImage)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!isImage)
        {
            return null;
        }

        for (var i = 0; i < images.Rows.Count; i++)
        {
            if (string.Equals(images.Rows[i].Name, Uri.UnescapeDataString(url), StringComparison.Ordinal))
            {
                return _base + images.Rows[i].FileName;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="uri"/> is an address <see cref="Resolve"/> gave.</summary>
    public bool Owns(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.AbsoluteUri.StartsWith(_base, StringComparison.Ordinal);
    }

    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return images.Rows.FirstOrDefault(r => string.Equals(new Uri(_base + r.FileName).AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal)) is { } row
            ? Task.Run(() => UprightPicture.Of(row.Image), cancellationToken)
            : Task.FromException<Stream>(new NotSupportedException("A preview loads nothing."));
    }
}
