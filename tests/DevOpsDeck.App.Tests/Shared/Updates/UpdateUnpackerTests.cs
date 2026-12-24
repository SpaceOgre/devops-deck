using System.Diagnostics;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>What is unpacked is what was checked, and nothing leaves its folder.</summary>
public sealed class UpdateUnpackerTests : IDisposable
{
    private const string Top = "DevOpsDeck-1.2.0-win-x64/";
    private const string Own = Top + "DevOpsDeck-1.2.0/";

    private readonly TempFolder _folder = new();

    private string Download => _folder.File("DevOpsDeck-1.2.0-win-x64.zip");

    private string Next => _folder.File("DevOpsDeck-1.2.0");

    public void Dispose() => _folder.Dispose();

    internal static byte[] Zip(params (string Name, string Text)[] files) => Zip(0, files);

    [Test]
    public async Task The_exe_and_the_files_of_its_folder_are_unpacked_into_one()
    {
        var names = await UnpackAsync(Zip((Top, ""), (Top + "DevOpsDeck.exe", "exe"), (Own, ""), (Own + "THIRD-PARTY-NOTICES.md", "notices")));

        await Assert.That(names!).IsEquivalentTo(["THIRD-PARTY-NOTICES.md"]);
        await Assert.That(Directory.GetFileSystemEntries(Next).Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["DevOpsDeck.exe", "THIRD-PARTY-NOTICES.md"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(Next, "DevOpsDeck.exe"))).IsEqualTo("exe");
    }

    [Test]
    [RunOn(OS.Windows)]
    public async Task What_is_unpacked_has_the_rights_of_the_programs_folder_and_none_of_its_own()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var me = WindowsIdentity.GetCurrent();
        var program = new DirectoryInfo(_folder.Path);
        var rights = program.GetAccessControl();
        var guests = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        rights.AddAccessRule(new FileSystemAccessRule(guests, FileSystemRights.Read, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        program.SetAccessControl(rights);
        await UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe")));

        var given = new FileInfo(Path.Combine(Next, "DevOpsDeck.exe")).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var (own, forGuests) = (0, 0);
        foreach (var rule in given)
        {
            own += rule.IsInherited ? 0 : 1;
            forGuests += rule.IdentityReference.Equals(guests) ? 1 : 0;
        }

        await Assert.That((own, forGuests)).IsEqualTo((0, 1));
    }

    [Test]
    [RunOn(OS.Windows)]
    public async Task Between_the_check_and_the_unpacking_nobody_can_change_the_download()
    {
        var refused = new List<string>();
        await UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe")), begin: () =>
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
    [RunOn(OS.Windows)]
    public async Task While_another_program_can_still_write_to_the_download_it_is_not_unpacked()
    {
        var zip = Zip((Top + "DevOpsDeck.exe", "exe"));
        await File.WriteAllBytesAsync(Download, zip);
        await using (new FileStream(Download, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            await Assert.That(() => UpdateUnpacker.UnpackAsync(Download, Signed(zip), "1.2.0", Next, _ => { }, CancellationToken.None)).Throws<IOException>();
        }

        await Assert.That(Directory.Exists(Next)).IsFalse();
    }

    /// <summary>What release.yml makes of a published version, unpacked as an app does it.</summary>
    [Test]
    [RunOn(OS.Windows)]
    public async Task The_zip_of_a_release_is_unpacked_whole()
    {
        string[] own = [.. AppFiles.Libraries, .. AppFiles.Texts];
        await Assert.That(await MakeZipAsync(own)).IsEqualTo(0);
        var zip = await File.ReadAllBytesAsync(Download);
        await Assert.That(await UpdateUnpacker.UnpackAsync(Download, Signed(zip), "1.2.0", Next, _ => { }, CancellationToken.None)).IsTrue();

        await Assert.That(Directory.GetFileSystemEntries(Next).Select(f => Path.GetFileName(f)!)).IsEquivalentTo([AppFiles.Exe, .. own]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(Next, own[0]))).IsEqualTo(own[0]);
    }

    [Test]
    [RunOn(OS.Windows)]
    [Arguments(".hidden.dll")]
    [Arguments("sub/more.dll")]
    [Arguments("symbols.pdb")]
    [Arguments("../beside.dll")]
    public async Task A_release_that_an_app_would_refuse_is_not_made(string file)
    {
        await Assert.That(await MakeZipAsync([.. AppFiles.Texts, file])).IsNotEqualTo(0);
        await Assert.That(File.Exists(Download)).IsFalse();
    }

    // tools/release/make-zip.ps1, as release.yml runs it, on a published folder with these files.
    private async Task<int> MakeZipAsync(IEnumerable<string> own)
    {
        var published = _folder.File("published");
        foreach (var file in own.Select(n => "DevOpsDeck-1.2.0/" + n).Append(AppFiles.Exe))
        {
            var path = Path.Combine(published, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, Path.GetFileName(file));
        }

        var start = new ProcessStartInfo("pwsh", ["-NoProfile", "-NonInteractive", "-File", Path.Combine(AppSources.Root(), "tools/release/make-zip.ps1"), "-Version", "1.2.0", "-Published", published, "-Out", _folder.Path]);
        using var process = MakeUpdateFileTests.Start(start);
        await process.WaitForExitAsync().WaitAsync(Wait.Limit);
        return process.ExitCode;
    }

    [Test]
    public async Task Another_file_than_the_published_one_is_not_unpacked()
    {
        var published = Zip((Top + "DevOpsDeck.exe", "exe"));
        await File.WriteAllBytesAsync(Download, Zip((Top + "DevOpsDeck.exe", "bad")));

        await Assert.That(await UpdateUnpacker.UnpackAsync(Download, Signed(published), "1.2.0", Next, _ => { }, CancellationToken.None)).IsFalse();
        await Assert.That(Directory.Exists(Next)).IsFalse();
    }

    [Test]
    [Arguments("../DevOpsDeck.dll")]
    [Arguments(Top + "../evil.dll")]
    [Arguments(Own + "../evil.dll")]
    [Arguments(Own + "..\\evil.dll")]
    [Arguments(Own + "sub/evil.dll")]
    [Arguments(Top + "evil.dll")]
    [Arguments(Top + "DevOpsDeck-1.3.0/evil.dll")]
    [Arguments("C:/evil.dll")]
    [Arguments("/evil.dll")]
    [Arguments(Own + "a.dll:stream")]
    [Arguments(Own + "NUL.dll")]
    [Arguments(Own + "a.dll.")]
    [Arguments(Top + "devopsdeck.EXE")]
    [Arguments(Own + "DevOpsDeck.exe")]
    [Arguments(Own + "devopsdeck.EXE")]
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
        await Assert.That(() => UnpackAsync(Zip((Own + "a.dll", "a")))).Throws<InvalidDataException>();
        Directory.CreateDirectory(Next);
        await Assert.That(() => UnpackAsync(Zip((Top + "DevOpsDeck.exe", "exe")))).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(Next)).IsEmpty();
    }

    [Test]
    [Arguments(199, true)]
    [Arguments(200, false)]
    public async Task A_version_has_at_most_200_files(int others, bool isUnpacked)
    {
        var zip = Zip([(Top + "DevOpsDeck.exe", "exe"), .. Enumerable.Range(0, others).Select(i => ($"{Own}{i}.dll", ""))]);
        if (isUnpacked)
        {
            await Assert.That((await UnpackAsync(zip))!).Count().IsEqualTo(others);
        }
        else
        {
            await Assert.That(() => UnpackAsync(zip)).Throws<InvalidDataException>();
        }
    }

    [Test]
    public async Task More_than_a_version_can_hold_is_not_written_to_the_disk()
    {
        // The two together are one byte over; each alone is not.
        var zip = Zip((Top + "DevOpsDeck.exe", "12345"), (Own + "a.dll", "123456"));

        await Assert.That(() => UnpackAsync(zip, maxBytes: 10)).Throws<InvalidDataException>();
        await Assert.That(new DirectoryInfo(Next).EnumerateFiles().Sum(f => f.Length)).IsLessThanOrEqualTo(10);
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

    private async Task<IReadOnlyList<string>?> UnpackAsync(byte[] zip, Action? begin = null, long maxBytes = UpdateUnpacker.MaxBytes)
    {
        await File.WriteAllBytesAsync(Download, zip);
        IReadOnlyList<string>? names = null;
        return await UpdateUnpacker.UnpackAsync(Download, Signed(zip), "1.2.0", Next, files =>
        {
            names = files;
            begin?.Invoke();
        }, CancellationToken.None, maxBytes) ? names : null;
    }
}
