using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Reads people's profile pictures through Microsoft's documented Graph "Avatars - Get" on the identity service
/// (<see cref="AdoOrganization.GraphAvatarUri"/>, read by <see cref="AdoHttp.GetGraphAvatarAsync{T}"/>): the one
/// exception to the rule that the credential goes only to the organisation's own host, and nothing else may use it.
/// The answer is JSON with the image as base64; only PNG, JPEG and GIF of at most <see cref="MaxBytes"/> come back.
/// Callers treat every failure as "no picture".
/// </summary>
public sealed class AvatarClient(AdoHttp http)
{
    /// <summary>The largest picture accepted, decoded (a 220 px picture is a few to some tens of KB).</summary>
    public const long MaxBytes = 256 * 1024;

    /// <summary>The largest JSON answer read: the picture as base64 (4 characters per 3 bytes) and room for the rest.</summary>
    public const long MaxResponseBytes = (MaxBytes * 4 / 3) + 4096;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// The picture of the identity whose subject descriptor is <paramref name="subjectDescriptor"/> as PNG, JPEG or GIF
    /// bytes; an auto-generated one (Azure DevOps's initials on a coloured square) is returned like any other. Throws
    /// <see cref="AdoApiException"/> on any failure: an error status, a redirect, an HTML page (sign-in), more than
    /// <see cref="MaxResponseBytes"/> of JSON or <see cref="MaxBytes"/> of picture, no or bad base64, or bytes that are
    /// not one of those image types (an SVG, anything else) as <see cref="AdoErrorKind.Unexpected"/>.
    /// </summary>
    public async Task<byte[]> GetAvatarAsync(string subjectDescriptor, CancellationToken cancellationToken = default)
    {
        var uri = _http.Organization.GraphAvatarUri(subjectDescriptor);
        var avatar = await _http.GetGraphAvatarAsync(uri, AdoJsonContext.Default.GraphAvatar, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        var bytes = Decode(avatar.Value);
        if (bytes is null || bytes.Length > MaxBytes || !IsBitmap(bytes))
        {
            throw new AdoApiException(
                AdoErrorKind.Unexpected,
                "The profile picture is not a PNG, JPEG or GIF image, so it was not shown.",
                requestPath: "GET " + AdoOrganization.IdentityServiceHost + "/_apis/graph/Subjects/…/avatars");
        }

        return bytes;
    }

    /// <summary>
    /// Whether <paramref name="bytes"/> start as a PNG, JPEG or GIF file. The content type is not trusted: an SVG, HTML
    /// or anything else is refused by its bytes.
    /// </summary>
    public static bool IsBitmap(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
        || bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
        || bytes.StartsWith("GIF87a"u8)
        || bytes.StartsWith("GIF89a"u8);

    private static byte[]? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64))
        {
            return null;
        }

        var buffer = new byte[(base64.Length * 3 / 4) + 3];
        return Convert.TryFromBase64String(base64, buffer, out var written) ? buffer[..written] : null;
    }
}
