using System.Diagnostics;

namespace DevOpsDeck.Phone.Tests;

/// <summary>Android's number of a version, as the Android project works it out: PhoneVersion.targets, asked of MSBuild itself.</summary>
public sealed class PhoneVersionTests
{
    [Test]
    [Arguments("0.0.0-test", "1")]
    [Arguments("0.9.2", "9002")]
    [Arguments("0.10.0", "10000")]
    [Arguments("1.0.0-rc.1", "1000000")]
    [Arguments("1.0.0", "1000000")]
    [Arguments("1.2.3", "1002003")]
    [Arguments("999.999.999", "999999999")]
    public async Task A_version_has_a_number_that_grows_with_it(string version, string number)
    {
        var (exit, output) = await MsBuildAsync(version, "-getProperty:ApplicationVersion", "-t:CheckPhoneVersion");

        await Assert.That(exit).IsEqualTo(0).Because(output);
        await Assert.That(output.Trim()).IsEqualTo(number);
    }

    /// <summary>1.1000.0 would be 2.0.0, and a version after it could be refused as an older one.</summary>
    [Test]
    [Arguments("1.1000.0")]
    [Arguments("1.0.1000")]
    [Arguments("1000.0.0")]
    [Arguments("1.2")]
    public async Task A_version_without_such_a_number_stops_the_build(string version)
    {
        var (exit, output) = await MsBuildAsync(version, "-t:CheckPhoneVersion");

        await Assert.That(exit).IsNotEqualTo(0);
        await Assert.That(output).Contains($"Version '{version}' has no number for Android");
    }

    private static async Task<(int Exit, string Output)> MsBuildAsync(string version, params string[] arguments)
    {
        var targets = Path.Combine(AppContext.BaseDirectory, "android", "PhoneVersion.targets");
        var start = new ProcessStartInfo("dotnet", ["msbuild", targets, "-nologo", $"-p:Version={version}", .. arguments]) { RedirectStandardOutput = true, UseShellExecute = false };
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, output);
    }
}
