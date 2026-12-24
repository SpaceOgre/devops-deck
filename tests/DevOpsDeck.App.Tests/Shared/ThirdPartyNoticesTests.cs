using System.Text.Json;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using TextMateSharp.Grammars;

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

    /// <summary>
    /// The grammars the published app keeps are those TextMateGrammars.Substitutions.xml does not remove. Each one's
    /// sources, as the package's own manifest names them, must have an entry in the notices.
    /// </summary>
    [Test]
    public async Task Every_grammar_that_ships_has_its_licence_listed()
    {
        var assembly = typeof(RegistryOptions).Assembly;
        var kept = KeptGrammars(assembly);
        var notices = await File.ReadAllLinesAsync(Path.Combine(_root, "THIRD-PARTY-NOTICES.md"));
        var entries = (await File.ReadAllLinesAsync(Path.Combine(_root, "tools", "licences", "texts", "grammars.txt")))
            .Where(line => line.StartsWith("--- ", StringComparison.Ordinal)).ToList();

        var folders = kept.Select(Folder).Distinct().Order(StringComparer.Ordinal).ToList();
        await Assert.That(folders).Contains("csharp").And.Contains("docker");
        foreach (var folder in folders)
        {
            using var manifest = Read(assembly, $"{Grammars}{folder}.cgmanifest.json");
            foreach (var registration in manifest.RootElement.GetProperty("registrations").EnumerateArray())
            {
                var url = registration.GetProperty("component").GetProperty("git").GetProperty("repositoryUrl").GetString()!;
                var entry = entries.FirstOrDefault(line => line.Contains($" {url} (", StringComparison.OrdinalIgnoreCase));
                await Assert.That(entry).IsNotNull().Because($"{folder} ships and comes from {url}: add it to tools/licences/texts/grammars.txt. {Remedy}");
                await Assert.That(notices).Contains(entry!).Because(Remedy);
            }
        }
    }

    /// <summary>A language with colours in a debug build and none in the published one is what this is for.</summary>
    [Test]
    public async Task Every_language_of_the_app_keeps_its_grammar()
    {
        var assembly = typeof(RegistryOptions).Assembly;
        var kept = KeptGrammars(assembly);
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in assembly.GetManifestResourceNames().Where(name => name.Contains(".syntaxes.", StringComparison.Ordinal)).Select(Folder).Distinct())
        {
            using var package = Read(assembly, $"{Grammars}{folder}.package.json");
            foreach (var grammar in package.RootElement.GetProperty("contributes").GetProperty("grammars").EnumerateArray())
            {
                var path = grammar.GetProperty("path").GetString()!.TrimStart('.', '/').Replace('/', '.');
                if (grammar.TryGetProperty("language", out var language) && kept.Contains($"{Grammars}{folder}.{path}"))
                {
                    found.Add(language.GetString()!);
                }
            }
        }

        foreach (var id in CodeLanguages.Names.Select(name => CodeLanguages.IdOf(name)!).Distinct())
        {
            await Assert.That(found).Contains(id).Because($"{id}: its grammar is removed by TextMateGrammars.Substitutions.xml");
        }
    }

    private const string Grammars = "TextMateSharp.Grammars.Resources.Grammars.";

    private static HashSet<string> KeptGrammars(System.Reflection.Assembly assembly)
    {
        var removed = XDocument.Load(Path.Combine(_root, "src", "DevOpsDeck.App", "TextMateGrammars.Substitutions.xml"))
            .Descendants("resource").Where(r => (string?)r.Attribute("action") == "remove").Select(r => (string)r.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        return assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Grammars, StringComparison.Ordinal) && name.Contains(".syntaxes.", StringComparison.Ordinal) && !removed.Contains(name))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string Folder(string resource) => resource[Grammars.Length..].Split('.')[0];

    private static JsonDocument Read(System.Reflection.Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)!;
        return JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    }

    [Test]
    public async Task The_download_gets_the_licence_and_the_notices()
    {
        var release = await File.ReadAllTextAsync(Path.Combine(_root, ".github", "workflows", "release.yml"));

        // Windows: the publish puts them in the version's folder, and what makes the zip refuses a version without them.
        var zip = await File.ReadAllTextAsync(Path.Combine(_root, "tools", "release", "make-zip.ps1"));
        await Assert.That(release).Contains("tools/release/make-zip.ps1");
        var project = await File.ReadAllTextAsync(Path.Combine(_root, "src", "DevOpsDeck.App", "DevOpsDeck.App.csproj"));
        foreach (var text in new[] { "LICENSE", "THIRD-PARTY-NOTICES.md" })
        {
            await Assert.That(project).Contains($"$(MSBuildThisFileDirectory)../../{text}");
            await Assert.That(zip).Contains($"\"${{own}}{text}\"");
        }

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
