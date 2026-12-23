using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// The full material of a prompt that had to be cut, as files under <c>handoff/</c> in the app's data folder, never in a
/// repository. A file is deleted after 24 hours, on Clear stored lists and on Disconnect. The files hold what others
/// wrote, so nothing about them is logged.
/// </summary>
public sealed class HandoffFiles(string dataDirectory, TimeProvider time)
{
    public static TimeSpan Kept { get; } = TimeSpan.FromHours(24);

    public string Folder { get; } = Path.Combine(dataDirectory, "handoff");

    /// <summary>A new file's path: <c>{name}-{yyyyMMdd-HHmmss}.md</c>. Writes nothing.</summary>
    public string PathFor(string name)
    {
        var safe = string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-'));
        var at = time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return Path.Combine(Folder, $"{safe}-{at}.md");
    }

    /// <summary>Writes <paramref name="content"/> to a path <see cref="PathFor"/> gave, after deleting old files.</summary>
    public bool Write(string path, string content)
    {
        if (!string.Equals(Path.GetDirectoryName(path), Folder, StringComparison.Ordinal))
        {
            return false;
        }

        DeleteOld();
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            // By the app's clock, which the age is measured with.
            File.SetLastWriteTimeUtc(path, time.GetUtcNow().UtcDateTime);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Deletes the files older than <see cref="Kept"/>.</summary>
    public void DeleteOld() => Delete(file => time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(file) >= Kept);

    /// <summary>Deletes every file; false when one is still there.</summary>
    public bool DeleteAll() => Delete(_ => true);

    /// <summary>Tests: a file that cannot be deleted.</summary>
    internal Action<string> DeleteFile { get; set; } = File.Delete;

    private bool Delete(Func<string, bool> which)
    {
        var deleted = true;
        try
        {
            if (!Directory.Exists(Folder))
            {
                return true;
            }

            foreach (var file in Directory.GetFiles(Folder, "*.md"))
            {
                try
                {
                    if (which(file))
                    {
                        DeleteFile(file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Held open by another program: tried again next time.
                    deleted = false;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder cannot be read: tried again next time.
            deleted = false;
        }

        return deleted;
    }
}
