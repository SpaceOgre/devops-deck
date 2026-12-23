using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// The text of a symbolic link or junction, read from the reparse point itself, with its "relative" mark: an absolute
/// target keeps its <c>\??\</c> prefix unless it is a drive path or a UNC path, so <c>\??\Volume{...}</c>,
/// <c>\??\GLOBALROOT\...</c> and the like are never taken for a name inside the folder. Opening the link does not follow it.
/// </summary>
internal static partial class ReparsePoint
{
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x0020_0000 | 0x0200_0000; // and backup semantics, to open a folder
    private const uint GetReparsePoint = 0x000900A8;
    private const uint SymbolicLink = 0xA000000C;
    private const uint MountPoint = 0xA0000003;
    private const int RelativeFlag = 1;
    private const int FileNotFound = 2;
    private const int PathNotFound = 3;
    private const int AccessDenied = 5;
    private const int InvalidName = 123;
    private const int NotAReparsePoint = 4390;
    private const int InvalidFunction = 1;
    private const int NotSupported = 50;
    private const uint ReparseAttribute = 0x400;
    private const int BasicInfo = 0;
    private const int MaxPath = 260;

    /// <summary>The target as written (one hop), or null when <paramref name="path"/> is no link or is not there.</summary>
    [SupportedOSPlatform("windows")]
    public static string? Target(string path)
    {
        using var handle = CreateFile(Opened(path), 0, ShareAll, 0, OpenExisting, OpenReparsePoint, 0);
        if (handle.IsInvalid)
        {
            return Fail(Marshal.GetLastPInvokeError());
        }

        // An ordinary file needs no more asking: exFAT, FAT and some servers refuse the question about reparse points.
        var basic = new byte[40];
        var known = GetFileInformationByHandleEx(handle, BasicInfo, basic, basic.Length);
        if (known && (BitConverter.ToUInt32(basic, 32) & ReparseAttribute) == 0)
        {
            return null;
        }

        var data = new byte[16 * 1024];
        if (DeviceIoControl(handle, GetReparsePoint, 0, 0, data, data.Length, out var length, 0))
        {
            return Parse(data.AsSpan(0, length));
        }

        var error = Marshal.GetLastPInvokeError();
        // Where the attributes could not be read either, such a refusal means the file system has no links.
        return !known && error is InvalidFunction or NotSupported ? null : Fail(error);
    }

    /// <summary>
    /// The name to open: a short one as it is, so Windows reads it as every other call does; a long one behind the prefix
    /// that allows its length.
    /// </summary>
    internal static string Opened(string path)
    {
        if (path.Length < MaxPath)
        {
            return path;
        }

        var text = path.Replace('/', '\\');
        return text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal) ? text
            : text.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + text[2..]
            : @"\\?\" + text;
    }

    /// <summary>A reparse buffer's target; null for a reparse point that is no link (a cloud file, say).</summary>
    internal static string? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16)
        {
            return null;
        }

        var tag = BitConverter.ToUInt32(data);
        if (tag is not (SymbolicLink or MountPoint))
        {
            return null;
        }

        var names = tag == SymbolicLink ? 20 : 16;
        var offset = BitConverter.ToUInt16(data[8..]);
        var count = BitConverter.ToUInt16(data[10..]);
        if (names + offset + count > data.Length)
        {
            throw new IOException("A link could not be read.");
        }

        var target = new string(MemoryMarshal.Cast<byte, char>(data.Slice(names + offset, count)));
        var relative = tag == SymbolicLink && (BitConverter.ToInt32(data[16..]) & RelativeFlag) != 0;
        return relative ? target : Absolute(target);
    }

    private static string Absolute(string target)
    {
        const string prefix = @"\??\";
        if (!target.StartsWith(prefix, StringComparison.Ordinal))
        {
            // Not an NT path: no name to trust.
            return prefix + target;
        }

        var rest = target[prefix.Length..];
        return rest is [var drive, ':', '\\', ..] && char.IsAsciiLetter(drive) ? rest
            : rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + rest[4..]
            : target;
    }

    private static string? Fail(int error) => error switch
    {
        FileNotFound or PathNotFound or InvalidName or NotAReparsePoint => null,
        AccessDenied => throw new UnauthorizedAccessException("A link could not be read."),
        _ => throw new IOException("A link could not be read.", new Win32Exception(error)),
    };

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] byte[] information, int length);

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        SafeFileHandle device, uint code, nint input, int inputLength, [Out] byte[] output, int outputLength, out int returned, nint overlapped);
}
