using DevOpsDeck.App.Shared.About;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The addresses of the releases on GitHub, and the only ones the updates may ask. This list is not part of the Azure DevOps
/// token's rule and never touches it: what is asked here is asked without the token (<see cref="UpdateClient"/>).
/// </summary>
internal static class UpdateAddresses
{
    public const string FileName = "DevOpsDeck.update";

    private const string Site = ProjectAddresses.Site;

    // Where github.com sends a release's download on to (seen on 2026-12-24). Another host is refused, never followed.
    private const string Downloads = "release-assets.githubusercontent.com";

    private const string ReleasesPath = ProjectAddresses.RepositoryPath + "/releases";

    /// <summary>The page with every version, for the browser.</summary>
    public static Uri Releases => ProjectAddresses.Releases;

    /// <summary>The update file of the release GitHub calls the latest, which is never a draft or a prerelease.</summary>
    public static Uri Latest { get; } = new($"https://{Site}{ReleasesPath}/latest/download/{FileName}");

    /// <summary>A version's own page, for the browser.</summary>
    public static Uri Page(UpdateVersion version) => ProjectAddresses.Release(version.ToString());

    /// <summary>A version's download. The name is the one <see cref="UpdateReader"/> has checked.</summary>
    public static Uri Download(UpdateVersion version, UpdateManifestFile file) => new($"https://{Site}{ReleasesPath}/download/v{version}/{file.Name}");

    /// <summary>The phone app's file of a version, for the browser: the app itself never asks it. Its name is worked out from the version.</summary>
    public static Uri PhoneDownload(UpdateVersion version) => new($"https://{Site}{ReleasesPath}/download/v{version}/{UpdateReader.PhoneFileName(version.ToString())}");

    /// <summary>Whether a request may go there: https on its usual port, this repository's releases or the downloads' host.</summary>
    public static bool Allows(Uri address) =>
        address is { IsAbsoluteUri: true, IsDefaultPort: true, UserInfo.Length: 0 }
        && address.Scheme == Uri.UriSchemeHttps
        && (address.Host == Downloads || (address.Host == Site && address.AbsolutePath.StartsWith(ReleasesPath + "/", StringComparison.Ordinal)));
}
