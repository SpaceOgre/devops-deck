using Avalonia.Platform;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// The gallery's Markdown images: <see cref="SampleUrl"/> is an image bundled with the app; any other address fails,
/// to show the placeholder. Never goes to the network.
/// </summary>
internal sealed class GalleryImages : IMarkdownImages
{
    public const string SampleUrl = "https://dev.azure.com/gallery-sample/_apis/git/repositories/sample/pullRequests/1/attachments/diagram.png";

    private static readonly Uri _asset = new("avares://DevOpsDeck/Shared/Design/Gallery/sample-diagram.png");

    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.AbsoluteUri == SampleUrl
            ? Task.FromResult(AssetLoader.Open(_asset))
            : Task.FromException<Stream>(new HttpRequestException("The gallery loads no other image."));
    }
}
