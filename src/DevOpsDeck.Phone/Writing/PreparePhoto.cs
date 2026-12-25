using System.Buffers.Binary;
using System.Globalization;
using DevOpsDeck.App.Shared.Images;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What the phone made of an image: a PNG or a JPEG, the right way up.</summary>
/// <param name="Content">The new image. Nothing of the file it was made of is in it.</param>
/// <param name="Pixels">How many the one had that it was made of.</param>
public sealed record MadePhoto(byte[] Content, long Pixels);

/// <summary>It has more pixels than <see cref="PrepareImage.MaxPixels"/>, and was not decoded.</summary>
public sealed record PhotoHasTooManyPixels(int Width, int Height);

/// <summary>The phone cannot decode it.</summary>
public sealed record PhotoNotOpened;

/// <summary>What came of <see cref="MakeSmaller"/>.</summary>
public union DecodedPhoto(MadePhoto, PhotoHasTooManyPixels, PhotoNotOpened);

/// <summary>
/// Decodes an image, makes it smaller while it does, turns it as it is meant to be seen and saves it anew: the phone's part of
/// <see cref="PreparePhoto"/>. It may never have the whole picture in memory when that is larger than what is asked for.
/// </summary>
/// <param name="content">The image.</param>
/// <param name="orientation">How it is to be turned after it is decoded, as EXIF counts; 1 when the image says so itself, which the decoder follows.</param>
/// <param name="maxShortSide">The most pixels its shorter side may have; one that is shorter stays as it is.</param>
public delegate DecodedPhoto MakeSmaller(ReadOnlyMemory<byte> content, int orientation, int maxShortSide);

/// <summary>An image that was chosen on the phone, ready for a text.</summary>
/// <param name="Image">The image.</param>
/// <param name="IsSmaller">It has fewer pixels than the one that was chosen.</param>
internal sealed record PhotoReady(TextImage Image, bool IsSmaller);

/// <summary>What <see cref="PreparePhoto"/> gives.</summary>
internal union PreparedPhoto(PhotoReady, ImageRefusal);

/// <summary>
/// Makes an image of a comment of what was chosen in Android's picker, or says why not. Where it was taken and the camera are gone
/// before anything else is done with it. Only what is sent has to be within <see cref="PrepareImage.MaxBytes"/>.
/// </summary>
internal static class PreparePhoto
{
    /// <summary>
    /// The most of the shorter side: a photo of a phone becomes 2,560 x 1,920. The longer one does not count, or the words of a
    /// long screenshot could not be read any more.
    /// </summary>
    internal const int MaxShortSide = 1920;

    /// <summary>The largest file that is read: it is in memory whole.</summary>
    internal const int MaxFileBytes = 60 * 1024 * 1024;

    private const int Megabyte = 1024 * 1024;

    // What a refusal calls one that came without a name.
    private const string Unnamed = "The image";

    /// <param name="fileName">What Android calls it, or null.</param>
    /// <param name="content">The file, or as much of it as shows that it is too large; null when it could not be read.</param>
    /// <param name="taken">The names that the text has already.</param>
    /// <param name="makeSmaller">The phone's part.</param>
    internal static PreparedPhoto Run(string? fileName, ReadOnlyMemory<byte>? content, IReadOnlyCollection<string> taken, MakeSmaller makeSmaller)
    {
        fileName = NameOf(fileName);
        var called = fileName ?? Unnamed;
        if (content is not { } file)
        {
            return new ImageRefusal($"{called} could not be read.");
        }

        if (file.Length > MaxFileBytes)
        {
            return new ImageRefusal($"{called} is larger than {MaxFileBytes / Megabyte} MB, the most the app can read.");
        }

#pragma warning disable CS8524 // No unnamed value: HeifOf is the only source.
        var prepared = ImageFormats.Detect(file.Span) is { } format ? OfFormat(called, file, format, makeSmaller)
            : HeifOf(file.Span) switch
            {
                // The phone's decoder makes a new image of it, so nothing of this file goes on.
                Heif.Still => Made(called, makeSmaller(file, 1, MaxShortSide)),
                Heif.Moving => Moves(called),
                Heif.None => PrepareImage.Run(called, file.Span[..Math.Min(file.Length, Megabyte)], []) switch
                {
                    ImageRefusal refusal => refusal,
                    TextImage => throw new InvalidOperationException("It has no format."),
                },
            };
#pragma warning restore CS8524
        return prepared switch
        {
            PhotoReady ready => ready with { Image = ready.Image with { Name = PrepareImage.NameFor(fileName, ready.Image.Format, taken) } },
            ImageRefusal refusal => refusal,
        };
    }

    /// <summary>What it is called, or null: Android's picker keeps a photo's name to itself and gives its number, which says nothing in a text.</summary>
    internal static string? NameOf(string? fileName) =>
        Path.GetFileNameWithoutExtension(fileName) is { } stem && !string.IsNullOrWhiteSpace(stem) && !stem.All(char.IsAsciiDigit) ? fileName : null;

    private static PreparedPhoto OfFormat(string called, ReadOnlyMemory<byte> file, ImageFormat format, MakeSmaller makeSmaller)
    {
        if (ImageMetadata.Remove(file.Span, format) is not { } clean || ImageHeader.Read(clean, format) is not { } header)
        {
            return new ImageRefusal($"{called} could not be read: the image is damaged or not complete.");
        }

        if ((long)header.Width * header.Height > PrepareImage.MaxPixels)
        {
            return TooManyPixels(called, header.Width, header.Height);
        }

        if (ImageMotion.Moves(clean, format))
        {
            return Moves(called);
        }

        return Math.Min(header.Width, header.Height) <= MaxShortSide && header.Orientation == 1 && clean.Length <= PrepareImage.MaxBytes
            ? new PhotoReady(new TextImage(string.Empty, clean, format), IsSmaller: false)
            : Made(called, format == ImageFormat.Png
                ? makeSmaller(WithoutOrientation(clean), header.Orientation, MaxShortSide)
                : makeSmaller(clean, 1, MaxShortSide));
    }

    // Android's decoder turns a JPEG and a WebP by what they say, and not a PNG, though one that comes may: so none is told.
    private static byte[] WithoutOrientation(ReadOnlySpan<byte> clean)
    {
        var kept = new MemoryStream(clean.Length);
        kept.Write(clean[..8]);
        for (var at = 8; at < clean.Length;)
        {
            // Length, name, data, checksum.
            var chunk = clean.Slice(at, checked((int)BinaryPrimitives.ReadUInt32BigEndian(clean[at..]) + 12));
            if (!chunk.Slice(4, 4).SequenceEqual("eXIf"u8))
            {
                kept.Write(chunk);
            }

            at += chunk.Length;
        }

        return kept.ToArray();
    }

    // Of an image the phone made: checked as any other, whatever it is.
    private static PreparedPhoto Made(string called, DecodedPhoto decoded) => decoded switch
    {
        MadePhoto { Content.Length: > PrepareImage.MaxBytes } => new ImageRefusal(
            $"{called} is over {PrepareImage.MaxBytes / Megabyte} MB also after the app saved it anew, and that is the most an image can be."),
        MadePhoto made => PrepareImage.Run(called, made.Content, []) is TextImage image && ImageHeader.Read(image.Content.Span, image.Format) is { Orientation: 1 } header
            && Math.Min(header.Width, header.Height) <= MaxShortSide
            ? new PhotoReady(image, (long)header.Width * header.Height < made.Pixels)
            : NotOpened(called),
        PhotoHasTooManyPixels size => TooManyPixels(called, size.Width, size.Height),
        PhotoNotOpened => NotOpened(called),
    };

    private static ImageRefusal NotOpened(string called) => new($"{called} could not be read: the phone cannot open it.");

    private static ImageRefusal Moves(string called) => new($"{called} moves. The app adds only images that stand still, so it was not added.");

    private static ImageRefusal TooManyPixels(string called, int width, int height) => new(string.Create(
        CultureInfo.InvariantCulture,
        $"{called} is {width} × {height} pixels: more than {PrepareImage.MaxPixels / 1_000_000} million, the most an image can have."));

    private enum Heif
    {
        None,
        Still,
        Moving,
    }

    // Whether a file is of the family that many phones save photos in (HEIC, and AVIF beside it), by the first name it gives
    // itself. A text cannot hold one, so it is never sent.
    private static Heif HeifOf(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            return Heif.None;
        }

        return System.Text.Encoding.ASCII.GetString(file.Slice(8, 4)) switch
        {
            "heic" or "heix" or "heim" or "heis" or "mif1" or "avif" => Heif.Still,
            "hevc" or "hevx" or "hevm" or "hevs" or "msf1" or "avis" => Heif.Moving,
            _ => Heif.None,
        };
    }
}
