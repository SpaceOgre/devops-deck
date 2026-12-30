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

    private const string PhoneRemedy = "Run `python tools/licences/make_notices.py` after `dotnet restore src/DevOpsDeck.Android`, and read what changed.";

    private static readonly string[] _phonePackageFiles = ["Directory.Packages.props", "src/DevOpsDeck.Android/Directory.Packages.props"];

    private static readonly string[] _phoneProjects = ["Android", "PhoneUi", "Phone", "Core", "AzureDevOps"];

    private static readonly string[] _iPhonePackageFiles = ["Directory.Packages.props", "src/DevOpsDeck.iOS/Directory.Packages.props"];

    private static readonly string[] _iPhoneProjects = ["iOS", "PhoneUi", "Phone", "Core", "AzureDevOps"];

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
    /// The phone's notices against the projects the APK is built from. The fast tests run without the Android workload, so
    /// they cannot read what a restore of the Android project says: they see a package that is referenced and not listed,
    /// or listed at another version, and not a change among the packages it brings along at the same version of its own.
    /// </summary>
    [Test]
    public async Task Every_package_the_phone_app_references_is_in_its_notices_at_its_version()
    {
        var versions = _phonePackageFiles
            .SelectMany(file => XDocument.Load(Path.Combine(_root, file)).Descendants("PackageVersion"))
            .ToDictionary(p => (string)p.Attribute("Include")!, p => (string)p.Attribute("Version")!);
        var listed = Listed("THIRD-PARTY-NOTICES-PHONE.md").ToList();
        var referenced = _phoneProjects
            .SelectMany(name => XDocument.Load(Path.Combine(_root, "src", $"DevOpsDeck.{name}", $"DevOpsDeck.{name}.csproj")).Descendants("PackageReference"))
            .Select(p => (string)p.Attribute("Include")!)
            .ToList();

        await Assert.That(referenced).Contains("Avalonia.Android").And.Contains("Mermaider");
        foreach (var name in referenced)
        {
            // The one that only brings another along ships nothing itself.
            var shipped = name == "Microsoft.Data.Sqlite" ? "Microsoft.Data.Sqlite.Core" : name;
            await Assert.That(listed).Contains($"{shipped} {versions[name]}").Because($"{name}: {PhoneRemedy}");
        }
    }

    /// <summary>
    /// The iPhone's notices, which only a Mac can write (.github/workflows/iphone.yml): as for the Android app, a package
    /// that is referenced and not listed, or listed at another version, is seen here.
    /// </summary>
    [Test]
    public async Task Every_package_the_iphone_app_references_is_in_its_notices_at_its_version()
    {
        var versions = _iPhonePackageFiles
            .SelectMany(file => XDocument.Load(Path.Combine(_root, file)).Descendants("PackageVersion"))
            .ToDictionary(p => (string)p.Attribute("Include")!, p => (string)p.Attribute("Version")!);
        var listed = Listed("THIRD-PARTY-NOTICES-IPHONE.md").ToList();
        var referenced = _iPhoneProjects
            .SelectMany(name => XDocument.Load(Path.Combine(_root, "src", $"DevOpsDeck.{name}", $"DevOpsDeck.{name}.csproj")).Descendants("PackageReference"))
            .Select(p => (string)p.Attribute("Include")!)
            .ToList();

        await Assert.That(referenced).Contains("Avalonia.iOS").And.Contains("Mermaider");
        foreach (var name in referenced)
        {
            var shipped = name == "Microsoft.Data.Sqlite" ? "Microsoft.Data.Sqlite.Core" : name;
            await Assert.That(listed).Contains($"{shipped} {versions[name]}").Because($"{name}: take the artifact iphone-notices of the iPhone workflow.");
        }
    }

    /// <summary>A package both apps ship has one version, so an upgrade that only the desktop's file knows of shows.</summary>
    [Test]
    public async Task The_two_notices_agree_on_the_versions_they_share()
    {
        var desktop = Listed("THIRD-PARTY-NOTICES.md").Select(p => p.Split(' ')).ToDictionary(p => p[0], p => p[1]);
        var shared = Listed("THIRD-PARTY-NOTICES-PHONE.md").Select(p => p.Split(' ')).Where(p => desktop.ContainsKey(p[0])).ToList();

        await Assert.That(shared.Count).IsGreaterThan(15);
        foreach (var package in shared)
        {
            await Assert.That(package[1]).IsEqualTo(desktop[package[0]]).Because($"{package[0]}: {PhoneRemedy}");
        }
    }

    [Test]
    public async Task Every_package_of_the_phone_links_to_a_section_with_a_text()
    {
        var notices = (await File.ReadAllTextAsync(Path.Combine(_root, "THIRD-PARTY-NOTICES-PHONE.md"))).ReplaceLineEndings("\n");

        foreach (var title in Rows("THIRD-PARTY-NOTICES-PHONE.md").Select(row => row[3][1..row[3].IndexOf(']', StringComparison.Ordinal)]).Distinct())
        {
            var start = notices.IndexOf($"\n## {title}\n", StringComparison.Ordinal);
            await Assert.That(start).IsGreaterThan(0).Because(title);
            await Assert.That(notices[start..].IndexOf("\n~~~~text\n", StringComparison.Ordinal)).IsBetween(1, 600).Because(title);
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

    private static IEnumerable<string> Listed(string file = "THIRD-PARTY-NOTICES.md") => Rows(file).Where(row => row[0] != ".NET runtime").Select(row => $"{row[0]} {row[1]}");

    /// <summary>The cells of the package table's rows.</summary>
    private static IEnumerable<string[]> Rows(string file = "THIRD-PARTY-NOTICES.md") =>
        File.ReadLines(Path.Combine(_root, file))
            .SkipWhile(line => !line.StartsWith("|---", StringComparison.Ordinal)).Skip(1)
            .TakeWhile(line => line.StartsWith('|'))
            .Select(line => line.Trim('|', ' ').Split(" | "));
}
