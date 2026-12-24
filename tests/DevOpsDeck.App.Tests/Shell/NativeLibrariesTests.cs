using System.Xml.Linq;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>A published copy starts only with its version's whole folder. That it loads from there, CI's native build shows.</summary>
public sealed class NativeLibrariesTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Test]
    public async Task A_folder_that_is_missing_or_not_whole_is_said_in_words()
    {
        await Assert.That(NativeLibraries.Problem(_folder.Path, "1.2.0")).Contains("needs the folder DevOpsDeck-1.2.0 beside DevOpsDeck.exe");
        Directory.CreateDirectory(_folder.File("DevOpsDeck-1.2.0"));
        foreach (var library in AppFiles.Libraries)
        {
            await Assert.That(NativeLibraries.Problem(_folder.Path, "1.2.0")).Contains($"needs the file {library}");
            await File.WriteAllTextAsync(Path.Combine(_folder.File("DevOpsDeck-1.2.0"), library), string.Empty);
        }

        await Assert.That(NativeLibraries.Problem(_folder.Path, "1.2.0")).IsNull();
        await Assert.That(NativeLibraries.Problem(_folder.Path, "1.3.0")).IsNotNull();
    }

    [Test]
    public async Task The_build_output_needs_none() =>
        await Assert.That(NativeLibraries.Problem(AppContext.BaseDirectory, "1.2.0")).IsNull();

    [Test]
    public async Task The_publish_names_the_folder_as_the_app_does()
    {
        var project = XDocument.Load(Path.Combine(AppSources.Root(), "src", "DevOpsDeck.App", "DevOpsDeck.App.csproj"));
        var target = project.Descendants("Target").Single(t => (string?)t.Attribute("Name") == "PublishIntoVersionFolder");
        var paths = target.Descendants("ResolvedFileToPublish").Select(f => (string?)f.Attribute("RelativePath") ?? f.Element("RelativePath")!.Value).ToList();

        await Assert.That(paths).IsEquivalentTo(
            [AppFiles.FolderOf("$(Version)") + "/%(Filename)%(Extension)", .. AppFiles.Texts.Select(t => $"{AppFiles.FolderOf("$(Version)")}/{t}")]);
    }
}
