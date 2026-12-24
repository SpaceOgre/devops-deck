using System.Buffers;
using System.Security.Cryptography;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>Whether a download is the file that was signed for.</summary>
internal enum UpdatePackageResult
{
    /// <summary>Byte for byte the published file.</summary>
    AsPublished,

    /// <summary>Shorter or longer: a download that broke off, or another file.</summary>
    OtherSize,

    /// <summary>The right size with other content.</summary>
    OtherContent,
}

/// <summary>Checks a download against the size and hash of the signed update file.</summary>
internal static class UpdatePackage
{
    /// <summary>
    /// Reads <paramref name="package"/> from where it stands, never further than one byte past the size it should have. The
    /// answer is about the bytes read now. That the same bytes are unpacked is for the caller to ensure: open the file denying
    /// others to write or delete it, unpack from this same stream and never by its path, in a folder only this person can write to.
    /// </summary>
    public static async Task<UpdatePackageResult> CheckAsync(Stream package, UpdateManifestFile file, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            var left = file.Size;
            while (true)
            {
                var wanted = (int)Math.Min(buffer.Length, left + 1);
                var read = await package.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                left -= read;
                if (left < 0)
                {
                    return UpdatePackageResult.OtherSize;
                }

                hash.AppendData(buffer, 0, read);
            }

            return left > 0 ? UpdatePackageResult.OtherSize
                : Convert.ToHexStringLower(hash.GetHashAndReset()) == file.Sha256 ? UpdatePackageResult.AsPublished
                : UpdatePackageResult.OtherContent;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
