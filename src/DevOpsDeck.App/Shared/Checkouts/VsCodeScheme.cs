using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>Whether something on this computer handles <c>vscode:</c> links. Only reads; writes nothing.</summary>
public static partial class VsCodeScheme
{
    private const int AssocfIsProtocol = 0x1000;
    private const int AssocstrExecutable = 2;

    /// <summary>
    /// On Windows, the shell's answer for the scheme's program; elsewhere true, and an address that does not open says so.
    /// </summary>
    public static bool IsRegistered() => Handles("vscode");

    /// <summary>The same question for another scheme.</summary>
    public static bool Handles(string scheme) => !OperatingSystem.IsWindows() || HasHandler(scheme);

    [SupportedOSPlatform("windows")]
    private static unsafe bool HasHandler(string scheme)
    {
        const int Length = 1024;
        var buffer = stackalloc char[Length];
        var size = (uint)Length;
        return AssocQueryString(AssocfIsProtocol, AssocstrExecutable, scheme, null, buffer, ref size) == 0 && size > 1;
    }

    [SupportedOSPlatform("windows")]
    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int AssocQueryString(int flags, int str, string assoc, string? extra, char* output, ref uint length);
}
