using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// Loads the pictures of a wiki's pages. One in the wiki's repository (<see cref="WikiFiles.Picture"/>) is read as that
/// file by the Git client, with scope Code; every other one as any text's (<see cref="DescriptionImages"/>), whose rules
/// for the token are unchanged.
/// </summary>
public sealed class WikiPictures(ActiveConnection connection, WikiPlace place, IMarkdownImages others) : IMarkdownImages
{
    /// <summary>What is said once <see cref="Refused"/> was raised.</summary>
    public static string RefusedText { get; } =
        $"The pictures do not show: they are files of the wiki's repository, which this token may not read. It needs {TokenScopes.Code.Scope} (Read).";

    /// <summary>The same for this connection: without a token there is no scope to name.</summary>
    public string WhyRefused => connection.Http.SignIn.HasScopes ? RefusedText : "The pictures do not show: they are files of the wiki's repository, which you may not read.";

    private readonly string _own = WikiFiles.PicturesOf(connection, place);

    /// <summary>Raised once, when the token may not read the wiki's repository: its pictures cannot show.</summary>
    public event EventHandler? Refused;

    /// <summary>Whether <see cref="Refused"/> was raised.</summary>
    public bool IsRefused { get; private set; }

    public async Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (place.Branch is not { } branch || !uri.AbsoluteUri.StartsWith(_own, StringComparison.Ordinal))
        {
            return await others.OpenAsync(uri, cancellationToken);
        }

        try
        {
            var bytes = await connection.Git.GetBranchItemContentAsync(
                connection.Project,
                place.Wiki.RepositoryId,
                Uri.UnescapeDataString(uri.AbsoluteUri[_own.Length..]),
                branch,
                DescriptionImages.MaxBytes,
                cancellationToken);
            return new MemoryStream(bytes ?? throw new HttpRequestException("The picture is too large to show."), writable: false);
        }
        catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized && !IsRefused)
        {
            IsRefused = true;
            Refused?.Invoke(this, EventArgs.Empty);
            throw;
        }
    }
}
