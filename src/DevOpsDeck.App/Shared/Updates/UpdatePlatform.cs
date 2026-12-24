using System.Runtime.InteropServices;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>The build a download is for, by the name release.yml gives its zip: <c>win-x64</c>, <c>osx-arm64</c>.</summary>
internal static class UpdatePlatform
{
    /// <summary>This process's own; null for a system no version is made for.</summary>
    public static string? Current { get; } = Of(
        OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : null,
        RuntimeInformation.ProcessArchitecture);

    internal static string? Of(string? system, Architecture architecture) => (system, architecture) switch
    {
        ("win", Architecture.X64) => "win-x64",
        ("osx", Architecture.Arm64) => "osx-arm64",
        ("osx", Architecture.X64) => "osx-x64",
        _ => null,
    };
}
