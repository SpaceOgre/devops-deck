using System.Runtime.InteropServices;

namespace DevOpsDeck.App.Shell;

/// <summary>A message of Windows' own, for when the app has no window and cannot get one.</summary>
internal static partial class PlainMessage
{
    // MB_ICONWARNING and MB_SETFOREGROUND.
    private const uint Warning = 0x30 | 0x10000;

    /// <summary>Shows <paramref name="text"/> until the person closes it.</summary>
    public static void Show(string text)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = MessageBox(0, text, AppVersion.AppName, Warning);
        }
        else
        {
            Console.Error.WriteLine(text);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);
}
