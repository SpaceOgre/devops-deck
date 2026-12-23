#if FIXTURES
using DevOpsDeck.Phone.Fixtures;

namespace DevOpsDeck.PhoneUi;

/// <summary>The invented answers are files in the APK; the fixture handler reads a folder.</summary>
internal static class FixtureAssets
{
    /// <summary>The folder with the files of this install, written the first time it starts.</summary>
    internal static string Unpacked(string folder)
    {
        var context = Android.App.Application.Context;
        var installed = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!
            .LastUpdateTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var marker = Path.Combine(folder, "installed");
        if (File.Exists(marker) && File.ReadAllText(marker) == installed)
        {
            return folder;
        }

        IReadOnlyList<string> files;
        using (var manifest = context.Assets!.Open("fixtures/manifest.json"))
        {
            files = InventedAzureDevOps.FilesOf(manifest);
        }

        foreach (var file in files)
        {
            var target = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = context.Assets!.Open("fixtures/" + file);
            using var written = File.Create(target);
            source.CopyTo(written);
        }

        File.WriteAllText(marker, installed);
        return folder;
    }
}
#endif
