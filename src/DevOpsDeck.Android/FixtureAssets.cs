#if FIXTURES
using DevOpsDeck.Phone.Fixtures;

namespace DevOpsDeck.PhoneUi;

/// <summary>The invented answers are files in the APK; the fixture handler reads a folder.</summary>
internal static class FixtureAssets
{
    // The set the build was made for.
    private const string Start = "start";

    /// <summary>The folder with the files of this install, written the first time it starts.</summary>
    internal static string Unpacked(string folder)
    {
        var context = Android.App.Application.Context;
        var installed = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!
            .LastUpdateTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var marker = Path.Combine(folder, "installed");
        if (File.Exists(marker) && File.ReadAllText(marker) == installed)
        {
            return Path.Combine(folder, Start);
        }

        // A set names those it takes answers from as they lie beside it.
        List<string> sets = [Start];
        for (var i = 0; i < sets.Count; i++)
        {
            IReadOnlyList<string> files, others;
            using (var manifest = context.Assets!.Open($"fixtures/{sets[i]}/manifest.json"))
            {
                (files, others) = InventedAzureDevOps.FilesOf(manifest);
            }

            sets.AddRange(others.Select(o => Path.GetFileName(o)!).Except(sets));
            foreach (var file in files)
            {
                var target = Path.Combine(folder, sets[i], file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var source = context.Assets!.Open($"fixtures/{sets[i]}/{file}");
                using var written = File.Create(target);
                source.CopyTo(written);
            }
        }

        File.WriteAllText(marker, installed);
        return Path.Combine(folder, Start);
    }
}
#endif
