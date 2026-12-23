using System.Text;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>Looks for a secret in files, in the forms it could have been written by mistake.</summary>
public static class PlainText
{
    /// <summary>
    /// The files under <paramref name="folder"/> that hold <paramref name="secret"/>: as UTF-8, as UTF-16, or in Base64 as the
    /// header of a request has it. And how many files were read, with those that could not be.
    /// </summary>
    public static (IReadOnlyList<string> Found, int Read, IReadOnlyList<string> NotRead) Find(string folder, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        // Without its last characters: what follows the secret changes them in Base64.
        byte[][] forms =
        [
            Encoding.UTF8.GetBytes(secret),
            Encoding.Unicode.GetBytes(secret),
            .. new[] { secret, ":" + secret }.Select(s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=')).Select(b => Encoding.ASCII.GetBytes(b[..^1])),
        ];
        List<string> found = [], notRead = [];
        var read = 0;
        // An empty file has nothing in it, and a pipe of the runtime, which would wait for ever, looks like one.
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length > 0))
        {
            try
            {
                var bytes = File.ReadAllBytes(file).AsSpan();
                read++;
                foreach (var form in forms)
                {
                    if (bytes.IndexOf(form) >= 0)
                    {
                        found.Add(file);
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notRead.Add(file);
            }
        }

        return (found, read, notRead);
    }
}
