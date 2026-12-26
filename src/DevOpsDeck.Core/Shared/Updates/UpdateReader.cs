using System.Buffers;
using System.Buffers.Text;
using System.Text.Json;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>What an update file says to this app. The log may hold this and version numbers, nothing else of the file.</summary>
public enum UpdateResult
{
    /// <summary>A newer version, signed, with a download for this platform: the only result that carries an <see cref="Update"/>.</summary>
    Newer,

    /// <summary>The same version or an older one, which an old signed file sent again would offer too.</summary>
    NotNewer,

    /// <summary>A newer prerelease, and the version in use is a release.</summary>
    Prerelease,

    /// <summary>A newer version without a download for this platform.</summary>
    OtherPlatform,

    /// <summary>Longer than <see cref="UpdateReader.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>The app has no key to check with.</summary>
    NoKey,

    /// <summary>Not an update file, or one the key did not sign, or one changed since.</summary>
    NotSigned,

    /// <summary>Signed, and yet not what this version of the app understands.</summary>
    NotReadable,
}

/// <summary>A newer version this app may install, from a signed update file.</summary>
/// <param name="Version">The version.</param>
/// <param name="File">Its download for this platform.</param>
/// <param name="New">What is new, one text per line; empty when it is not known. Text to show, never markup to trust.</param>
internal sealed record Update(UpdateVersion Version, UpdateManifestFile File, IReadOnlyList<string> New);

/// <summary>
/// Reads the update file of a release: one line with the signature, then the signed JSON (<see cref="UpdateManifest"/>).
/// Nothing of the JSON is parsed before its signature is checked.
/// </summary>
internal static class UpdateReader
{
    public const string App = "DevOpsDeck";
    public const int Format = 1;

    /// <summary>The longest update file that is read, in bytes.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The largest download that is accepted, in bytes: far above a real one, so that a mistake cannot fill the disk.</summary>
    public const long MaxPackageBytes = 300L * 1024 * 1024;

    // A DER signature on P-256 has at most 72 bytes.
    private const int MaxSignatureBytes = 72;

    private static ReadOnlySpan<byte> Start => "DevOpsDeck update "u8;

    /// <summary>What <paramref name="file"/> offers an app of version <paramref name="current"/> on <paramref name="platform"/>.</summary>
    public static (UpdateResult Result, Update? Update) Read(ReadOnlySpan<byte> file, UpdateKey key, UpdateVersion current, string? platform)
    {
        if (file.Length > MaxBytes)
        {
            return (UpdateResult.TooLarge, null);
        }

        if (!key.IsSet)
        {
            return (UpdateResult.NoKey, null);
        }

        if (!TrySplit(file, out var signature, out var json) || !key.Signed(json, signature))
        {
            return (UpdateResult.NotSigned, null);
        }

        if (Parse(json) is not { } manifest || !UpdateVersion.TryParse(manifest.Version, out var version))
        {
            return (UpdateResult.NotReadable, null);
        }

        if (version.CompareTo(current) <= 0)
        {
            return (UpdateResult.NotNewer, null);
        }

        if (version.IsPrerelease && !current.IsPrerelease)
        {
            return (UpdateResult.Prerelease, null);
        }

        return manifest.Files.FirstOrDefault(f => f.Platform == platform) is { } download
            ? (UpdateResult.Newer, new Update(version, download, [.. manifest.New.Where(IsShown)]))
            : (UpdateResult.OtherPlatform, null);
    }

    private static bool TrySplit(ReadOnlySpan<byte> file, out ReadOnlySpan<byte> signature, out ReadOnlySpan<byte> json)
    {
        signature = json = default;
        var end = file.IndexOf((byte)'\n');
        if (end < 0 || !file.StartsWith(Start))
        {
            return false;
        }

        var bytes = new byte[MaxSignatureBytes];
        if (Base64.DecodeFromUtf8(file[Start.Length..end], bytes, out _, out var length) != OperationStatus.Done)
        {
            return false;
        }

        signature = bytes.AsSpan(0, length);
        json = file[(end + 1)..];
        return true;
    }

    private static UpdateManifest? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize(json, UpdateManifestJsonContext.Default.UpdateManifest);
            return manifest is { App: App, Format: Format }
                && manifest.Files.All(f => IsWhole(f, manifest.Version))
                && manifest.Files.Select(f => f.Platform).Distinct(StringComparer.Ordinal).Count() == manifest.Files.Count
                ? manifest
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The name is worked out, never taken as it is: it becomes part of an address and of a path on the disk.
    private static bool IsWhole(UpdateManifestFile? file, string version) =>
        file is { Size: > 0 and <= MaxPackageBytes, Sha256.Length: 64 }
        && file.Sha256.All(char.IsAsciiHexDigitLower)
        && file.Platform.Length > 0
        && file.Platform.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')
        && file.Name == $"{App}-{version}-{file.Platform}.zip";

    private static bool IsShown(string? text) => !string.IsNullOrWhiteSpace(text) && !text.Any(char.IsControl);
}
