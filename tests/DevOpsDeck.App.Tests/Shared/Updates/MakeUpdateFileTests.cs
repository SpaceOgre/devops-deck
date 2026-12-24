using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>What the release makes against what the app reads: tools/release/make-update-file.ps1, run as release.yml runs it.</summary>
public sealed partial class MakeUpdateFileTests
{
    [Test]
    public async Task The_app_accepts_the_file_the_release_makes()
    {
        using var folder = new TempFolder();
        using var signed = new SignedUpdate();
        var zip = await AddZipAsync(folder, "DevOpsDeck-1.2.0-win-x64.zip");
        await AddZipAsync(folder, "DevOpsDeck-1.2.0-osx-arm64.zip");
        await File.WriteAllTextAsync(folder.File("1.2.md"), """
            # DevOpsDeck 1.2

            - Not this one

            ## New in 1.2.0

            - The wiki, to read
              and to write
            - Cards – one for each app

            ## Pull requests

            - Nor this one
            """);

        var (exit, output) = await RunAsync(folder, signed, "1.2.0");

        await Assert.That(exit).IsEqualTo(0).Because(output);
        await Assert.That(output).DoesNotContain("PRIVATE");
        var (result, update) = await ReadAsync(folder, signed);
        await Assert.That(result).IsEqualTo(UpdateResult.Newer);
        await Assert.That(update!.New).IsEquivalentTo(["The wiki, to read and to write", "Cards – one for each app"]);
        await using var package = File.OpenRead(zip);
        await Assert.That(await UpdatePackage.CheckAsync(package, update.File, CancellationToken.None)).IsEqualTo(UpdatePackageResult.AsPublished);
    }

    [Test]
    public async Task Without_a_text_the_file_says_nothing_of_what_is_new()
    {
        using var folder = new TempFolder();
        using var signed = new SignedUpdate();
        await AddZipAsync(folder, "DevOpsDeck-1.2.0-win-x64.zip");

        var (exit, output) = await RunAsync(folder, signed, "1.2.0");

        await Assert.That(exit).IsEqualTo(0).Because(output);
        await Assert.That((await ReadAsync(folder, signed)).Update!.New).IsEmpty();
    }

    [Test]
    public async Task Nothing_is_written_for_another_key_a_changed_zip_another_version_or_a_control_character()
    {
        using var folder = new TempFolder();
        using var signed = new SignedUpdate();
        using var other = new SignedUpdate();
        var zip = await AddZipAsync(folder, "DevOpsDeck-1.2.0-win-x64.zip");

        await FailsAsync("not the other half", signed, other.PublicPem, "1.2.0");
        await FailsAsync("holds no public key", signed, "PLACEHOLDER", "1.2.0");
        await FailsAsync("not a download of version", signed, signed.PublicPem, "1.3.0");
        await File.WriteAllTextAsync(folder.File("1.2.md"), "## New in 1.2.0\n\n- The wiki\tto read\n");
        await FailsAsync("has a control character", signed, signed.PublicPem, "1.2.0");
        File.Delete(folder.File("1.2.md"));
        await File.AppendAllTextAsync(zip, "changed");
        await FailsAsync("not the file its", signed, signed.PublicPem, "1.2.0");

        async Task FailsAsync(string reason, SignedUpdate key, string publicPem, string version)
        {
            var (exit, output) = await RunAsync(folder, key, version, publicPem);
            await Assert.That(exit).IsNotEqualTo(0).Because(reason);
            await Assert.That(output).Contains(reason).And.DoesNotContain("PRIVATE");
            await Assert.That(File.Exists(folder.File("DevOpsDeck.update"))).IsFalse().Because(reason);
        }
    }

    /// <summary>The signing key is given to one step of one job, which runs for a tag only and waits in the protected environment.</summary>
    [Test]
    public async Task Only_the_signing_job_of_a_tag_gets_the_key()
    {
        // Any use counts, whatever its form or case: secrets.NAME, secrets['NAME'], toJSON(secrets), secrets: inherit.
        List<string> uses =
        [
            .. AppSources.Files(".github", ".yml", ".yaml").SelectMany(f => f.Text.Split('\n')
                .Where(line => SecretsContext().IsMatch(line)).Select(line => $"{f.Path}: {line.Trim()}")),
        ];
        var release = await File.ReadAllTextAsync(Path.Combine(AppSources.Root(), ".github/workflows/release.yml"));
        release = release.ReplaceLineEndings("\n");
        var job = release[release.IndexOf("\n  sign:\n", StringComparison.Ordinal)..release.IndexOf("\n  release:\n", StringComparison.Ordinal)];

        await Assert.That(uses).IsEquivalentTo([".github/workflows/release.yml: UPDATE_SIGNING_KEY: ${{ secrets.UPDATE_SIGNING_KEY }}"]);
        await Assert.That(job).Contains("UPDATE_SIGNING_KEY: ${{ secrets.UPDATE_SIGNING_KEY }}").And.Contains("\n    environment: release\n");
        await Assert.That(job).Contains("\n    if: >-\n      !cancelled() && github.event_name == 'push' && startsWith(github.ref, 'refs/tags/v')\n      && needs.windows.result == 'success'\n");
        await Assert.That(job).DoesNotContain("write").And.DoesNotContain("dotnet");
    }

    [GeneratedRegex(@"\bsecrets\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretsContext();

    private static async Task<string> AddZipAsync(TempFolder folder, string name)
    {
        var bytes = RandomNumberGenerator.GetBytes(5000);
        await File.WriteAllBytesAsync(folder.File(name), bytes);
        await File.WriteAllTextAsync(folder.File(name + ".sha256"), $"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  {name}");
        return folder.File(name);
    }

    private static async Task<(UpdateResult Result, Update? Update)> ReadAsync(TempFolder folder, SignedUpdate signed) =>
        UpdateReader.Read(await File.ReadAllBytesAsync(folder.File("DevOpsDeck.update")), signed.Key, UpdateVersion.TryParse("1.1.0", out var current) ? current : null!, "win-x64");

    private static async Task<(int Exit, string Output)> RunAsync(TempFolder folder, SignedUpdate signed, string version, string? publicPem = null)
    {
        await File.WriteAllTextAsync(folder.File("public.pem"), publicPem ?? signed.PublicPem);
        var start = new ProcessStartInfo("pwsh")
        {
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-File", Path.Combine(AppSources.Root(), "tools/release/make-update-file.ps1"),
                "-Version", version, "-Folder", folder.Path, "-PublicKey", folder.File("public.pem"), "-Releases", folder.Path,
            },
            Environment = { ["UPDATE_SIGNING_KEY"] = signed.PrivatePem, ["NO_COLOR"] = "1" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = Start(start);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        // PowerShell wraps an error to the console's width, with a bar before each line.
        var text = string.Join(' ', (await output + await error).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(word => word != "|"));
        return (process.ExitCode, text);
    }

    // PowerShell 7 is on every runner. Elsewhere a missing one skips the test and says so.
    internal static Process Start(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start)!;
        }
        catch (Win32Exception) when (Environment.GetEnvironmentVariable("CI") is null)
        {
            Skip.Test("PowerShell 7 (pwsh) is not installed.");
            throw;
        }
    }
}
