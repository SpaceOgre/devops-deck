namespace DevOpsDeck.App.Shared.Images;

/// <summary>A file a person gave a text: its name, and how it is read (null: larger than an image can be).</summary>
/// <param name="Name">Its name, or null for one without (a screenshot).</param>
/// <param name="ReadAsync">Reads it, off the UI thread.</param>
public sealed record ImageFile(string? Name, Func<Task<byte[]?>> ReadAsync)
{
    /// <summary>What the file dialog offers.</summary>
    public static IReadOnlyList<string> Patterns { get; } = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp"];

    public static ImageFile FromPath(string path) => new(Path.GetFileName(path), () => Task.Run(async () =>
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return await ReadAllAsync(file);
    }));

    /// <summary>All of <paramref name="file"/>, or null when it is larger than <see cref="PrepareImage.MaxBytes"/>: no more than that is read.</summary>
    public static async Task<byte[]?> ReadAllAsync(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var content = new MemoryStream();
        var part = new byte[81920];
        int read;
        while ((read = await file.ReadAsync(part)) > 0)
        {
            if (content.Length + read > PrepareImage.MaxBytes)
            {
                return null;
            }

            content.Write(part, 0, read);
        }

        return content.ToArray();
    }
}
