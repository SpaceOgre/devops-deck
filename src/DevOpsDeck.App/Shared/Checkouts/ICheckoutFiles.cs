using System.Text;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// The file system as far as local checkouts read it: the disk, or in fixture mode an invented one (so fixture mode
/// never reads the user's clones). Every method may block on a slow drive: callers run them off the UI thread. Every
/// one throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> on a read that fails.
/// </summary>
public interface ICheckoutFiles
{
    bool DirectoryExists(string path);

    bool FileExists(string path);

    /// <summary>The file's bytes, or null when it is longer than <paramref name="maxBytes"/>.</summary>
    byte[]? Read(string path, long maxBytes);

    /// <summary>The folders directly in a folder, as full paths.</summary>
    IEnumerable<string> Directories(string path);

    bool IsHidden(string directory);

    /// <summary>
    /// The text a symbolic link or junction names (one hop, perhaps relative), or null when <paramref name="path"/> is
    /// neither. Reads the link itself and never asks about what it names.
    /// </summary>
    string? LinkTarget(string path);
}

/// <summary>Text reads on <see cref="ICheckoutFiles"/>.</summary>
public static class CheckoutFilesExtensions
{
    /// <summary>The file as UTF-8 text, or null when it is missing or longer than <paramref name="maxBytes"/>.</summary>
    public static string? ReadText(this ICheckoutFiles files, string path, long maxBytes = 1 << 20)
    {
        ArgumentNullException.ThrowIfNull(files);
        return files.FileExists(path) && files.Read(path, maxBytes) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;
    }
}

/// <summary>Files made when first asked for (fixture mode's clones: nothing of them is read before that).</summary>
public sealed class DeferredCheckoutFiles(Func<ICheckoutFiles> create) : ICheckoutFiles
{
    private readonly Lazy<ICheckoutFiles> _files = new(create);

    public bool DirectoryExists(string path) => _files.Value.DirectoryExists(path);

    public bool FileExists(string path) => _files.Value.FileExists(path);

    public byte[]? Read(string path, long maxBytes) => _files.Value.Read(path, maxBytes);

    public IEnumerable<string> Directories(string path) => _files.Value.Directories(path);

    public bool IsHidden(string directory) => _files.Value.IsHidden(directory);

    public string? LinkTarget(string path) => _files.Value.LinkTarget(path);
}

/// <summary>An invented file system: fixture mode's clones, and tests that need a link target.</summary>
public sealed class MemoryCheckoutFiles : ICheckoutFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _links = new(StringComparer.OrdinalIgnoreCase);

    public void AddDirectory(string path)
    {
        for (var at = LocalPaths.Full(path); at is not null && _directories.Add(at); at = Path.GetDirectoryName(at))
        {
        }
    }

    public void AddFile(string path, byte[] content)
    {
        var full = LocalPaths.Full(path);
        AddDirectory(Path.GetDirectoryName(full)!);
        _files[full] = content;
    }

    public void AddFile(string path, string text) => AddFile(path, Encoding.UTF8.GetBytes(text));

    public void AddLink(string path, string target) => _links[LocalPaths.Full(path)] = target;

    public bool DirectoryExists(string path) => _directories.Contains(Full(path));

    public bool FileExists(string path) => _files.ContainsKey(Full(path));

    public byte[]? Read(string path, long maxBytes) =>
        !_files.TryGetValue(Full(path), out var content) ? throw new FileNotFoundException("No such invented file.")
        : content.Length > maxBytes ? null : content;

    public IEnumerable<string> Directories(string path)
    {
        var full = Full(path);
        return _directories.Where(d => string.Equals(Path.GetDirectoryName(d), full, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    public bool IsHidden(string directory) => Path.GetFileName(directory).StartsWith('.');

    public string? LinkTarget(string path) => _links.GetValueOrDefault(Full(path));

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(LocalPaths.Full(path));
}
