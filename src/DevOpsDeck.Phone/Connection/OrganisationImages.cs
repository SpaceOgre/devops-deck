using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Connection;

/// <summary>
/// The pictures in a description or a comment: only those the organisation itself hosts, as attachments. A picture on
/// any other host is not loaded (it would tell that host who reads what, and when) and shows as its text.
/// </summary>
internal sealed class OrganisationImages(AdoHttp http) : IMarkdownImages
{
    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return http.Organization.Owns(uri)
            ? Task.Run(() => ReadAsync(uri, cancellationToken), cancellationToken)
            : throw new NotSupportedException("Only pictures the organisation hosts are loaded.");
    }

    private async Task<Stream> ReadAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(DescriptionImages.Timeout);
        return new MemoryStream(await http.GetFileAsync(uri, DescriptionImages.MaxBytes, limit.Token), writable: false);
    }
}
