using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Makes an image smaller, and turns it as it is meant to be seen: the phone's part of <see cref="PreparePhoto"/>. It is given what
/// is already without data about itself, and may never have the whole picture in memory.
/// </summary>
/// <param name="clean">The image.</param>
/// <param name="maxSide">The most pixels its longer side may have; one that is shorter stays as long as it is.</param>
/// <returns>A PNG or a JPEG, or null when the phone cannot read the image.</returns>
public delegate byte[]? MakeSmaller(ReadOnlyMemory<byte> clean, int maxSide);

/// <summary>An image that was chosen on the phone, ready for a text.</summary>
/// <param name="Image">The image.</param>
/// <param name="IsSmaller">It has fewer pixels than the one that was chosen.</param>
internal sealed record PhotoReady(TextImage Image, bool IsSmaller);

/// <summary>What <see cref="PreparePhoto"/> gives.</summary>
internal union PreparedPhoto(PhotoReady, ImageRefusal);

/// <summary>
/// Makes an image of a comment of what was chosen in Android's picker, or says why not. The rules of <see cref="PrepareImage"/>
/// come first, so where it was taken and the camera are gone before anything else is done with it.
/// </summary>
internal static class PreparePhoto
{
    /// <summary>The longest side of what is uploaded: a photo of a phone is three times as long, and nobody sees that in a comment.</summary>
    internal const int MaxSide = 2560;

    // What a refusal calls one that came without a name.
    private const string Unnamed = "The image";

    /// <param name="fileName">What Android calls it, or null.</param>
    /// <param name="content">The file, or as much of it as shows that it is too large; null when it could not be read.</param>
    /// <param name="taken">The names that the text has already.</param>
    /// <param name="makeSmaller">The phone's part.</param>
    internal static PreparedPhoto Run(string? fileName, byte[]? content, IReadOnlyCollection<string> taken, MakeSmaller makeSmaller)
    {
        fileName = NameOf(fileName);
        var called = fileName ?? Unnamed;
        if (content is null)
        {
            return new ImageRefusal($"{called} could not be read.");
        }

        return PrepareImage.Run(called, content, []) switch
        {
            ImageRefusal refusal => refusal,
            TextImage image => Ready(called, image, makeSmaller) switch
            {
                PhotoReady ready => ready with { Image = ready.Image with { Name = PrepareImage.NameFor(fileName, ready.Image.Format, taken) } },
                ImageRefusal refusal => refusal,
            },
        };
    }

    /// <summary>What it is called, or null: Android's picker keeps a photo's name to itself and gives its number, which says nothing in a text.</summary>
    internal static string? NameOf(string? fileName) =>
        Path.GetFileNameWithoutExtension(fileName) is { } stem && !string.IsNullOrWhiteSpace(stem) && !stem.All(char.IsAsciiDigit) ? fileName : null;

    private static PreparedPhoto Ready(string called, TextImage image, MakeSmaller makeSmaller)
    {
        if (ImageMotion.Moves(image.Content.Span, image.Format))
        {
            return new ImageRefusal($"{called} moves. The app adds only images that stand still, so it was not added.");
        }

        var isLarge = SideOf(image) > MaxSide;
        if (!isLarge && image.Orientation == 1)
        {
            return new PhotoReady(image, IsSmaller: false);
        }

        return makeSmaller(image.Content, MaxSide) is { } made && PrepareImage.Run(called, made, []) is TextImage smaller && SideOf(smaller) <= MaxSide
            ? new PhotoReady(smaller, isLarge)
            : new ImageRefusal($"{called} could not be read: the phone cannot open it.");
    }

    private static int SideOf(TextImage image) =>
        ImageHeader.Read(image.Content.Span, image.Format) is { } header ? Math.Max(header.Width, header.Height) : int.MaxValue;
}
