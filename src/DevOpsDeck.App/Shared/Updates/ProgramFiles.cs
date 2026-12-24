namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The changes in the program's folder. Each version has a folder of its own with all but the exe, so one rename of the exe,
/// which is whole or not at all, changes the version: at every point the exe that is there finds its own files beside it.
/// </summary>
/// <param name="program">The program's folder.</param>
/// <param name="state">The update.</param>
/// <param name="done">Told after each change; the tests cut the process there.</param>
internal sealed class ProgramFiles(string program, SwapState state, Action<string>? done = null)
{
    private readonly string _exe = Path.Combine(program, AppFiles.Exe);
    private readonly string _coming = Path.Combine(program, AppFiles.Exe + ".new");
    private readonly string _old = Path.Combine(program, AppFiles.FolderOf(state.From));
    private readonly string _new = Path.Combine(program, AppFiles.FolderOf(state.To));

    /// <summary>
    /// Whether no process runs or holds the exe: Windows opens none of a running program for writing. One that is gone (a
    /// scanner took it) is held by nobody. A folder or file that refuses this person throws <see cref="UnauthorizedAccessException"/>.
    /// </summary>
    public bool IsFree(TimeSpan limit)
    {
        try
        {
            DiskRetry.Run(() => new FileStream(_exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), limit);
            return true;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies the old exe into its version's folder and the new one beside its place: all that needs room on the disk. An old
    /// one that is gone cannot be kept; the new one is then the only one there is, and comes in all the same.
    /// </summary>
    public void Bring()
    {
        try
        {
            Copy(_exe, Path.Combine(_old, AppFiles.Exe));
            done?.Invoke("kept the old exe");
        }
        catch (FileNotFoundException) when (!File.Exists(_exe))
        {
        }

        Copy(Path.Combine(_new, AppFiles.Exe), _coming);
        done?.Invoke("brought the new exe");
    }

    /// <summary>The new version takes the old one's place.</summary>
    public void Place()
    {
        DiskRetry.Run(() => File.Move(_coming, _exe, overwrite: true));
        done?.Invoke("placed the new exe");
    }

    /// <summary>Whether the old version is still there to put back.</summary>
    public bool HasOld => IsFolder(_old) && File.Exists(Path.Combine(_old, AppFiles.Exe));

    /// <summary>The old version takes its place back. It needs no room on the disk.</summary>
    public void PutBack()
    {
        DiskRetry.Run(() => File.Move(Path.Combine(_old, AppFiles.Exe), _exe, overwrite: true));
        done?.Invoke("put back the old exe");
    }

    /// <summary>Whether an exe is in its place at all.</summary>
    public bool HasExe => File.Exists(_exe);

    /// <summary>
    /// Deletes what the update left: the folder of each version but the one that <paramref name="runs"/>, and the copies of the
    /// exe. Only the files that the state names; a folder that holds another one stays with it.
    /// </summary>
    public void CleanUp(string runs)
    {
        DiskRetry.Run(() => File.Delete(_coming));
        Delete(_old, state.From == runs ? [] : state.OldFiles);
        done?.Invoke("cleaned the old folder");
        Delete(_new, state.To == runs ? [] : state.NewFiles);
        done?.Invoke("cleaned the new folder");
    }

    /// <summary>Whether this person may make and delete a file in <paramref name="program"/>.</summary>
    public static bool CanWrite(string program)
    {
        try
        {
            using var _ = new FileStream(
                Path.Combine(program, $"{AppFiles.Exe}.{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether a rename on the disk of <paramref name="program"/> is whole or not at all: not on FAT, nor for sure on a share.</summary>
    public static bool IsSafeDisk(string program)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(program))!);
            return drive.DriveType != DriveType.Network && drive.DriveFormat is "NTFS" or "ReFS";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // A path of a share has no drive.
            return false;
        }
    }

    /// <summary>Whether it is a folder of its own, not a link to another one, which is never followed.</summary>
    public static bool IsFolder(string path) =>
        new DirectoryInfo(path) is { Exists: true } folder && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static void Delete(string folder, IReadOnlyList<string> files)
    {
        if (!IsFolder(folder))
        {
            return;
        }

        foreach (var name in files.Append(AppFiles.Exe))
        {
            DiskRetry.Run(() => File.Delete(Path.Combine(folder, name)));
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            DiskRetry.Run(() => Directory.Delete(folder));
        }
    }

    // Its bytes, not its attributes or its rights, which are those of the folder it comes into. Whole and on the disk before
    // anything rests on it.
    private static void Copy(string from, string to) => DiskRetry.Run(() =>
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    });
}
