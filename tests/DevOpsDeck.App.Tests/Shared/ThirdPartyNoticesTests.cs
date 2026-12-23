using System.Text.Json;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared;

/// <summary>
/// The list in THIRD-PARTY-NOTICES.md against what the restore says the desktop app ships, so no package goes out
/// without its licence. tools/licences/make_notices.py writes the file.
/// </summary>
public class ThirdPartyNoticesTests
{
    private const string Remedy = "Run `python tools/licences/make_notices.py` after a restore, and read what changed.";

    private static readonly string _root = Path.GetFullPath(Path.Combine(AppSources.Folders()[0], "..", ".."));

    [Test]
    public async Task Every_package_that_ships_is_listed_with_its_version()
    {
        var shipped = Shipped();

        await Assert.That(shipped.Select(p => p.Split(' ')[0])).Contains("Avalonia").And.Contains("SkiaSharp.NativeAssets.Win32").And.Contains("SQLite");
        await Assert.That(shipped.Order(StringComparer.Ordinal)).IsEquivalentTo(Listed().Order(StringComparer.Ordinal)).Because(Remedy);
    }

    [Test]
    public async Task Every_listed_package_links_to_a_section_with_a_text()
    {
        var notices = await File.ReadAllTextAsync(Path.Combine(_root, "THIRD-PARTY-NOTICES.md"));

        foreach (var title in Rows().Select(row => row[3][1..row[3].IndexOf(']', StringComparison.Ordinal)]).Distinct())
        {
            var start = notices.ReplaceLineEndings("\n").IndexOf($"\n## {title}\n", StringComparison.Ordinal);
            await Assert.That(start).IsGreaterThan(0).Because(title);
            await Assert.That(notices.ReplaceLineEndings("\n")[start..].IndexOf("\n~~~~text\n", StringComparison.Ordinal)).IsBetween(1, 400).Because(title);
        }
    }

    [Test]
    public async Task The_download_gets_the_licence_and_the_notices()
    {
        var release = await File.ReadAllTextAsync(Path.Combine(_root, ".github", "workflows", "release.yml"));

        await Assert.That(release).Contains("Copy-Item LICENSE, THIRD-PARTY-NOTICES.md");
        await Assert.That(release).Contains("cp LICENSE THIRD-PARTY-NOTICES.md");
        await Assert.That(File.Exists(Path.Combine(_root, "LICENSE"))).IsTrue();
    }

    /// <summary>"name version" of each package that puts an assembly, or a native library for Windows or macOS, in the app.</summary>
    private static List<string> Shipped()
    {
        using var assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "src", "DevOpsDeck.App", "obj", "project.assets.json")));
        var target = assets.RootElement.GetProperty("targets").EnumerateObject().First(t => !t.Name.Contains('/', StringComparison.Ordinal)).Value;
        return
        [
            .. target.EnumerateObject()
                .Where(p => p.Value.GetProperty("type").GetString() == "package")
                .Where(p => Files(p.Value, "runtime").Any() || Files(p.Value, "runtimeTargets").Any(IsForUs))
                .Select(p => p.Name.Replace('/', ' ')),
        ];

        static bool IsForUs(JsonProperty file) => file.Value.GetProperty("rid").GetString() is "win" or "win-x64" or "osx" or "osx-arm64";
    }

    private static IEnumerable<JsonProperty> Files(JsonElement package, string kind) =>
        package.TryGetProperty(kind, out var files)
            ? files.EnumerateObject().Where(f => !f.Name.EndsWith("_._", StringComparison.Ordinal))
            : [];

    private static IEnumerable<string> Listed() => Rows().Where(row => row[0] != ".NET runtime").Select(row => $"{row[0]} {row[1]}");

    /// <summary>The cells of the package table's rows.</summary>
    private static IEnumerable<string[]> Rows() =>
        File.ReadLines(Path.Combine(_root, "THIRD-PARTY-NOTICES.md"))
            .SkipWhile(line => !line.StartsWith("|---", StringComparison.Ordinal)).Skip(1)
            .TakeWhile(line => line.StartsWith('|'))
            .Select(line => line.Trim('|', ' ').Split(" | "));
}
