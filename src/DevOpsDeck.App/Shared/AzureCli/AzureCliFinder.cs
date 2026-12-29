using System.Buffers;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Finds the Azure CLI: first where its installers put it, then in the folders of <c>PATH</c>. Only whole paths count, so
/// it is never taken from the folder the app happens to work in, nor from another computer.
/// </summary>
/// <param name="folders">Where to look, in order.</param>
/// <param name="exists">Whether a file is there; null: on the disk.</param>
/// <param name="driveOf">What kind of drive a whole path is on; null: as Windows says.</param>
internal sealed class AzureCliFinder(IReadOnlyList<string> folders, Func<string, bool>? exists = null, Func<string, DriveType>? driveOf = null)
{
    private static readonly string[] _names = OperatingSystem.IsWindows() ? ["az.cmd", "az.exe", "az.bat"] : ["az"];

    // The path goes through cmd.exe in quotes: what still has a meaning there is not a folder the app starts anything from.
    private static readonly SearchValues<char> _meaningToCmd = SearchValues.Create("%\"^!\r\n");

    /// <summary>The folders of this computer, as they are now.</summary>
    public static AzureCliFinder ForThisComputer()
    {
        string[] known = OperatingSystem.IsWindows()
            ?
            [
                .. new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                    .Select(Environment.GetFolderPath)
                    .Where(f => f.Length > 0)
                    .Select(f => Path.Combine(f, "Microsoft SDKs", "Azure", "CLI2", "wbin")),
            ]
            : ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"];
        return new([.. known, .. (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)]);
    }

    /// <summary>The whole path of the Azure CLI, or null.</summary>
    public string? Find() => folders
        .Select(f => f.Trim().Trim('"'))
        .Where(IsUsable)
        .SelectMany(f => _names.Select(n => Path.Combine(f, n)))
        .FirstOrDefault(exists ?? File.Exists);

    private bool IsUsable(string folder) =>
        folder.Length > 0
        && Path.IsPathFullyQualified(folder)

        // Two separators, in any mix: a share or a device.
        && !(folder.Length > 1 && folder[0] is '\\' or '/' && folder[1] is '\\' or '/')
        && !(OperatingSystem.IsWindows() && (folder.AsSpan().ContainsAny(_meaningToCmd) || (driveOf ?? DriveOf)(folder) == DriveType.Network));

    // Asks Windows for the letter's kind, before any file on it is looked for.
    private static DriveType DriveOf(string folder) => new DriveInfo(folder[..1]).DriveType;
}
