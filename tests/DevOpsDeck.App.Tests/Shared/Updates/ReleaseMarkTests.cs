using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>That release.yml sees a phone app that lost its mark: tools/release/check-release-mark.cs, run as it runs it.</summary>
public sealed class ReleaseMarkTests
{
    private const string App = "DevOpsDeck.Android";

    // Over 5 s on a first run, as the script is compiled then. All cases in one test, so that it is compiled once.
    [Test]
    public async Task Only_an_APK_whose_app_has_the_mark_passes()
    {
        using var folder = new TempFolder();
        var marked = Apk(folder, "marked.apk", Assembly("Another", marked: false), Assembly(App, marked: true));
        var unmarked = Apk(folder, "unmarked.apk", Assembly("Another", marked: true), Assembly(App, marked: false));
        var without = Apk(folder, "without.apk", Assembly("Another", marked: true));

        await Assert.That(await RunAsync(marked)).IsEqualTo((0, "marked.apk is marked as a release."));
        await Assert.That(await RunAsync(unmarked)).IsEqualTo((1, "unmarked.apk has lost its ReleaseBuild mark."));
        await Assert.That(await RunAsync(without)).IsEqualTo((1, $"{App} was not found in without.apk, so its ReleaseBuild mark cannot be read."));
    }

    /// <summary>A pull request's build has no mark, so only the release checks for it, on the file that it hands on.</summary>
    [Test]
    public async Task The_release_checks_the_file_that_ships()
    {
        var release = (await File.ReadAllTextAsync(Path.Combine(AppSources.Root(), ".github/workflows/release.yml"))).ReplaceLineEndings("\n");
        var job = release[release.IndexOf("\n  android:\n", StringComparison.Ordinal)..release.IndexOf("\n  macos:\n", StringComparison.Ordinal)];
        var pullRequest = await File.ReadAllTextAsync(Path.Combine(AppSources.Root(), ".github/workflows/pull-request.yml"));

        await Assert.That(job).Contains("run: dotnet run tools/release/check-release-mark.cs -- \"dist/DevOpsDeck-$VERSION-android-unsigned.apk\"\n");
        await Assert.That(pullRequest).DoesNotContain("check-release-mark");
    }

    private static byte[] Assembly(string name, bool marked)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        if (marked)
        {
            var constructor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
            builder.SetCustomAttribute(new CustomAttributeBuilder(constructor, ["ReleaseBuild", "true"]));
        }

        builder.DefineDynamicModule(name);
        using var file = new MemoryStream();
        builder.Save(file);
        return file.ToArray();
    }

    // An APK as far as the script reads it: the assemblies one after another in the store, each compressed.
    private static string Apk(TempFolder folder, string name, params byte[][] assemblies)
    {
        var path = folder.File(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var store = zip.CreateEntry("lib/arm64-v8a/libassembly-store.so").Open();
        store.Write("\u007fELF"u8);
        var header = new byte[8];
        foreach (var assembly in assemblies)
        {
            store.Write("XAZS"u8);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), assembly.Length);
            store.Write(header);
            using var frame = new ZstandardStream(store, CompressionMode.Compress, leaveOpen: true);
            frame.Write(assembly);
        }

        return path;
    }

    private static async Task<(int Exit, string Said)> RunAsync(string apk)
    {
        var start = new ProcessStartInfo("dotnet", ["run", "tools/release/check-release-mark.cs", "--", apk])
        {
            WorkingDirectory = AppSources.Root(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await output + await error).Trim());
    }
}
