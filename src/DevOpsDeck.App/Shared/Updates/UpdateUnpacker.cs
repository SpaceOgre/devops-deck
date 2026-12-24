using System.IO.Compression;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Checks a download and unpacks it from the same open stream, which nobody can write to or delete meanwhile, into a new
/// folder beside the program, with the rights of the program's folder.
/// </summary>
internal static class UpdateUnpacker
{
    // Far above a real version; a zip can claim any size.
    private const int MaxFiles = 200;
    public const long MaxBytes = 1024L * 1024 * 1024;

    // The type of a file in the Unix half of a zip entry's attributes, and a link's.
    private const int UnixType = 0xF000;
    private const int UnixLink = 0xA000;

    /// <summary>
    /// Unpacks a version into <paramref name="folder"/>, which must not exist: its exe, and beside it the files of its own
    /// folder. False when the zip is not the published one; an <see cref="InvalidDataException"/> is one that is not in the
    /// form that release.yml makes.
    /// </summary>
    /// <param name="zip">The download.</param>
    /// <param name="file">What was signed for it.</param>
    /// <param name="version">The version it holds.</param>
    /// <param name="folder">The new folder.</param>
    /// <param name="begin">Told the files, but for the exe, between the check and the unpacking, before the folder is made.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="maxBytes">Set by a test, which cannot write 1 GB each time.</param>
    public static async Task<bool> UnpackAsync(string zip, UpdateManifestFile file, string version, string folder, Action<IReadOnlyList<string>> begin, CancellationToken cancellationToken, long maxBytes = MaxBytes)
    {
        await using var stream = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (await UpdatePackage.CheckAsync(stream, file, cancellationToken) != UpdatePackageResult.AsPublished)
        {
            return false;
        }

        stream.Position = 0;
        await using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var entries = Entries(archive, Path.GetFileNameWithoutExtension(file.Name) + "/", AppFiles.FolderOf(version) + "/");
        begin([.. entries.Select(e => e.Name).Where(n => n != AppFiles.Exe)]);
        if (Path.Exists(folder))
        {
            throw new IOException("The folder is there already.");
        }

        Directory.CreateDirectory(folder);
        var left = maxBytes;
        foreach (var (name, entry) in entries)
        {
            await using var from = await entry.OpenAsync(cancellationToken);
            await using var to = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            left = await CopyAsync(from, to, left, cancellationToken);
            to.Flush(flushToDisk: true);
        }

        return true;
    }

    // One folder with the zip's name; in it the exe, and one folder with plain files. Anything else refuses the whole.
    private static List<(string Name, ZipArchiveEntry Entry)> Entries(ZipArchive archive, string top, string own)
    {
        var entries = new List<(string Name, ZipArchiveEntry Entry)>();
        foreach (var entry in archive.Entries)
        {
            var path = entry.FullName.Replace('\\', '/');
            if (path == top || path == top + own)
            {
                continue;
            }

            var isExe = path == top + AppFiles.Exe;
            var name = isExe ? AppFiles.Exe : path.StartsWith(top + own, StringComparison.Ordinal) ? path[(top + own).Length..] : string.Empty;
            if (!SwapState.IsFileName(name) || (!isExe && string.Equals(name, AppFiles.Exe, StringComparison.OrdinalIgnoreCase))
                || ((entry.ExternalAttributes >> 16) & UnixType) == UnixLink
                || ((FileAttributes)(entry.ExternalAttributes & 0xFFFF)).HasFlag(FileAttributes.ReparsePoint)
                || entries.Exists(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
                || entries.Count == MaxFiles)
            {
                throw new InvalidDataException("The zip holds something other than the files of a version.");
            }

            entries.Add((name, entry));
        }

        return entries.Exists(e => e.Name == AppFiles.Exe) ? entries : throw new InvalidDataException("The zip holds no program.");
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
}
