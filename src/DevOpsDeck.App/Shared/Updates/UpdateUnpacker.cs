using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Checks a download and unpacks it from the same open stream, which nobody can write to or delete meanwhile, into a new
/// folder that only this person can write to.
/// </summary>
internal static class UpdateUnpacker
{
    // Far above a real version; a zip can claim any size.
    private const int MaxFiles = 200;
    private const long MaxBytes = 1024L * 1024 * 1024;

    // The type of a file in the Unix half of a zip entry's attributes, and a link's.
    private const int UnixType = 0xF000;
    private const int UnixLink = 0xA000;

    /// <summary>
    /// The names of the files unpacked into <paramref name="folder"/>, which must not exist. An
    /// <see cref="InvalidDataException"/> is a zip that is not what release.yml makes; null when it is not the published one.
    /// </summary>
    /// <param name="zip">The download.</param>
    /// <param name="file">What was signed for it.</param>
    /// <param name="folder">The new folder.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="whenChecked">Told between the check and the unpacking, for a test.</param>
    public static async Task<IReadOnlyList<string>?> UnpackAsync(string zip, UpdateManifestFile file, string folder, CancellationToken cancellationToken, Action? whenChecked = null)
    {
        await using var stream = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (await UpdatePackage.CheckAsync(stream, file, cancellationToken) != UpdatePackageResult.AsPublished)
        {
            return null;
        }

        whenChecked?.Invoke();
        stream.Position = 0;
        await using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var entries = Entries(archive, Path.GetFileNameWithoutExtension(file.Name));
        CreatePrivate(folder);
        var left = MaxBytes;
        foreach (var (name, entry) in entries)
        {
            await using var from = await entry.OpenAsync(cancellationToken);
            await using var to = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            left = await CopyAsync(from, to, left, cancellationToken);
            to.Flush(flushToDisk: true);
        }

        return [.. entries.Select(e => e.Name)];
    }

    // One folder with the zip's name, and files directly in it, as release.yml makes it. Anything else refuses the whole.
    private static List<(string Name, ZipArchiveEntry Entry)> Entries(ZipArchive archive, string top)
    {
        var entries = new List<(string Name, ZipArchiveEntry Entry)>();
        foreach (var entry in archive.Entries)
        {
            var path = entry.FullName.Replace('\\', '/');
            if (path == top + "/")
            {
                continue;
            }

            var name = path.StartsWith(top + "/", StringComparison.Ordinal) ? path[(top.Length + 1)..] : string.Empty;
            if (!SwapState.IsFileName(name) || ((entry.ExternalAttributes >> 16) & UnixType) == UnixLink
                || ((FileAttributes)(entry.ExternalAttributes & 0xFFFF)).HasFlag(FileAttributes.ReparsePoint)
                || entries.Exists(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
                || entries.Count == MaxFiles)
            {
                throw new InvalidDataException("The zip holds something other than the files of a version.");
            }

            entries.Add((name, entry));
        }

        return entries.Exists(e => e.Name == SwapState.Exe) ? entries : throw new InvalidDataException("The zip holds no program.");
    }

    private static async Task<long> CopyAsync(Stream from, Stream to, long left, CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = await from.ReadAsync(buffer, cancellationToken)) > 0)
        {
            left -= read;
            if (left < 0)
            {
                throw new InvalidDataException("The zip holds more than a version can.");
            }

            await to.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return left;
    }

    private static void CreatePrivate(string folder)
    {
        if (Path.Exists(folder))
        {
            throw new IOException("The folder is there already.");
        }

        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return;
        }

        // Nothing is inherited: a folder above may let others write.
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        using var me = WindowsIdentity.GetCurrent();
        SecurityIdentifier[] allowed =
            [me.User!, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null)];
        foreach (var who in allowed)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        new DirectoryInfo(folder).Create(security);
    }
}
