using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>How files with a person's own words are written: whole or not at all, and never over one that cannot be read.</summary>
internal static class DraftFiles
{
    /// <summary>A file's name for <paramref name="key"/>, which stays out of it: hashed.</summary>
    public static string NameOf(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];

    /// <summary>
    /// Writes <paramref name="path"/> by a temporary file, flushed to the disk and then renamed over the old one: a crash leaves
    /// either the old content or the new.
    /// </summary>
    public static void Write(string path, Action<Stream> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Renames a file that cannot be read, so it is kept and never written over; gives its new path.</summary>
    public static string PutAside(string path, DateTimeOffset now)
    {
        var at = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var stem = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.unreadable-{at}");
        var aside = stem + ".json";
        for (var more = 2; File.Exists(aside); more++)
        {
            aside = $"{stem}-{more.ToString(CultureInfo.InvariantCulture)}.json";
        }

        File.Move(path, aside);
        return aside;
    }

    /// <summary>The number of the version that wrote a file of drafts, or null when it is none.</summary>
    public static int? VersionOf(Stream content)
    {
        try
        {
            using var json = JsonDocument.Parse(content);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number)
                    ? number
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
