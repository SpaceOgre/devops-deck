using System.Net.Http.Headers;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// Loads the images of a pull request description (<see cref="IMarkdownImages"/>) for one connection.
/// <list type="bullet">
/// <item>An image the organisation hosts (<see cref="AdoOrganization.Owns"/>: https, its exact host, under its base
/// path; a pull request attachment) is read through <see cref="AdoHttp.GetFileAsync"/>, with the token.</item>
/// <item>Any other http(s) image is read with <c>anonymous</c>, a client that sends no credential and keeps no cookie
/// (<c>Shell.ImageHttp.CreateAnonymousClient</c>; offline in fixture mode). The token never goes there: the
/// decision is the host comparison alone, and <see cref="AdoHttp.GetFileAsync"/> refuses any other host again.</item>
/// <item>Anything else is refused. Every download is capped at <see cref="MaxBytes"/> and <see cref="Timeout"/>, and
/// runs off the UI thread.</item>
/// </list>
/// </summary>
public sealed class DescriptionImages : IMarkdownImages
{
    /// <summary>The largest image loaded; a larger one shows its placeholder.</summary>
    public const long MaxBytes = 10L * 1024 * 1024;

    /// <summary>How long one image may take, headers and body.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly AdoHttp _ado;
    private readonly HttpClient _anonymous;
    private readonly TimeProvider _time;

    /// <param name="ado">The connection's transport: its organisation decides which images get the token.</param>
    /// <param name="anonymous">The client for images on any other host: no credential, no cookies.</param>
    /// <param name="time">The clock the time limit runs on.</param>
    public DescriptionImages(AdoHttp ado, HttpClient anonymous, TimeProvider? time = null)
    {
        _ado = ado ?? throw new ArgumentNullException(nameof(ado));
        _anonymous = anonymous ?? throw new ArgumentNullException(nameof(anonymous));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Whether <paramref name="uri"/> is read with the organisation's token.</summary>
    public bool IsOrganisationImage(Uri uri) => _ado.Organization.Owns(uri);

    public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!MarkdownLinks.IsWeb(uri))
        {
            throw new NotSupportedException("Only http(s) images are loaded.");
        }

        // Off the UI thread: the request and the bounded read never run on it, whoever calls.
        return Task.Run(() => LoadAsync(uri, cancellationToken), cancellationToken);
    }

    private async Task<Stream> LoadAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(Timeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        var bytes = IsOrganisationImage(uri)
            ? await _ado.GetFileAsync(uri, MaxBytes, linked.Token)
            : await GetAnonymousAsync(uri, linked.Token);
        return new MemoryStream(bytes, writable: false);
    }

    private async Task<byte[]> GetAnonymousAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));
        using var response = await _anonymous.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxBytes)
        {
            throw new HttpRequestException($"The image is larger than {MaxBytes / (1024 * 1024)} MB.");
        }

        return await AdoHttp.ReadBoundedAsync(response.Content, MaxBytes, cancellationToken)
            ?? throw new HttpRequestException($"The image is larger than {MaxBytes / (1024 * 1024)} MB.");
    }
}
