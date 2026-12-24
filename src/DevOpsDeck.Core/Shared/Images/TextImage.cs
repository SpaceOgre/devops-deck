using System.Globalization;
using System.Text;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>An image ready for a text: checked, without data about itself, named so that the name can stand in Markdown and an address.</summary>
/// <param name="Name">Its file name, the only one of that name in its text: <c>ledger-import.png</c>.</param>
/// <param name="Content">What is uploaded.</param>
/// <param name="Format">What it is.</param>
public sealed record TextImage(string Name, ReadOnlyMemory<byte> Content, ImageFormat Format)
{
    /// <summary>Its size in words: <c>412 KB</c>.</summary>
    public string Size => SizeText(Content.Length);

    /// <summary>What the text gets where it was put.</summary>
    public string Markdown => $"![{Path.GetFileNameWithoutExtension(Name)}]({Name})";

    /// <summary>A size in words, in whole KB under 1 MB.</summary>
    public static string SizeText(long bytes) =>
        bytes < 1024 * 1024
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (bytes + 512) / 1024)} KB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB");
}

/// <summary>Why a file does not become an image of a text, in words for the person who added it.</summary>
/// <param name="Reason">A whole sentence.</param>
public sealed record ImageRefusal(string Reason);

/// <summary>What <see cref="PrepareImage"/> gives.</summary>
public union PreparedImage(TextImage, ImageRefusal);

/// <summary>Makes an image of a file or of what the clipboard holds, or says why not. Asks nothing and sends nothing.</summary>
public static class PrepareImage
{
    /// <summary>The largest image taken.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    /// <summary>The most images in one text.</summary>
    public const int MaxImages = 10;

    /// <summary>The name of an image that came without one (a screenshot), before its number.</summary>
    public const string Unnamed = "image";

    private const int MaxNameLength = 60;

    /// <param name="fileName">The file's name (a path's last part is taken), or null for one without a name.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="taken">The names the text has already.</param>
    public static PreparedImage Run(string? fileName, ReadOnlySpan<byte> content, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        if (content.Length > MaxBytes)
        {
            return TooLarge(fileName);
        }

        if (ImageFormats.Detect(content) is not { } format)
        {
            return new ImageRefusal($"{Called(fileName)} is not an image the text can hold: {ImageFormats.InWords}.");
        }

        return ImageMetadata.Remove(content, format) is { } clean
            ? new TextImage(NameFor(fileName, format, taken), clean, format)
            : new ImageRefusal($"{Called(fileName)} could not be read: the image is damaged or not complete.");
    }

    /// <summary>The refusal of a file over <see cref="MaxBytes"/>, for a caller that need not read it.</summary>
    public static ImageRefusal TooLarge(string? fileName) =>
        new($"{Called(fileName)} is larger than {MaxBytes / (1024 * 1024)} MB, the most an image can be.");

    /// <summary>
    /// A name made of letters, digits, <c>-</c> and <c>_</c> with the extension of its format, unlike those
    /// <paramref name="taken"/> (without regard to case): nothing in it means anything in Markdown, a path or an address.
    /// </summary>
    public static string NameFor(string? fileName, ImageFormat format, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var extension = ImageFormats.ExtensionOf(format);
        var stem = SafeStem(fileName);
        if (stem.Length > 0 && !Taken(stem + extension))
        {
            return stem + extension;
        }

        var numbered = stem.Length > 0 ? stem : Unnamed;
        for (var number = stem.Length > 0 ? 2 : 1; ; number++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"{numbered}-{number}{extension}");
            if (!Taken(name))
            {
                return name;
            }
        }

        bool Taken(string name) => taken.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static string SafeStem(string? fileName)
    {
        // Both separators, whatever the system: a name can come from another one.
        var name = (fileName ?? string.Empty).Split('/', '\\')[^1];
        var stem = new StringBuilder(MaxNameLength);
        foreach (var rune in Composed(Path.GetFileNameWithoutExtension(name)).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || rune.Value == '_')
            {
                stem.Append(rune);
            }
            else if (stem.Length > 0 && stem[^1] != '-')
            {
                stem.Append('-');
            }

            if (stem.Length >= MaxNameLength)
            {
                break;
            }
        }

        return stem.ToString().Trim('-', '_');
    }

    private static string Composed(string name)
    {
        try
        {
            return name.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return string.Empty; // half a surrogate pair: no name
        }
    }

    private static string Called(string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? "What was pasted" : fileName.Split('/', '\\')[^1];
}
