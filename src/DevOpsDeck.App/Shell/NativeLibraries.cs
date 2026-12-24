using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Where a published copy on Windows gets its native libraries: from its version's own folder and nowhere else, and those of
/// Windows from the system's folder. The folder of the exe, the current folder and PATH are not looked in. A copy run from
/// the build output, and one on a Mac, has them beside its exe and is left as it is.
/// </summary>
internal static partial class NativeLibraries
{
    // LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR, _USER_DIRS and _SYSTEM32.
    private const uint OwnFolder = 0x100;
    private const uint AddedFolders = 0x400;
    private const uint System32 = 0x800;

    /// <summary>The assemblies that import one of <see cref="AppFiles.Libraries"/>; a test looks that none is missing.</summary>
    public static IReadOnlyList<Assembly> Importers { get; } =
    [
        typeof(SkiaSharp.SKPath).Assembly,
        typeof(HarfBuzzSharp.Buffer).Assembly,
        typeof(SQLitePCL.SQLite3Provider_e_sqlite3).Assembly,
        typeof(Avalonia.Win32PlatformOptions).Assembly,
        typeof(Avalonia.HarfBuzzApplicationExtensions).Assembly,
    ];

    /// <summary>What is wrong with the version's folder, for the person; null when it is whole, or this copy was not published.</summary>
    /// <param name="program">The folder of the exe.</param>
    /// <param name="version">The exe's version.</param>
    public static string? Problem(string program, string version)
    {
        // The build output has the app's code beside its exe; a published exe holds it.
        if (File.Exists(Path.Combine(program, UpdateReader.App + ".dll")))
        {
            return null;
        }

        var name = AppFiles.FolderOf(version);
        var folder = Path.Combine(program, name);
        if (!Directory.Exists(folder))
        {
            return $"DevOpsDeck {version} needs the folder {name} beside DevOpsDeck.exe, and it is not there. Unpack the whole download again.";
        }

        return AppFiles.Libraries.FirstOrDefault(l => !File.Exists(Path.Combine(folder, l))) is { } missing
            ? $"DevOpsDeck {version} needs the file {missing} in the folder {name}, and it is not there. Unpack the whole download again."
            : null;
    }

    /// <summary>Before anything of Avalonia or SQLite is used. Gives what is wrong (<see cref="Problem"/>), or null.</summary>
    [SupportedOSPlatform("windows")]
    public static string? Use(string program, string version)
    {
        var folder = Path.Combine(program, AppFiles.FolderOf(version));
        if (Problem(program, version) is { } problem)
        {
            return problem;
        }

        if (!Directory.Exists(folder))
        {
            return null;
        }

        // For what is loaded by its name alone.
        if (!SetDefaultDllDirectories(AddedFolders | System32) || AddDllDirectory(folder) == 0)
        {
            throw new InvalidOperationException($"Windows refused the folder of the libraries ({Marshal.GetLastPInvokeError()}).");
        }

        // An import of an assembly is looked for beside the exe first, whatever is set above.
        foreach (var assembly in Importers)
        {
            NativeLibrary.SetDllImportResolver(assembly, (name, _, _) => Load(folder, name));
        }

        return null;
    }

    // 0 for a library of Windows, which is then looked for as usual.
    private static nint Load(string folder, string name)
    {
        var file = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll";
        return AppFiles.Libraries.Contains(file, StringComparer.OrdinalIgnoreCase)
            ? LoadLibrary(Path.Combine(folder, file), 0, OwnFolder | System32) is var library and not 0
                ? library
                : throw new DllNotFoundException($"{file} could not be loaded ({Marshal.GetLastPInvokeError()}).")
            : 0;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDefaultDllDirectories(uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint AddDllDirectory(string path);

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadLibrary(string path, nint reserved, uint flags);
}
