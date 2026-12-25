using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// The addresses and pictures of a page being written: a picture added to it comes from this computer, every other address means
/// what it does on the page.
/// </summary>
public sealed class WikiPreview(LocalImages added, WikiLinks links, IMarkdownImages pictures) : IMarkdownAddresses, IMarkdownImages
{
    public string? Resolve(string url, bool isImage) => added.Resolve(url, isImage) ?? links.Resolve(url, isImage);

    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken) =>
        added.Owns(uri) ? added.OpenAsync(uri, cancellationToken) : pictures.OpenAsync(uri, cancellationToken);
}
