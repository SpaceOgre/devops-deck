using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>What is unpacked is what was checked, and nothing leaves its folder.</summary>
public sealed class UpdateUnpackerTests : IDisposable
{
    private const string Top = "DevOpsDeck-1.2.0-win-x64/";

    private readonly TempFolder _folder = new();

    private string Download => _folder.File("DevOpsDeck-1.2.0-win-x64.zip");

    private string Next => _folder.File("next-1");

    public void Dispose() => _folder.Dispose();

    internal static byte[] Zip(params (string Name, string Text)[] files) => Zip(0, files);

    [Test]
    public async Task The_files_of_a_version_are_unpacked()
    {
        var names = await UnpackAsync(Zip((Top, ""), (Top + "DevOpsDeck.exe", "exe"), (Top + "THIRD-PARTY-NOTICES.md", "notices")));

        await Assert.That(names!).IsEquivalentTo(["DevOpsDeck.exe", "THIRD-PARTY-NOTICES.md"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(Next, "DevOpsDeck.exe"))).IsEqualTo("exe");
    }

    [Test]
    [RunOn(OS.Windows)]
    public async Task Between_the_check_and_the_unpacking_nobody_can_change_the_download()
    {
        var refused = new List<string>();
        var names = await UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe")), whenChecked: () =>
        {
            Try("write", () => File.WriteAllText(Download, "other"));
            Try("delete", () => File.Delete(Download));
            Try("rename", () => File.Move(Download, Download + ".old"));
            Try("replace", () =>
            {
                File.WriteAllText(_folder.File("other.zip"), "other");
                File.Move(_folder.File("other.zip"), Download, overwrite: true);
            });
        });

        await Assert.That(refused).IsEquivalentTo(["write", "delete", "rename", "replace"]);
        await Assert.That(names!).IsEquivalentTo(["DevOpsDeck.exe"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(Next, "DevOpsDeck.exe"))).IsEqualTo("exe");

        void Try(string what, Action change)
        {
            try
            {
                change();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                refused.Add(what);
            }
        }
    }

    [Test]
    public async Task Another_file_than_the_published_one_is_not_unpacked()
    {
        var published = Zip((Top + "DevOpsDeck.exe", "exe"));
        await File.WriteAllBytesAsync(Download, Zip((Top + "DevOpsDeck.exe", "bad")));

        await Assert.That(await UpdateUnpacker.UnpackAsync(Download, Signed(published), Next, CancellationToken.None)).IsNull();
        await Assert.That(Directory.Exists(Next)).IsFalse();
    }

    [Test]
    [Arguments("../DevOpsDeck.dll")]
    [Arguments(Top + "../evil.dll")]
    [Arguments(Top + "..\\evil.dll")]
    [Arguments(Top + "sub/evil.dll")]
    [Arguments("C:/evil.dll")]
    [Arguments("/evil.dll")]
    [Arguments(Top + "a.dll:stream")]
    [Arguments(Top + "NUL.dll")]
    [Arguments(Top + "a.dll.")]
    [Arguments(Top + "devopsdeck.EXE")]
    [Arguments("other/a.dll")]
    public async Task A_name_that_is_no_file_of_the_version_refuses_the_whole_zip(string name)
    {
        await Assert.That(() => UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe"), (name, "bad")))).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(Next)).IsFalse();
    }

    [Test]
    [Arguments(0xA1FF << 16)]
    [Arguments((int)FileAttributes.ReparsePoint)]
    public async Task A_link_refuses_the_whole_zip(int attributes) =>
        await Assert.That(() => UnpackAsync(Zip(attributes, (Top + "DevOpsDeck.exe", "exe")))).Throws<InvalidDataException>();

    [Test]
    public async Task A_zip_without_the_program_or_a_folder_already_there_is_refused()
    {
        await Assert.That(() => UnpackAsync(Zip((Top + "a.dll", "a")))).Throws<InvalidDataException>();
        Directory.CreateDirectory(Next);
        await Assert.That(() => UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe")))).Throws<IOException>();
    }

    [Test]
    [Arguments("""{ "step": "replacing" }""")]
    [Arguments("not json")]
    [Arguments("null")]
    public async Task A_state_that_is_not_whole_is_none(string text)
    {
        await File.WriteAllTextAsync(_folder.File(SwapFile.Name), text);

        await Assert.That(new SwapFile(_folder.Path).Read()).IsNull();
    }

    [Test]
    public async Task A_state_whose_names_leave_their_folder_is_none()
    {
        var state = new SwapState(SwapStep.Replacing, _folder.Path, "1.1.0", "1.2.0", "next-1", "before-1", [SwapState.Exe, "a.dll"]);
        var file = new SwapFile(_folder.Path);
        file.Write(state);
        await Assert.That(file.Read()!.Files).IsEquivalentTo(state.Files);

        foreach (var bad in (SwapState[])[state with { Next = ".." }, state with { Before = "a/b" }, state with { Files = [SwapState.Exe, "../x"] }, state with { Program = "here" }])
        {
            file.Write(bad);
            await Assert.That(file.Read()).IsNull();
        }
    }

    private static UpdateManifestFile Signed(byte[] zip) =>
        new("win-x64", "DevOpsDeck-1.2.0-win-x64.zip", zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)));

    private static byte[] Zip(int attributes, params (string Name, string Text)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                var entry = zip.CreateEntry(name);
                entry.ExternalAttributes = attributes;
                using var target = entry.Open();
                target.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return stream.ToArray();
    }

    private async Task<IReadOnlyList<string>?> UnpackAsync(byte[] zip, Action? whenChecked = null)
    {
        await File.WriteAllBytesAsync(Download, zip);
        return await UpdateUnpacker.UnpackAsync(Download, Signed(zip), Next, CancellationToken.None, whenChecked);
    }
}
