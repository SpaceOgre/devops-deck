using System.Security.Cryptography;
using System.Text;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// Git's blob id of a file's bytes (SHA-1 of <c>blob {length}\0</c> and the content), to tell whether a local file is a
/// pull request's version without running git. The bytes are only hashed: never kept, shown, logged or sent.
/// </summary>
public static class BlobId
{
    /// <summary>
    /// Whether the bytes are the blob <paramref name="objectId"/>: as they are, or with every CRLF made LF (a checkout with
    /// <c>core.autocrlf</c>). Other clean filters (LFS, an <c>eol</c> attribute) can make the same file differ.
    /// </summary>
    public static bool Matches(byte[] content, string objectId)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(objectId);
        return string.Equals(Of(content), objectId, StringComparison.OrdinalIgnoreCase)
            || (content.AsSpan().IndexOf("\r\n"u8) >= 0 && string.Equals(Of(CrlfToLf(content)), objectId, StringComparison.OrdinalIgnoreCase));
    }

    public static string Of(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
#pragma warning disable CA5350 // SHA-1 is git's object id, not a security choice.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
#pragma warning restore CA5350
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {content.Length}\0"));
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static byte[] CrlfToLf(byte[] bytes)
    {
        var result = new byte[bytes.Length];
        var length = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != '\r' || i + 1 >= bytes.Length || bytes[i + 1] != '\n')
            {
                result[length++] = bytes[i];
            }
        }

        return result[..length];
    }
}
