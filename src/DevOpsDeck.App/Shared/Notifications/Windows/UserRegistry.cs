using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DevOpsDeck.App.Shared.Notifications.Windows;

/// <summary>
/// <see cref="IUserRegistry"/> over <c>HKEY_CURRENT_USER</c> (<c>Microsoft.Win32.Registry</c>, part of .NET on Windows: no
/// package). Only what the registration names is touched; nothing machine-wide.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class UserRegistry : IUserRegistry
{
    public string? GetString(string subKey, string? name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        return key?.GetValue(name ?? string.Empty) as string;
    }

    public void SetString(string subKey, string? name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
        key.SetValue(name ?? string.Empty, value, RegistryValueKind.String);
    }

    public bool KeyExists(string subKey)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        return key is not null;
    }

    public void DeleteTree(string subKey) => Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
}

/// <summary>
/// The process's explicit AppUserModelID: Windows then files the window's taskbar button, and the toasts it shows, under
/// the same identity as the registration. Set before any window exists.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static partial class ProcessIdentity
{
    // shell32's SetCurrentProcessExplicitAppUserModelID: must run before the process shows any window.
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>Sets it; returns the HRESULT (0 on success).</summary>
    public static int Set(string appId) => SetCurrentProcessExplicitAppUserModelID(appId);
}

/// <summary>
/// The exe is a Windows (GUI) app, which gets no console: <c>--unregister</c> typed in a terminal would print nothing.
/// When its output is not redirected (no pipe or file), it attaches to the console of the shell that started it, so the
/// lines show there (after the prompt, since the shell does not wait for a GUI app; piping to <c>Out-Host</c> waits).
/// </summary>
internal static partial class ParentConsole
{
    private const int AttachParentProcess = -1;
    private const int StdOutputHandle = -11;

    // kernel32's GetStdHandle: 0 when the process was given no standard output (started from a console without a pipe).
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    // kernel32's AttachConsole: the parent's console, so Console.Out (created on first use) writes to it.
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    public static void AttachWhenNotRedirected()
    {
        if (GetStdHandle(StdOutputHandle) is 0 or -1)
        {
            _ = AttachConsole(AttachParentProcess);
        }
    }
}
