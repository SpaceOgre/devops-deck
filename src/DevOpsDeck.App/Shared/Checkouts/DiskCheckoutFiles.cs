namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// <see cref="ICheckoutFiles"/> on the disk. Reads only; nothing is ever written. The one place in local checkouts that
/// asks the disk anything (a test holds the folder to that): every method here makes its path full itself, and on Windows
/// that walks the path when it holds <c>~</c>, so a caller asks only about a path checked with <see cref="LocalPaths"/>.
/// </summary>
public sealed class DiskCheckoutFiles : ICheckoutFiles
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool FileExists(string path) => File.Exists(path);

    public byte[]? Read(string path, long maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > maxBytes)
        {
            return null;
        }

        var buffer = new byte[stream.Length];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read == buffer.Length ? buffer : buffer[..read];
    }

    public IEnumerable<string> Directories(string path) => Directory.EnumerateDirectories(path);

    public bool IsHidden(string directory) => (File.GetAttributes(directory) & FileAttributes.Hidden) != 0;

    // Windows: the reparse point itself, since FileInfo.LinkTarget drops the prefix that tells \\?\Volume{...} and the
    // like from a relative target. FileInfo reads a directory link too; asking Directory.Exists first would follow it.
    public string? LinkTarget(string path) => OperatingSystem.IsWindows() ? ReparsePoint.Target(path) : new FileInfo(path).LinkTarget;
}
